using System;

using System.ComponentModel;

using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

using MASAN_SERIALIZATION.Configs;
using MASAN_SERIALIZATION.Enums;
using MASAN_SERIALIZATION.Infrastructure;
using MASAN_SERIALIZATION.Utils;
using MASAN_SERIALIZATION.Views.AWS;
using MASAN_SERIALIZATION.Views.Dashboards;
using MASAN_SERIALIZATION.Views.Database;
using MASAN_SERIALIZATION.Views.Login;
using MASAN_SERIALIZATION.Views.ProductionInfo;
using MASAN_SERIALIZATION.Views.SCADA;
using MASAN_SERIALIZATION.Views.Settings;

using SpT.Logs;
using Sunny.UI;

namespace MASAN_SERIALIZATION
{
    public partial class FMain : UIForm
    {
        #region Private Fields - Page Controls
        private PLogin _pLogin = new PLogin();
        private FDashboard _pDashboard = new FDashboard();
        private PPOInfo _pProduction = new PPOInfo();
        private PStatictis _pStatictis = new PStatictis();
        private PCartonDashboard _pCartonDashboard = new PCartonDashboard();
        //private PAws _pAws1 = new PAws();
        private PAwsIot _pAws = new PAwsIot();
        private PSettings _pSettings = new PSettings();
        private PLCSetting _pPLCSetting = new PLCSetting();
        private CheckVIP CheckVIP = new CheckVIP();
        //private PScaner _pScaner = new PScaner();
        //private PCodeSearch _pCodeSearch = new PCodeSearch();
        //private POrderNoViewer _pOrderNoViewer = new POrderNoViewer();
        private DBBrowser _pDBBrowser = new DBBrowser();
        #endregion

        #region Private Fields - Background Workers
        private BackgroundWorker WK_Main_Proccess = new BackgroundWorker();
        private readonly ManualResetEventSlim _mainProcessStopped = new ManualResetEventSlim(false);
        private readonly UpdateQuiesceCoordinator _updateQuiesce = new UpdateQuiesceCoordinator();
        private readonly object _logFlushSync = new object();
        private Task _pendingLogFlush;
        private int _pendingLogFlushGeneration;
        private readonly object _updateRecoverySync = new object();
        private bool _recoveryPending;
        private bool _queueRecoveryReady;
        private bool _workerRecoveryReady;
        private int _updateRequestGeneration;
        private int _recoveryGeneration;
        private int _restartMainProcessAfterUpdateFailureGeneration;
        private Production.e_Production_State _pendingRecoveryProductionState;
        private bool _hasPendingRecoveryProductionState;
        #endregion

        #region Constructor
        public FMain()
        {
            Thread.Sleep(1000); // Delay to ensure all resources are loaded properly
            InitializeComponent();
            FormClosing += (sender, args) =>
            {
                if (!TryPrepareApplicationClose()) args.Cancel = true;
            };
            
            Globals.Log = new LogHelper<e_LogType>(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MASAN-SERIALIZATION", "Logs", "applog.tl"));
            Globals.Log.WriteLogAsync("System", e_LogType.Info, "Ứng dụng MASAN-SERIALIZATION đã được khởi động");

            InitializeUI();
            InitializeConfigs();
            RenderControlForm();
            ToggleFullScreen();
            Start_Main_Process_Task();
            InitializePage();
        }
        #endregion

        #region Form Events
        private void FMain_Load(object sender, EventArgs e)
        {
            
        }

        private void btnAppClose_Click(object sender, EventArgs e)
        {
            if (!TryPrepareApplicationClose()) return;
            Environment.Exit(0);
        }

        /// <summary>
        /// Prepares a safe hand-off to the external updater. The caller must
        /// start the launcher only after this method returns true and the
        /// current process has exited. A failed request restores the previous
        /// production state and can be retried after the cause is removed.
        /// </summary>
        /// <remarks>
        /// This is a synchronous lifecycle boundary and must be called from a
        /// non-UI thread. The caller must wait for this process to exit before
        /// starting the external launcher. A rejected request has no queue,
        /// worker, or production-state side effects.
        /// </remarks>
        public bool TryPrepareForUpdate(TimeSpan timeout, out string failure)
        {
            failure = null;
            if (InvokeRequired)
            {
                failure = "Update preparation must run off the WinForms UI thread.";
                return false;
            }
            if (timeout < TimeSpan.Zero)
            {
                failure = "Update timeout cannot be negative.";
                return false;
            }
            if (!TryCompleteUpdateRecovery(out failure)) return false;

            var previousState = Globals.Production_State;
            bool queueStopped = false;
            bool stopRequested = false;
            bool admitted = false;
            string drainFailure = null;
            int requestGeneration = Interlocked.Increment(ref _updateRequestGeneration);

            bool ready = _updateQuiesce.TryQuiesce(
                () =>
                {
                    // TryQuiesce claims UpdateRequested before entering this
                    // callback. Therefore a ReadyToExit/Failed request never
                    // reaches Resume_Queue_Process and cannot reopen a queue.
                    lock (Globals.PoTransitionLock)
                    {
                        previousState = Globals.Production_State;
                        if (!TryBeginApplicationClose()) return false;
                        if (!_pDashboard.Resume_Queue_Process(TimeSpan.FromMilliseconds(250)))
                        {
                            Globals.Production_State = previousState;
                            return false;
                        }
                        admitted = true;
                        return true;
                    }
                },
                () =>
                {
                    if (WK_Main_Proccess.IsBusy)
                    {
                        stopRequested = true;
                        WK_Main_Proccess.CancelAsync();
                    }
                },
                remaining =>
                {
                    if (Globals_Database.HasPendingWork || !_mainProcessStopped.IsSet)
                        return false;

                    if (!queueStopped)
                    {
                        var queueBudget = remaining < TimeSpan.FromMilliseconds(25)
                            ? remaining
                            : TimeSpan.FromMilliseconds(25);
                        queueStopped = _pDashboard.Stop_Queue_Process(queueBudget);
                    }
                    if (!queueStopped) return false;

                    Globals.Log.WriteLogAsync("System", e_LogType.Info, "Ứng dụng MASAN-SERIALIZATION đã sẵn sàng bàn giao cập nhật");
                    string flushFailure;
                    var flushed = TryFlushLogs(remaining, requestGeneration, out flushFailure);
                    if (!flushed) drainFailure = flushFailure;
                    return flushed;
                },
                timeout,
                () =>
                {
                    if (!admitted)
                    {
                        // Admission was rejected before any worker/queue
                        // mutation. Preserve the rejection as side-effect free.
                        _updateQuiesce.ResetAfterFailure();
                        return;
                    }
                    BeginUpdateRecovery(requestGeneration, previousState, stopRequested, queueStopped);
                },
                out failure);

            if (!ready && !string.IsNullOrEmpty(drainFailure)) failure = drainFailure;
            return ready;
        }

        private bool TryCompleteUpdateRecovery(out string failure)
        {
            failure = null;
            lock (_updateRecoverySync)
            {
                if (!_recoveryPending)
                {
                    if (_updateQuiesce.State == UpdateLifecycleState.Failed)
                        _updateQuiesce.ResetAfterFailure();
                    return true;
                }
            }

            var queueReady = _pDashboard.Resume_Queue_Process(TimeSpan.FromMilliseconds(250));
            bool workerReady = Volatile.Read(ref _restartMainProcessAfterUpdateFailureGeneration) == 0;
            lock (_updateRecoverySync)
            {
                _queueRecoveryReady = queueReady;
                _workerRecoveryReady = workerReady;
                if (!_queueRecoveryReady || !_workerRecoveryReady)
                {
                    failure = "Previous update preparation is still recovering queue or worker state.";
                    return false;
                }

                if (_hasPendingRecoveryProductionState)
                {
                    lock (Globals.PoTransitionLock)
                    {
                        if (Globals.Production_State == Production.e_Production_State.NoSelectedPO)
                            Globals.Production_State = _pendingRecoveryProductionState;
                    }
                }
                _hasPendingRecoveryProductionState = false;
                _recoveryPending = false;
                _updateQuiesce.ResetAfterFailure();
                return true;
            }
        }

        private void BeginUpdateRecovery(
            int requestGeneration,
            Production.e_Production_State previousState,
            bool stopRequested,
            bool queueStopped)
        {
            lock (_updateRecoverySync)
            {
                _recoveryPending = true;
                _recoveryGeneration = requestGeneration;
                _queueRecoveryReady = !queueStopped;
                _workerRecoveryReady = !stopRequested;
                _pendingRecoveryProductionState = previousState;
                _hasPendingRecoveryProductionState = true;
            }

            if (stopRequested && WK_Main_Proccess.IsBusy)
            {
                Volatile.Write(ref _restartMainProcessAfterUpdateFailureGeneration, requestGeneration);
                _workerRecoveryReady = false;
            }
            else if (stopRequested && _mainProcessStopped.IsSet && !WK_Main_Proccess.IsBusy)
            {
                _mainProcessStopped.Reset();
                Volatile.Write(ref _restartMainProcessAfterUpdateFailureGeneration, requestGeneration);
                WK_Main_Proccess.RunWorkerAsync();
                _workerRecoveryReady = false;
            }

            if (!queueStopped) TryCompleteUpdateRecovery(out _);
        }

        private bool TryFlushLogs(TimeSpan timeout, int requestGeneration, out string failure)
        {
            failure = null;
            if (timeout <= TimeSpan.Zero)
            {
                failure = "No time remains to flush logs before the update deadline.";
                return false;
            }

            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                Task flush;
                bool previousGeneration;
                lock (_logFlushSync)
                {
                    if (_pendingLogFlush == null)
                    {
                        _pendingLogFlush = Task.Run(() => LogFlushRegistry.FlushAll());
                        _pendingLogFlushGeneration = requestGeneration;
                    }
                    flush = _pendingLogFlush;
                    previousGeneration = _pendingLogFlushGeneration != requestGeneration;
                }

                try
                {
                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero || !flush.Wait(remaining))
                    {
                        failure = "Log flush did not complete before the update deadline.";
                        return false;
                    }

                    flush.GetAwaiter().GetResult();
                    lock (_logFlushSync)
                    {
                        if (ReferenceEquals(_pendingLogFlush, flush)) _pendingLogFlush = null;
                    }
                    if (!previousGeneration) return true;
                }
                catch (Exception ex)
                {
                    lock (_logFlushSync)
                    {
                        if (ReferenceEquals(_pendingLogFlush, flush)) _pendingLogFlush = null;
                    }
                    if (previousGeneration)
                        continue;
                    failure = "Log flush failed: " + ex.Message;
                    return false;
                }
            }
        }

        public UpdateLifecycleState UpdateLifecycleState
        {
            get { return _updateQuiesce.State; }
        }

        private bool TryPrepareApplicationClose()
        {
            Production.e_Production_State previousState;
            bool admitted;
            lock (Globals.PoTransitionLock)
            {
                previousState = Globals.Production_State;
                admitted = TryBeginApplicationClose();
            }
            if (!admitted)
            {
                this.ShowErrorDialog("Vui lòng dừng sản xuất và đợi xử lý, lưu dữ liệu hoàn tất trước khi đóng ứng dụng.");
                return false;
            }
            try
            {
                Globals.Log.WriteLogAsync("System", e_LogType.Info, "Ứng dụng MASAN-SERIALIZATION đã được đóng");
                // Hàng rào log đã nhận trước snapshot; không giữ khóa PO trong lúc chờ I/O.
                LogFlushRegistry.FlushAll();
                WK_Main_Proccess.CancelAsync();
                return true;
            }
            catch (Exception ex)
            {
                lock (Globals.PoTransitionLock)
                {
                    if (Globals.Production_State == Production.e_Production_State.NoSelectedPO)
                        Globals.Production_State = previousState;
                }
                this.ShowErrorDialog($"Không thể lưu đầy đủ nhật ký trước khi đóng ứng dụng. Vui lòng thử lại: {ex.Message}");
                return false;
            }
        }

        private bool TryBeginApplicationClose()
        {
            lock (Globals.PoTransitionLock)
            {
                var state = Globals.Production_State;
                if (Globals_Database.HasPendingWork ||
                    (state != Production.e_Production_State.NoSelectedPO &&
                     state != Production.e_Production_State.Ready &&
                     state != Production.e_Production_State.Completed &&
                     state != Production.e_Production_State.Editing &&
                     state != Production.e_Production_State.Editting_ProductionDate)) return false;

                // Cùng khóa với admission camera: không nhận thêm work sau phép kiểm tra.
                Globals.Production_State = Production.e_Production_State.NoSelectedPO;
                return true;
            }
        }

        private void btnMini_Click(object sender, EventArgs e)
        {
            WindowState = FormWindowState.Minimized;
        }
        #endregion

        #region Private Methods - Initialization
        private void InitializeUI()
        {
            try
            {
                UIStyles.CultureInfo = CultureInfos.en_US;
                UIStyles.GlobalFont = true;
                UIStyles.GlobalFontName = "Tahoma";

                MainTabControl = TabBody;
                NavMenu.TabControl = TabBody;
            }
            catch (Exception ex)
            {
                Globals.Log.WriteLogAsync("System", e_LogType.Error, ErrorCodes.Main.INIT_UI_FAILED + ex);
                this.ShowErrorDialog($"[{ErrorCodes.Main.INIT_UI_FAILED}] {ErrorCodes.GetErrorDescription(ErrorCodes.Main.INIT_UI_FAILED)}: {ex.Message}");
            }
        }

        private void InitializeConfigs()
        {
            try
            {
                AppConfigs.Current.Load();
                
                PLCAddress.Init(
                    "credentials.json",
                    "1V2xjY6AA4URrtcwUorQE54Ud5KyI7Ev2hpDPMMcXVTI",
                    AppConfigs.Current.PLC_Address_Sheet_Name+"!A1:C100"
                );
            }
            catch (Exception ex)
            {
                Globals.Log.WriteLogAsync("System", e_LogType.Error, ErrorCodes.Main.INIT_CONFIG_FAILED + ex);
                this.ShowErrorDialog($"[{ErrorCodes.Main.INIT_CONFIG_FAILED}] {ErrorCodes.GetErrorDescription(ErrorCodes.Main.INIT_CONFIG_FAILED)}: {ex.Message}");
            }
        }

        private void RenderControlForm()
        {
            try
            {
                NavMenu.Nodes.Clear();
                
                NavMenu.CreateNode(AddPage(_pDashboard, 1001));
                NavMenu.CreateNode(AddPage(_pProduction, 1002));
                NavMenu.CreateNode(AddPage(_pStatictis, 1003));
                NavMenu.CreateNode(AddPage(_pCartonDashboard, 1004));
                //NavMenu.CreateNode(AddPage(_pScaner, 1005));
                NavMenu.CreateNode(AddPage(_pAws, 1006));
                NavMenu.CreateNode(AddPage(_pPLCSetting, 1007));
                NavMenu.CreateNode(AddPage(_pSettings, 1008));
               // NavMenu.CreateNode(AddPage(_pAws1, 1009));
                // Database tools
                //NavMenu.CreateNode(AddPage(_pCodeSearch, 1010));
                //NavMenu.CreateNode(AddPage(_pOrderNoViewer, 1011));
                NavMenu.CreateNode(AddPage(_pDBBrowser, 1012));
                NavMenu.CreateNode(AddPage(CheckVIP, 1013));
                NavMenu.CreateNode(AddPage(_pLogin, 2001));

                NavMenu.SelectPage(2001);
                NavMenu.Nodes[NavMenu.Nodes.Count - 1].Remove();

                NavMenu.Visible = false;
                NavMenu.Enabled = false;
                        
                Globals.AppRenderState = e_App_Render_State.LOGIN;
            }
            catch (Exception ex)
            {
                Globals.Log.WriteLogAsync("System", e_LogType.Error, ErrorCodes.Main.INIT_CONTROLS_FAILED + ex);
                this.ShowErrorDialog($"[{ErrorCodes.Main.INIT_CONTROLS_FAILED}] {ErrorCodes.GetErrorDescription(ErrorCodes.Main.INIT_CONTROLS_FAILED)}: {ex.Message}");
            }
        }

        private void InitializePage()
        {
            try
            {
                _pLogin.INIT();
                _pDashboard.STARTUP();
                _pStatictis.INIT();
                _pCartonDashboard.INIT();
                //_pScaner.INIT();
                _pSettings.INIT();
                _pPLCSetting.INIT();
                _pProduction.START();
                _pAws.START_AWS_Process();
                //CheckVIP.START();
                // optional: no heavy INIT needed for these pages

                
            }
            catch (Exception ex)
            {
                Globals.Log.WriteLogAsync("System", e_LogType.Error, ErrorCodes.Main.INIT_PAGES_FAILED + ex);
                this.ShowErrorDialog($"[{ErrorCodes.Main.INIT_PAGES_FAILED}] {ErrorCodes.GetErrorDescription(ErrorCodes.Main.INIT_PAGES_FAILED)}: {ex.Message}");
            }
        }

        
        #endregion

        #region Private Methods - UI Operations
        private Rectangle prevBounds;

        private void ToggleFullScreen()
        {
            if (FormBorderStyle != FormBorderStyle.None)
            {
                // Lưu trạng thái cũ
                prevBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Maximized; // reset
                Bounds = Screen.FromControl(this).Bounds; // full màn hình (bao gồm taskbar)
            }
            else
            {
                // Trả lại
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = prevBounds;
            }
        }

        #endregion

        #region Private Methods - State Processing
        private void Login_Process()
        {
            switch (Globals.AppState)
            {
                case e_App_State.LOGIN:
                    HandleLoginState();
                    break;
                case e_App_State.ACTIVE:
                    HandleActiveState();
                    break;
                case e_App_State.DEACTIVE:
                    HandleDeactiveState();
                    break;
            }
        }

        private void HandleLoginState()
        {
            if (Globals.AppRenderState != e_App_Render_State.LOGIN)
            {
                Globals.AppRenderState = e_App_Render_State.LOGIN;
                this.Invoke(new Action(() =>
                {
                    NavMenu.Nodes[NavMenu.Nodes.Count - 1].Remove();
                    NavMenu.CreateNode("DM", 2001);
                    NavMenu.SelectPage(2001);
                    NavMenu.Enabled = false;
                    NavMenu.Visible = false;
                }));
            }

            if (Globals.CurrentUser.Username != string.Empty)
            {
                UpdateUserDisplay();
                Globals.AppState = Globals.ACTIVE_State ? e_App_State.ACTIVE : e_App_State.DEACTIVE;
            }
            else
            {
                Globals.AppState = e_App_State.LOGIN;
            }
        }

        private void HandleActiveState()
        {
            if (Globals.AppRenderState != e_App_Render_State.ACTIVE)
            {
                Globals.AppRenderState = e_App_Render_State.ACTIVE;
                this.Invoke(new Action(() =>
                {
                    NavMenu.SelectPage(1002);
                    NavMenu.Enabled = true;
                    NavMenu.Visible = true;
                }));
            }

            if (Globals.CurrentUser.Username == string.Empty)
            {
                Globals.AppState = e_App_State.LOGIN;
            }
            else
            {
                Globals.AppState = Globals.ACTIVE_State ? e_App_State.ACTIVE : e_App_State.DEACTIVE;
            }
        }

        private void HandleDeactiveState()
        {
            if (Globals.AppRenderState != e_App_Render_State.DEACTIVE)
            {
                this.Invoke(new Action(() =>
                {
                    if (Globals.AppRenderState == e_App_Render_State.LOGIN)
                    {
                        NavMenu.Nodes[NavMenu.Nodes.Count - 1].Remove();
                    }
                    NavMenu.CreateNode("DMA", 2001);
                    NavMenu.SelectPage(2001);
                    NavMenu.Enabled = false;
                    NavMenu.Visible = false;
                }));
                Globals.AppRenderState = e_App_Render_State.DEACTIVE;
            }

            if (Globals.CurrentUser.Username == string.Empty)
            {
                Globals.AppState = e_App_State.LOGIN;
            }
            else
            {
                Globals.AppState = Globals.ACTIVE_State ? e_App_State.ACTIVE : e_App_State.DEACTIVE;
            }
        }

        private void UpdateUserDisplay()
        {
            this.InvokeIfRequired(() =>
            {
                switch (Globals.CurrentUser.Role)
                {
                    case "Admin":
                        opUser.Text = $"[ADMIN] {Globals.CurrentUser.Username}";
                        opUser.ForeColor = Color.Red;
                        break;
                    case "Operator":
                        opUser.Text = $"[OPERATOR] {Globals.CurrentUser.Username}";
                        opUser.ForeColor = Color.Yellow;
                        break;
                    case "Worker":
                        opUser.Text = $"[WORKER] {Globals.CurrentUser.Username}";
                        opUser.ForeColor = Color.Green;
                        break;
                    default:
                        opUser.Text = "Không xác định";
                        break;
                }
            });
        }

        private void App_State_Process()
        {
            switch (Globals.AppState)
            {
                case e_App_State.LOGIN:
                    HandleLoginStatusDisplay();
                    break;
                case e_App_State.ACTIVE:
                    HandleActiveStatusDisplay();
                    break;
                case e_App_State.DEACTIVE:
                    _pLogin.Show();
                    break;
            }
        }

        private void HandleLoginStatusDisplay()
        {
            Globals.APP_Ready = false;
            Globals.Device_Ready = false;
            this.InvokeIfRequired(() =>
            {
                lblAllStatus.Text = "Chưa đăng nhập";
                lblAllStatus.FillColor = Color.Red;
                lblAllStatus.ForeColor = Color.Yellow;
            });
        }

        private void HandleActiveStatusDisplay()
        {
            Globals.APP_Ready = true;

            if(!AppConfigs.Current.PLC_Duo_Mode)
            {
                Globals.PLC_Connected_02 = true;
            }
            
            if (Globals.CameraMain_State != e_Camera_State.CONNECTED || 
                Globals.CameraSub_State != e_Camera_State.CONNECTED || 
                Globals.PLC_Connected != true || Globals.PLC_Connected_02 != true)
            {
                Globals.Device_Ready = false;
                this.InvokeIfRequired(() =>
                {
                    lblAllStatus.Text = "Lỗi thiết bị";
                    lblAllStatus.FillColor = Color.Red;
                    lblAllStatus.ForeColor = Color.Yellow;
                });
            }
            else
            {
                Globals.Device_Ready = true;
            }

            if (Globals.APP_Ready && Globals.Device_Ready)
            {
                UpdateProductionStatusDisplay();
            }
        }

        private void UpdateProductionStatusDisplay()
        {
            switch (Globals.Production_State)
            {
                case Production.e_Production_State.NoSelectedPO:
                    SetStatusDisplay("Chưa chọn đơn hàng", Color.Yellow, Color.Black);
                    break;
                case Production.e_Production_State.Ready:
                    SetStatusDisplay("Sẵn sàng sản xuất", Color.Yellow, Color.Black);
                    break;
                case Production.e_Production_State.Running:
                    SetStatusDisplay("Đang sản xuất", Color.Green, Color.White);
                    break;
                case Production.e_Production_State.Completed:
                    SetStatusDisplay("Đã kết thúc đơn", Color.Blue, Color.White);
                    break;
                case Production.e_Production_State.Editing:
                case Production.e_Production_State.Editting_ProductionDate:
                    SetStatusDisplay("Đang chỉnh", Color.Yellow, Color.Black);
                    break;
                case Production.e_Production_State.Saving:
                    SetStatusDisplay("Đang lưu", Color.Yellow, Color.Black);
                    break;
                case Production.e_Production_State.Error:
                    SetStatusDisplay("Lỗi sản xuất", Color.Red, Color.Yellow);
                    break;
            }
        }

        private void SetStatusDisplay(string text, Color fillColor, Color foreColor)
        {
            this.InvokeIfRequired(() =>
            {
                lblAllStatus.Text = text;
                lblAllStatus.FillColor = fillColor;
                lblAllStatus.ForeColor = foreColor;
            });
        }
        #endregion

        #region Private Methods - Background Processing
        private void Main_Process_Async()
        {
            try
            {
                while (!WK_Main_Proccess.CancellationPending)
                {
                    try
                    {
                        opClock.Text = DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss.fff");
                        lblStatus.Text = Globals.Production_State.ToString();
                        Login_Process();
                        App_State_Process();
                    }
                    catch (Exception ex)
                    {
                        Globals.Log.WriteLogAsync("System", e_LogType.Error, ErrorCodes.Main.MAIN_PROCESS_ERROR + ex);
                        this.ShowErrorDialog($"[{ErrorCodes.Main.MAIN_PROCESS_ERROR}] {ErrorCodes.GetErrorDescription(ErrorCodes.Main.MAIN_PROCESS_ERROR)}: {ex.Message}");
                    }
                    Thread.Sleep(100);
                }
            }
            catch (TaskCanceledException) { }
            finally
            {
                _mainProcessStopped.Set();
            }
        }

        private void Start_Main_Process_Task()
        {
            WK_Main_Proccess.WorkerSupportsCancellation = true;
            WK_Main_Proccess.DoWork += (s, e) => Main_Process_Async();
            WK_Main_Proccess.RunWorkerCompleted += (s, e) =>
            {
                var recoveryGeneration = Volatile.Read(ref _restartMainProcessAfterUpdateFailureGeneration);
                if (recoveryGeneration != 0)
                {
                    Volatile.Write(ref _restartMainProcessAfterUpdateFailureGeneration, 0);
                    _mainProcessStopped.Reset();
                    WK_Main_Proccess.RunWorkerAsync();
                    lock (_updateRecoverySync)
                    {
                        if (_recoveryPending && _recoveryGeneration == recoveryGeneration)
                            _workerRecoveryReady = true;
                    }
                    TryCompleteUpdateRecovery(out _);
                }
            };
            WK_Main_Proccess.RunWorkerAsync();
        }

        #endregion
    }
}
