using MASAN_SERIALIZATION.Configs;
using MASAN_SERIALIZATION.Dialogs;
using MASAN_SERIALIZATION.Enums;
using MASAN_SERIALIZATION.Helpers;
using MASAN_SERIALIZATION.Production;
using MASAN_SERIALIZATION.Utils;
using SpT.Logs;
using Sunny.UI;
using System;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MASAN_SERIALIZATION.Views.ProductionInfo
{
    public partial class PPOInfo : UIPage
    {
        #region Private Fields

        private LogHelper<e_LogType> _pageLogger;
        private int _processCounter = 10;
        private volatile bool IsRender = false;
        private volatile string _validatedOrderNo;
        private readonly object _renderLock = new object();

        private readonly BackgroundWorker _mainProcessWorker = new BackgroundWorker()
        {
            WorkerSupportsCancellation = true
        };

        private readonly BackgroundWorker _savingWorker = new BackgroundWorker()
        {
            WorkerSupportsCancellation = true
        };

        #endregion

        #region Constructor and Initialization

        public PPOInfo()
        {
            InitializeComponent();
        }

        public void START()
        {
            InitializeLogger();
            InitializeOrderNoComboBox();
            InitializeBackgroundWorkers();
            StartMainProcess();
        }

        private void InitializeLogger()
        {
            string logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MASAN-SERIALIZATION", "Logs", "Pages", "PPOlog.ptl"
            );
            _pageLogger = new LogHelper<e_LogType>(logPath);
        }

        private void InitializeOrderNoComboBox()
        {
            var loadResult = Globals.ProductionData.getfromMES.MES_Load_OrderNo_ToComboBox(ipOrderNO);
            if (!loadResult.issucess)
            {
                string errorResponse = $"{{\"error\":\"{loadResult.message}\"}}";
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    "Tạo thất bại danh sách đơn hàng từ MES", errorResponse);
            }
        }

        private void InitializeBackgroundWorkers()
        {
            _mainProcessWorker.DoWork += (s, e) => ProcessMainLoop();
            _savingWorker.DoWork += (s, e) => ExecuteSavingProcess();
        }

        private void StartMainProcess()
        {
            if (!_mainProcessWorker.IsBusy)
            {
                _mainProcessWorker.RunWorkerAsync();
            }
            else
            {
                this.ShowErrorDialog("Vui lòng không thao tác liên tiếp nhiều lần");
            }
        }

        private void PPOInfo_Initialize(object sender, EventArgs e)
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction,
                "Người dùng mở giao diện chỉnh thông tin sản xuất");
        }

        private void PPOInfo_Finalize(object sender, EventArgs e)
        {
            // Clean up resources if needed
        }

        #endregion

        #region Main Process Loop

        private void ProcessMainLoop()
        {
            try
            {
                while (!_mainProcessWorker.CancellationPending)
                {
                    try
                    {
                        ProcessProductionState();
                    }
                    catch (Exception ex)
                    {
                        this.InvokeIfRequired(() =>
                        {
                            UpdateStatusMessage("Đã xảy ra lỗi trong quá trình xử lý, Vui lòng kiểm tra nhật ký để biết thêm chi tiết.", Color.Red);
                            this.ShowErrorDialog($"Lỗi EM0523 trong quá trình xử lý: {ex.Message}");
                        });
                        HandleProcessError(ex);
                    }
                    Thread.Sleep(100);
                }
            }
            catch (TaskCanceledException) { }
        }

        private void ProcessProductionState()
        {
            _processCounter++;

            switch (Globals.Production_State)
            {
                case e_Production_State.NoSelectedPO:
                    HandleNoSelectedPOState();
                    break;
                case e_Production_State.Start:

                    if (Globals.CurrentUser.Username.Length > 1)
                    {
                        HandleStartState();
                    }
                    break;
                case e_Production_State.Loading:
                    HandleLoadingState();
                    break;
                case e_Production_State.Ready:
                    HandleReadyState();
                    break;
                case e_Production_State.Running:
                    HandleRunningState();
                    break;
                case e_Production_State.Saving:
                    HandleSavingState();
                    break;
                case e_Production_State.Checking_Queue:
                    HandleCheckingQueueState();
                    break;
                case e_Production_State.Checking_PO_Info:
                    break;
                case e_Production_State.Camera_Processing:
                    break;
                case e_Production_State.Pushing_new_PO_to_PLC:
                    break;
                case e_Production_State.Pushing_continue_PO_to_PLC:
                    break;
                case e_Production_State.Completed:

                    if (_processCounter > 50)
                    {
                        Task.Run(() => RenderOrderInfo());
                        _processCounter = 0;
                    }

                    this.InvokeIfRequired(() =>
                    {
                        if(btnRUN.Enabled)
                        {
                            UpdateStatusMessage("Đơn hàng đã hoàn thành, Vui lòng chọn đơn hàng khác.", Color.Red);
                            btnPO.Enabled = true;
                            btnResetPO.Enabled = false;
                            btnRUN.Enabled = false;
                            btnProductionDate.Enabled = false;
                        }
                        
                    });
                    break;
                case e_Production_State.Editing:
                    break;
                case e_Production_State.Editting_ProductionDate:
                    break;
                case e_Production_State.Error:
                    break;
                case e_Production_State.Pushing_to_Dic:
                    break;
                case e_Production_State.Pause:
                    break;
                case e_Production_State.Waiting_Stop:
                    if (_processCounter > 50)
                    {
                        Task.Run(() => RenderOrderInfo());
                        _processCounter = 0;
                    }
                    break;
                case e_Production_State.Check_After_Completed:
                    break;
                case e_Production_State.ThieuSanPham:
                    HandleThieuSanPhamState();
                    break;
                case e_Production_State.KiemTraThieu:
                    HandleKiemTraThieuState();
                    break;
                // Other states can be handled as needed
                default:
                    break;
            }
        }

        private void HandleProcessError(Exception ex)
        {
            Globals.Log.WriteLogAsync("System", e_LogType.Error, $"Lỗi trong Main_Process_Async: {ex.Message}");
            this.InvokeIfRequired(() =>
            {
                UpdateStatusMessage("Đã xảy ra lỗi trong quá trình xử lý, Vui lòng kiểm tra nhật ký để biết thêm chi tiết.", Color.Red);
                this.ShowErrorDialog($"Lỗi EM05 trong quá trình xử lý: {ex.Message}");
            });
        }

        #endregion

        #region Production State Handlers

        private void HandleNoSelectedPOState()
        {
            if (!btnPO.Enabled)
            {
                this.InvokeIfRequired(() => {
                    btnPO.Enabled = true;
                    btnResetPO.Enabled = true;
                });
            }
        }

        private void HandleStartState()
        {
            TResult lastPOResult = Globals.ProductionData.getDataPO.GetLastPO();

            if (lastPOResult.issuccess && lastPOResult.data != null && lastPOResult.data.Rows.Count > 0)
            {
                ProcessLastPOSuccess(lastPOResult);
            }
            else
            {
                HandleNoLastPO();
            }
        }

        /// <summary>
        /// Kiểm tra PO đang chạy dở dang và kiểm tra dictionary
        /// </summary>
        private void CheckRunningPOAndDictionary(string orderNo)
        {
            try
            {
                // 1. Kiểm tra xem PO có đang chạy dở dang không (có records chưa?)
                TResult recordCountResult = Globals.ProductionData.getDataPO.Get_Record_Count(orderNo);

                if (recordCountResult.issuccess && recordCountResult.count > 0)
                {
                    this.InvokeIfRequired(() =>
                    {
                        UpdateStatusMessage($"Phát hiện PO đang chạy dở dang với {recordCountResult.count} bản ghi. Đang kiểm tra dictionary...", Color.Orange);
                    });

                    _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Info,
                        $"Phát hiện PO {orderNo} đang chạy dở dang với {recordCountResult.count} bản ghi");
                }

                // 2. Kiểm tra dictionary có đủ số mã không
                TResult mesCountResult = Globals.ProductionData.getfromMES.Get_Unique_Code_MES_Count(orderNo);
                TResult dictCountResult = Globals.ProductionData.getDataPO.Check_Dictionary_Codes_Count(orderNo);

                if (mesCountResult.issuccess && dictCountResult.issuccess)
                {
                    int mesCount = mesCountResult.count;
                    int dictCount = dictCountResult.count;

                    if (dictCount < mesCount)
                    {
                        int missingCount = mesCount - dictCount;

                        this.InvokeIfRequired(() =>
                        {
                            UpdateStatusMessage($"Dictionary thiếu {missingCount} mã ({dictCount}/{mesCount}). Đang bổ sung...", Color.Red);
                        });

                        _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Warning,
                            $"Dictionary thiếu {missingCount} mã. Đang bổ sung từ MES...");

                        // 3. Bổ sung mã thiếu vào dictionary
                        TResult addResult = Globals.ProductionData.getDataPO.Check_And_Add_Missing_Codes_To_Dictionary(
                            orderNo, Globals.ProductionData.getfromMES);

                        if (addResult.issuccess)
                        {
                            this.InvokeIfRequired(() =>
                            {
                                UpdateStatusMessage($"Đã bổ sung {addResult.count} mã vào dictionary thành công!", Color.Green);
                                this.ShowSuccessTip($"Đã bổ sung {addResult.count} mã thiếu vào dictionary");
                            });

                            _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Info,
                                $"Đã bổ sung {addResult.count} mã vào dictionary thành công. {addResult.message}");
                        }
                        else
                        {
                            this.InvokeIfRequired(() =>
                            {
                                UpdateStatusMessage($"Lỗi khi bổ sung mã: {addResult.message}", Color.Red);
                                this.ShowErrorDialog($"Lỗi PP_DICT001: {addResult.message}");
                            });

                            _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                                $"Lỗi khi bổ sung mã vào dictionary: {addResult.message}");
                        }
                    }
                    else
                    {
                        _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Info,
                            $"Dictionary đã đủ số lượng mã ({dictCount}/{mesCount})");
                    }
                }
            }
            catch (Exception ex)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"Lỗi khi kiểm tra PO và dictionary: {ex.Message}");

                this.InvokeIfRequired(() =>
                {
                    this.ShowErrorDialog($"Lỗi PP_CHECK001: {ex.Message}");
                });
            }
        }

        private void ProcessLastPOSuccess(TResult lastPO)
        {
            Globals.Production_State = e_Production_State.Checking_PO_Info;
            if(lastPO.data != null)
            {
                Globals.ProductionData.orderNo = lastPO.data.Rows[0]["orderNo"].ToString();
            }

            TResult orderDetailResult = Globals.ProductionData.getfromMES.ProductionOrder_Detail(Globals.ProductionData.orderNo);
            if (orderDetailResult.issuccess && ipOrderNO.Items.Count > 0)
            {
                // Dictionary được bổ sung đồng bộ trong ExecuteSavingProcess trước khi Ready.
                Globals.Production_State = e_Production_State.Loading;
            }
            else
            {
                HandleOrderNotFound(orderDetailResult.message);
            }
        }

        private void HandleNoLastPO()
        {
            this.InvokeIfRequired(() =>
            {
                UpdateStatusMessage("Không có đơn hàng nào được chọn. Vui lòng chọn đơn hàng để tiếp tục.", Color.Teal);
            });
            Globals.Production_State = e_Production_State.NoSelectedPO;
        }

        private void HandleOrderNotFound(string errorMessage)
        {
            this.InvokeIfRequired(() =>
            {
                this.ShowErrorDialog($"Lỗi PP404: {errorMessage}");
                UpdateStatusMessage("Không tìm thấy đơn hàng trong hệ thống MES, Vui lòng chọn đơn hàng khác.", Color.Red);
            });
            Globals.Production_State = e_Production_State.NoSelectedPO;
        }

        private void HandleLoadingState()
        {
            if (TrySelectOrderInComboBox())
            {
                Task.Delay(2000).Wait();
                Globals.Production_State = e_Production_State.Saving;
            }
            else
            {
                HandleOrderNotInList();
            }
        }

        private bool TrySelectOrderInComboBox()
        {
            foreach (var item in ipOrderNO.Items)
            {
                if (item is DataRowView drv && drv["orderNo"].ToString() == Globals.ProductionData.orderNo)
                {
                    this.InvokeIfRequired(() => ipOrderNO.SelectedIndex = ipOrderNO.Items.IndexOf(item));
                    return true;
                }
            }
            return false;
        }

        private void HandleOrderNotInList()
        {
            SetEditMode();
            this.ShowErrorDialog("Lỗi PP041: Đơn hàng không tồn tại trong danh sách, Vui lòng chọn đơn hàng khác.");
            _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, "Đơn hàng không tồn tại trong danh sách");
            
            Globals.Production_State = e_Production_State.NoSelectedPO;
        }

        private void HandleReadyState()
        {
            if (_processCounter > 50)
            {
                Task.Run(() => RenderOrderInfo());
                _processCounter = 0;
            }

            // Hiển thị cảnh báo từ Globals.Canhbao nếu có
            if (!string.IsNullOrEmpty(Globals.Canhbao) && Globals.Canhbao.Contains("mã trùng với dữ liệu cũ"))
            {
                this.InvokeIfRequired(() =>
                {
                    UpdateStatusMessage(Globals.Canhbao, Color.Orange);
                });
                // Không xóa cảnh báo để người dùng có thể xem lại
            }

            CheckOrderStatus();
        }

        private void CheckOrderStatus()
        {
            if (Globals.ProductionData.counter.totalCount > 0)
            {
                HandleRunningOrder();
            }

            if (IsOrderCompleted())
            {
                HandleCompletedOrder();
            }
        }

        private void HandleRunningOrder()
        {
            this.InvokeIfRequired(() =>
            {
                UpdateStatusMessage("Đơn hàng đang chạy, chỉ có thể chỉnh ngày sản xuất - Trong trường hợp muốn hủy PO vui lòng nhấn phần cài đặt -> hủy PO và làm theo hướng dẫn", Color.Red);
                if (!btnProductionDate.Enabled)
                {
                    btnProductionDate.Enabled = true;
                    btnPO.Enabled = false;
                    btnResetPO.Enabled = false;
                }
            });
        }

        private bool IsOrderCompleted()
        {
            return Globals.ProductionData.counter.passCount >= Globals.ProductionData.orderQty.ToInt32() && Globals.ProductionData.counter.passCount > 0;
        }

        private bool IsOrderDeleted()
        {
            return Globals.ProductionData.getDataPO.Is_PO_Deleted(ipOrderNO.Text);
        }

        private void HandleCompletedOrder()
        {
            this.InvokeIfRequired(() =>
            {
                UpdateStatusMessage("Đơn hàng đã đủ số lượng, Vui lòng chọn đơn hàng khác.", Color.Red);
                if (!btnProductionDate.Enabled)
                {
                    btnProductionDate.Enabled = false;
                    btnPO.Enabled = true;
                    btnResetPO.Enabled = false;
                    btnRUN.Enabled = false;
                }
            });
            lock (Globals.PoTransitionLock)
            {
                if (Globals.Production_State == e_Production_State.Ready && !Globals_Database.HasPendingWork)
                    Globals.Production_State = e_Production_State.Completed;
            }
        }

        private void HandleRunningState()
        {
            if (_processCounter > 50)
            {
                Task.Run(() => RenderOrderInfo());
                _processCounter = 0;
            }

            if (!btnRUN.Enabled)
            {
                this.InvokeIfRequired(() =>
                {
                    ConfigureStopButton();
                    btnProductionDate.Enabled = false;
                });
            }

            if (IsOrderCompleted())
            {
                Globals.Production_State = e_Production_State.Waiting_Stop;
                //Globals.Production_State = e_Production_State.Checking_Queue;
            }
        }

        private void ConfigureStopButton()
        {
            btnRUN.Text = "Dừng sản xuất";
            btnRUN.FillColor = Color.Red;
            btnRUN.Symbol = 61517;
            btnRUN.Enabled = true;
        }

        private void HandleSavingState()
        {
            if (!_savingWorker.IsBusy && ValidateOrderForSaving())
            {
                this.InvokeIfRequired(() =>
                {
                    UpdateStatusMessage("Đang lưu dữ liệu, Vui lòng đợi trong giây lát...", Color.Teal);
                });
                _savingWorker.RunWorkerAsync();
            }
        }

        private bool ValidateOrderForSaving()
        {
            if (IsRender || _validatedOrderNo != ipOrderNO.Text || opOrderQty.Text.ToInt32() <= 0)
            {
                SetEditMode();
                Globals.Production_State = e_Production_State.Editing;
                return false;
            }
            if (Globals.ProductionData.getDataPO.Is_PO_Deleted(ipOrderNO.Text))
            {
                this.ShowErrorDialog("Lỗi PP02: Đơn hàng đã bị xóa, Vui lòng chọn đơn hàng khác.");
                SetEditMode();
                Globals.Production_State = e_Production_State.Editing;
                return false;
            }

            if (Globals.ProductionData.getDataPO.Is_PO_Completed(ipOrderNO.Text))
            {
                this.InvokeIfRequired(() =>
                {
                    UpdateStatusMessage("Đơn hàng đã hoàn thành, Vui lòng chọn đơn hàng khác.", Color.Red);
                    this.ShowErrorDialog("Lỗi PP03: Đơn hàng đã hoàn thành, Vui lòng chọn đơn hàng khác.");
                });
                SetEditMode();
                Globals.Production_State = e_Production_State.Editing;
                return false;
            }

            if (opCZCodeCount.Text.ToInt32() < opOrderQty.Text.ToInt32())
            {
                this.InvokeIfRequired(() =>
                {
                    UpdateStatusMessage("Số lượng mã CZ gửi xuống chưa đủ, Vui lòng kiểm tra lại.", Color.Red);
                    this.ShowErrorDialog("Lỗi PP04: Số lượng mã MES gửi xuống chưa đủ");
                });
                SetEditMode();
                Globals.Production_State = e_Production_State.Editing;
                return false;
            }

            return true;
        }

        private void HandleCheckingQueueState()
        {
            if (System.Threading.Volatile.Read(ref Globals.PendingCameraRequests) > 0 || Globals_Database.Insert_Product_To_Record_Queue.Count > 0 || Globals_Database.Update_Product_To_SQLite_Queue.Count > 0 || Globals_Database.Insert_Product_To_Record_CS_Queue.Count > 0 || Globals_Database.Update_Product_To_Record_Carton_Queue.Count > 0 ||Globals_Database.aWS_Recive_Datas.Count > 0 || Globals_Database.Activate_Carton.Count > 0 || Globals_Database.aWS_Send_Datas.Count > 0)
            {
                this.InvokeIfRequired(() =>
                {
                    UpdateStatusMessage("Đang ghi dữ liệu vào cơ sở dữ liệu, Vui lòng đợi trong giây lát...", Color.Teal);
                    this.ShowErrorDialog("Lỗi PP231: Đang có dữ liệu đang được ghi vào cơ sở dữ liệu, Vui lòng đợi trong giây lát.");
                });
            }
            else
            {
                lock (Globals.PoTransitionLock)
                {
                    if (Globals.Production_State == e_Production_State.Checking_Queue && !Globals_Database.HasPendingWork)
                        Globals.Production_State = e_Production_State.Ready;
                }
            }
        }

        /// <summary>
        /// Handle ThieuSanPham state: enable btnResetPO, blink warning text, write alarm to PLC
        /// </summary>
        private void HandleThieuSanPhamState()
        {
            this.InvokeIfRequired(() =>
            {
                btnResetPO.Enabled = true;
            });

            // Start warning: blinking text on opTer + PLC alarm
            ThieuSanPhamHelper.TriggerThieuSanPhamWarning(opTer);
        }

        /// <summary>
        /// Handle KiemTraThieu state: process shortage check logic
        /// TH1: Current carton has 0 products AND previous carton has < 24 -> Reset carton, close app
        /// TH2: Everything else -> Show warning dialog, user contacts supplier
        /// </summary>
        private void HandleKiemTraThieuState()
        {
            // Disable btnResetPO to prevent re-clicking
            this.InvokeIfRequired(() =>
            {
                btnResetPO.Enabled = false;
            });

            try
            {
                string orderNo = Globals.ProductionData.orderNo;

                // 1. Get the current carton (the one with cartonCode != 0 that has the largest ID)
                var maxCartonResult = Globals.ProductionData.getDataPO.Get_Max_Carton_ID(orderNo);
                if (!maxCartonResult.issucess || maxCartonResult.MaxCartonID <= 0)
                {
                    this.InvokeIfRequired(() =>
                    {
                        this.ShowErrorDialog("Lỗi PP_TS01: Không tìm thấy thùng hiện tại.");
                    });
                    Globals.Production_State = e_Production_State.ThieuSanPham;
                    return;
                }

                int currentCartonID = maxCartonResult.MaxCartonID;

                // 2. Get current carton info
                var currentCartonResult = Globals.ProductionData.getDataPO.Get_Carton_Info_By_ID(orderNo, currentCartonID);
                if (!currentCartonResult.issucess || currentCartonResult.Carton == null)
                {
                    this.InvokeIfRequired(() =>
                    {
                        this.ShowErrorDialog("Lỗi PP_TS02: Không lấy được thông tin thùng hiện tại.");
                    });
                    Globals.Production_State = e_Production_State.ThieuSanPham;
                    return;
                }

                string currentCartonCode = currentCartonResult.Carton["cartonCode"].ToString();

                // 3. Check how many products are in the current carton
                var currentProductsResult = Globals.ProductionData.getDataPO.Get_Product_Carton_Records(orderNo, currentCartonID);
                if (!currentProductsResult.issucess || currentProductsResult.Records == null)
                {
                    Globals.Production_State = e_Production_State.ThieuSanPham;
                    return;
                }
                int currentProductCount = currentProductsResult.issucess && currentProductsResult.Records != null
                    ? currentProductsResult.Records.Rows.Count : 0;

                // 4. Check if there is a previous carton
                if (currentCartonID <= 1)
                {
                    // No previous carton exists, this is the first carton
                    this.InvokeIfRequired(() =>
                    {
                        this.ShowErrorDialog(
                            "Lỗi PP_TS03: Thùng đầu tiên thiếu sản phẩm. Vui lòng liên hệ nhà cung cấp để kiểm tra.");
                    });
                    Globals.Production_State = e_Production_State.ThieuSanPham;
                    return;
                }

                int previousCartonID = currentCartonID - 1;

                // 5. Check how many products are in the previous carton
                var previousProductsResult = Globals.ProductionData.getDataPO.Get_Product_Carton_Records(orderNo, previousCartonID);
                if (!previousProductsResult.issucess || previousProductsResult.Records == null)
                {
                    Globals.Production_State = e_Production_State.ThieuSanPham;
                    return;
                }
                int previousProductCount = previousProductsResult.issucess && previousProductsResult.Records != null
                    ? previousProductsResult.Records.Rows.Count : 0;

                // 6. TH1: Current carton has 0 products AND previous carton has < cartonPack (24)
                if (currentProductCount == 0 && previousProductCount < AppConfigs.Current.cartonPack)
                {
                    // Reset current carton: set cartonCode and Start_Datetime to 0
                    bool resetOk = Globals.ProductionData.setDB.Reset_Carton_To_Unassigned(orderNo, currentCartonID);
                    if (!resetOk)
                    {
                        this.InvokeIfRequired(() =>
                        {
                            this.ShowErrorDialog("Lỗi PP_TS04: Không thể reset thùng hiện tại. Vui lòng liên hệ nhà cung cấp.");
                        });
                        Globals.Production_State = e_Production_State.ThieuSanPham;
                        return;
                    }

                    // Clear PLC alarm before closing
                    ThieuSanPhamHelper.StopThieuSanPhamWarning();
                    ThieuSanPhamHelper.ClearPLCAlarm();

                    // Log the action
                    _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Warning,
                        $"TH1 - Reset thùng {currentCartonID} về trạng thái chưa đóng. Thùng trước đó ({previousCartonID}) có {previousProductCount} sản phẩm.");

                    // Close the application
                    this.InvokeIfRequired(() =>
                    {
                        UpdateStatusMessage("Đã reset thùng. Đóng phần mềm...", Color.Orange);
                    });

                    Task.Delay(1500).Wait();
                    Application.Exit();
                    return;
                }

                // 7. TH2: Everything else
                this.InvokeIfRequired(() =>
                {
                    this.ShowErrorDialog(
                        $"Lỗi PP_TS05: Phát hiện thiếu sản phẩm nghiêm trọng!\n\n" +
                        $"Thùng hiện tại (ID: {currentCartonID}, Mã: {currentCartonCode}): {currentProductCount} sản phẩm\n" +
                        $"Thùng trước đó (ID: {previousCartonID}): {previousProductCount} sản phẩm / {AppConfigs.Current.cartonPack} (quy định)\n\n" +
                        $"Vui lòng DỪNG SẢN XUẤT và liên hệ nhà cung cấp để kiểm tra!" +
                        $"THIẾU SẢN PHẨM NGHIÊM TRỌNG");
                });

                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"TH2 - Thiếu sản phẩm nghiêm trọng. Thùng hiện tại (ID:{currentCartonID}): {currentProductCount} sp. Thùng trước (ID:{previousCartonID}): {previousProductCount}/{AppConfigs.Current.cartonPack} sp.");

                Globals.Production_State = e_Production_State.ThieuSanPham;
            }
            catch (Exception ex)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"Lỗi PP_TS06 khi xử lý KiemTraThieu: {ex.Message}");

                this.InvokeIfRequired(() =>
                {
                    this.ShowErrorDialog($"Lỗi PP_TS06: {ex.Message}");
                });

                Globals.Production_State = e_Production_State.ThieuSanPham;
            }
        }

        #endregion

        #region Button Event Handlers

        private void btnPO_Click(object sender, EventArgs e)
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, "Người dùng nhấn nút chọn đơn hàng");
            btnPO.Enabled = false;

            switch (Globals.Production_State)
            {
                case e_Production_State.NoSelectedPO:
                    if (!TryEnterEditing(e_Production_State.NoSelectedPO))
                    {
                        btnPO.Enabled = true;
                        return;
                    }
                    SetEditMode();
                    break;
                case e_Production_State.Ready:
                    HandlePOClickInReadyState();
                    break;

                case e_Production_State.Editing:
                    HandlePOClickInEditingState();
                    break;
                case e_Production_State.Completed:
                    if (!TryEnterEditing(e_Production_State.Completed))
                    {
                        btnPO.Enabled = true;
                        return;
                    }
                    SetEditMode();
                    break;
            }
        }

        private bool TryEnterEditing(e_Production_State expectedState)
        {
            lock (Globals.PoTransitionLock)
            {
                if (Globals.Production_State != expectedState || Globals_Database.HasPendingWork) return false;
                Globals.Production_State = e_Production_State.Editing;
                return true;
            }
        }

        private void HandlePOClickInReadyState()
        {
            TResult recordCountResult = Globals.ProductionData.getDataPO.Get_Record_Count(ipOrderNO.Text);
            if (!recordCountResult.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy thông tin số lượng mã code thất bại: {recordCountResult.message}");
                this.ShowErrorDialog($"Lỗi PP07: {recordCountResult.message}");
                btnPO.Enabled = true;
                return;
            }

            opCZRunCount.Text = recordCountResult.count.ToString();

            if (recordCountResult.count > 0 || Globals.ProductionData.counter.totalCount > 0)
            {
                this.ShowErrorDialog("Lỗi PP097: Đơn hàng đã sản xuất, không thể đổi đơn khác.");
                btnPO.Enabled = true;
                return;
            }

            // Chặn camera/persistence trước khi thay DataSource làm đổi lựa chọn PO.
            if (!TryEnterEditing(e_Production_State.Ready))
            {
                btnPO.Enabled = true;
                return;
            }
            SetEditMode();
            Globals.ProductionData.getfromMES.MES_Load_OrderNo_ToComboBox(ipOrderNO);

            if (ipOrderNO.Items.Count == 0)
            {
                this.ShowErrorDialog("Lỗi PP042: Không có đơn hàng nào trong hệ thống MES, Vui lòng liên hệ quản trị viên.");
                return;
            }
        }

        private void HandlePOClickInEditingState()
        {
            if (IsRender || _validatedOrderNo != ipOrderNO.Text)
            {
                this.ShowErrorDialog("Vui lòng chọn PO và đợi thông tin đơn hàng được kiểm tra đầy đủ.");
                btnPO.Enabled = true;
                return;
            }
            ConfigureSavingMode();
            Globals.Production_State = e_Production_State.Saving;
        }

        private void ConfigureSavingMode()
        {
            btnPO.Enabled = false;
            btnPO.Text = "Đang lưu";
            btnPO.FillColor = Color.Teal;
            btnPO.Symbol = 61508;

            ipOrderNO.ReadOnly = true;
            ipProductionDate.ReadOnly = true;
            ipOrderNO.FillColor = Color.CornflowerBlue;
            ipProductionDate.FillColor = Color.CornflowerBlue;
            ipOrderNO.ForeColor = Color.Black;
            ipProductionDate.ForeColor = Color.Black;

            opTer.Text = "Đang lưu thông tin đơn hàng, Vui lòng đợi trong giây lát...";
        }

        private void ipOrderNO_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (Globals.Production_State == e_Production_State.Editing || Globals.Production_State == e_Production_State.Loading)
            {
                _validatedOrderNo = null;
                Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, $"Người dùng chọn đơn hàng: {ipOrderNO.Text}");
                Task.Run(()=> RenderOrderInfo());
            }
        }

        private void btnRUN_Click(object sender, EventArgs e)
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, "Người dùng nhấn nút RUN");
            
            switch (Globals.Production_State)
            {
                case e_Production_State.Ready:
                    HandleRunButtonInReadyState();
                    break;

                case e_Production_State.Running:
                    HandleRunButtonInRunningState();
                    break;
                case e_Production_State.Pause:
                    this.ShowErrorDialog("Lỗi PP443: Vui lòng hoàn tất các sự kiện trước khi dừng sản xuất");
                    break;
            }
        }

        private void HandleRunButtonInReadyState()
        {
            ConfigurePreparingMode();
            if (!Globals.APP_Ready)
            {
                this.ShowErrorDialog("Lỗi PP590: Ứng dụng chưa sẵn sàng, Vui lòng kiểm tra lại.", false, 5000);
                RestoreAfterRunning();
                return;
            }

            if (!Globals.Device_Ready)
            {
                this.ShowErrorDialog("Lỗi PP591: Thiết bị chưa sẵn sàng, Vui lòng kiểm tra lại.");
                RestoreAfterRunning();
                return;
            }
            Task.Run(() => PrepareProductionData());
        }

        private void PrepareProductionData()
        {
            try
            {
                Thread.Sleep(1000);
                TResult recordsResult = Globals.ProductionData.getDataPO.Get_Records_CameraSub(ipOrderNO.Text);
                if (!recordsResult.issuccess)
                {
                    _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                        $"Lấy dữ liệu đơn hàng thất bại: {recordsResult.message}");
                    this.ShowErrorDialog($"Lỗi PP05: {recordsResult.message}");
                    RestoreAfterRunning();
                    return;
                }

                ResetCounters();
                CalculateCounters(recordsResult.data);
                bool started = false;
                lock (Globals.PoTransitionLock)
                {
                    if (Globals.Production_State == e_Production_State.Ready && !Globals_Database.HasPendingWork)
                    {
                        Globals.Production_State = Globals.ProductionData.counter.totalCount == 0
                            ? e_Production_State.Pushing_new_PO_to_PLC
                            : e_Production_State.Pushing_continue_PO_to_PLC;
                        started = true;
                    }
                }
                if (!started) RestoreAfterRunning();
            }
            catch (Exception ex)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"Lỗi khi chuẩn bị sản xuất: {ex.Message}");
                RestoreAfterRunning();
                this.ShowErrorDialog($"Lỗi PP05: {ex.Message}");
            }
        }

        private void HandleRunButtonInRunningState()
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, "Người dùng nhấn nút dừng sản xuất");
            RestoreAfterRunning();
            Globals.Production_State = e_Production_State.Checking_Queue;
        }

        private void btnProductionDate_Click(object sender, EventArgs e)
        {
            btnProductionDate.Enabled = false;
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, "Người dùng nhấn nút chỉnh ngày sản xuất");

            switch (Globals.Production_State)
            {
                case e_Production_State.Ready:
                    HandleProductionDateInReadyState();
                    break;

                case e_Production_State.Running:
                    this.ShowErrorDialog("Lỗi PP098: Đang chạy sản xuất, không thể chỉnh ngày sản xuất.");
                    break;

                case e_Production_State.Editting_ProductionDate:
                    HandleSaveProductionDate();
                    break;
            }
        }

        private void HandleProductionDateInReadyState()
        {
            if (Globals.ProductionData.counter.totalCount < 0)
            {
                this.ShowErrorDialog("Lỗi PP096: Đơn hàng chưa chạy, không thể chỉnh ngày sản xuất.");
                return;
            }

            if (!TryEnterEditing(e_Production_State.Ready))
            {
                btnProductionDate.Enabled = true;
                this.ShowErrorDialog("Vui lòng đợi dữ liệu đang xử lý được lưu xong trước khi sửa ngày sản xuất.");
                return;
            }
            ConfigureProductionDateEditMode();
        }

        private void ConfigureProductionDateEditMode()
        {
            ipProductionDate.ReadOnly = false;
            ipProductionDate.FillColor = Color.Yellow;
            ipProductionDate.ForeColor = Color.Black;
            btnProductionDate.Text = "Lưu Ngày SX";
            btnProductionDate.FillColor = Color.Green;
            btnProductionDate.Symbol = 61508;
            btnProductionDate.Enabled = true;
            Globals.Production_State = e_Production_State.Editting_ProductionDate;
        }

        private void HandleSaveProductionDate()
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, "Người dùng nhấn nút lưu ngày sản xuất");
            
            var saveResult = Globals.ProductionData.Save_PO(Globals.ProductionData.orderNo, 
                ipProductionDate.Value.ToString("yyyy-MM-dd HH:mm:ss"), Globals.CurrentUser.Username);

            if (saveResult.issucces)
            {
                Globals.ProductionData.productionDate = ipProductionDate.Value.ToString("yyyy-MM-dd HH:mm:ss");
                this.ShowSuccessTip("Lưu ngày sản xuất thành công");
                RestoreProductionDateMode();
                Globals.Production_State = e_Production_State.Ready;
            }
            else
            {
                this.ShowErrorDialog($"Lỗi PP100: {saveResult.message}");
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lưu ngày sản xuất thất bại: {saveResult.message}");
            }

            btnProductionDate.Enabled = true;
        }

        private void RestoreProductionDateMode()
        {
            btnProductionDate.Text = "Sửa Ngày SX";
            btnProductionDate.FillColor = Color.CornflowerBlue;
            ipProductionDate.ReadOnly = true;
            ipProductionDate.FillColor = Color.CornflowerBlue;
            ipProductionDate.ForeColor = Color.Black;

            Globals.ProductionData.productionDate = ipProductionDate.Value.ToString("yyyy-MM-dd HH:mm:ss.fff");
        }

        #endregion

        #region Data Operations

        public void RenderOrderInfo()
        {
            // Một tác vụ cũ không được ghi thông tin PO lên lựa chọn mới.
            lock (_renderLock)
            {
            IsRender = true;
            _validatedOrderNo = null;
            try
            {
                string selectedOrder = null;
                this.InvokeIfRequired(() => selectedOrder = ipOrderNO.Text);
                TResult orderInfoResult = Globals.ProductionData.getfromMES.ProductionOrder_Detail(selectedOrder);
                //lấy thông tin productionDate đã chỉnh
                var POlog = Globals.ProductionData.getDataPO.Get_PO_Run_History_By_OrderNo(selectedOrder);

                if (POlog.issucess && POlog.logPO.Rows.Count > 0)
                {
                    this.InvokeIfRequired(() =>
                    {
                        if (ipOrderNO.Text == selectedOrder)
                            ipProductionDate.Value = DateTime.Parse(POlog.logPO.Rows[0]["productionDate"].ToString());
                    });

                }

                if (!orderInfoResult.issuccess)
                {
                    _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                        $"Lấy thông tin đơn hàng thất bại: {orderInfoResult.message}");
                    this.ShowErrorDialog($"Lỗi PP06: {orderInfoResult.message}");
                    return;
                }

                if (!ValidateDatabaseFile(orderInfoResult.data, selectedOrder)) return;
                TResult codeCountResult = Globals.ProductionData.getfromMES.Get_Unique_Code_MES_Count(selectedOrder);
                if (!codeCountResult.issuccess) return;
                this.InvokeIfRequired(() =>
                {
                    if (ipOrderNO.Text != selectedOrder) return;
                    UpdateOrderInfoUI(orderInfoResult, codeCountResult);
                    _validatedOrderNo = selectedOrder;
                });
                LoadCountersAsync();
            }
            finally
            {
                IsRender = false;
            }
            }
        }

        private bool ValidateDatabaseFile(DataTable PO, string selectedOrder)
        {
            string orderQty = PO.Rows[0]["orderQty"].ToString();

            var checkResult = Globals.ProductionData.Check_Database_File(selectedOrder,
                orderQty);
            if (!checkResult.issucess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Không tìm thấy dữ liệu đơn hàng: {ipOrderNO.Text}");
                this.ShowErrorDialog($"Lỗi EA001, Vui lòng liên hệ nhà cung cấp để kiểm tra lỗi này, Đây là lỗi VÔ CÙNG NGHIÊM TRỌNG");
            }
            return checkResult.issucess;
        }

        private TResult GetCodeCount()
        {
            TResult codeCountResult = Globals.ProductionData.getfromMES.Get_Unique_Code_MES_Count(ipOrderNO.Text);
            if (!codeCountResult.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy thông tin số lượng mã code thất bại: {codeCountResult.message}");
                this.ShowErrorDialog($"Lỗi PP08: {codeCountResult.message}");
            }
            return codeCountResult;
        }

        private void UpdateOrderInfoUI(TResult orderInfoResult, TResult codeCountResult)
        {
            this.InvokeIfRequired(() =>
            {
                var row = orderInfoResult.data.Rows[0];
                opCZCodeCount.Text = codeCountResult.count.ToString();
                opProductionLine.Text = row["productionLine"].ToString();
                opOrderQty.Text = row["orderQty"].ToString();
                opCustomerOrderNO.Text = row["customerOrderNo"].ToString();
                opProductName.Text = row["productName"].ToString();
                opProductCode.Text = row["productCode"].ToString();
                opLotNumber.Text = row["lotNumber"].ToString();
                opGTIN.Text = row["gtin"].ToString();
                opShift.Text = row["shift"].ToString();
                opFactory.Text = row["factory"].ToString();
                opSite.Text = row["site"].ToString();
                opUOM.Text = row["uom"].ToString();
                //ipProductionDate.Value = DateTime.Parse(row["productionDate"].ToString());
            });
        }

        private void LoadCountersAsync()
        {
            Task.Run(() =>
            {
                this.InvokeIfRequired(() =>
                {
                    //SetCountersToLoading();
                });

                Task.Delay(1000).Wait();
                    LoadAndDisplayCounters();
            });
        }

        private void SetCountersToLoading()
        {
            opCZRunCount.Text = "Đang tải";
            opPassCount.Text = "Đang tải";
            opFailCount.Text = "Đang tải";
            opAWSFullOKCount.Text = "Đang tải";
            opAWSNotSent.Text = "Đang tải";
            opAWSSentWating.Text = "Đang tải";
        }

        private void LoadAndDisplayCounters()
        {
            var counters = LoadCountersFromDatabase();
            this.InvokeIfRequired(() =>
            {
                opCZRunCount.Text = counters.runCount.ToString();
                opPassCount.Text = counters.passCount.ToString() + "/" + counters.passCameraSub.ToString();
                opFailCount.Text = counters.failCount.ToString();
                opAWSFullOKCount.Text = counters.awsFullOKCount.ToString();
                opAWSNotSent.Text = $"{counters.awsNotSent}/{counters.awsSentFailed}";
                opAWSSentWating.Text = counters.awsSentWaiting.ToString();
                // Sử dụng dữ liệu từ camera sub để hiển thị carton
                // Sử dụng opOrderQty.Text thay vì Globals.ProductionData.orderQty để hiển thị đúng khi chọn PO mới
                int totalCartons = opOrderQty.Text.ToInt() > 0 ? opOrderQty.Text.ToInt() / AppConfigs.Current.cartonPack : 0;
                opCarton.Text = Globals.ProductionData.counter.cartonID.ToString() + "/" + totalCartons + " (CS)";
            });
        }

        private (int runCount, int passCount, int failCount, int awsFullOKCount, int awsNotSent, int awsSentFailed, int awsSentWaiting, int passCameraSub) LoadCountersFromDatabase()
        {
            TResult runCountResult = GetRecordCount();
            TResult passCountResult = GetRecordCountByStatus(e_Production_Status.Pass);

            TResult passCameraSub = GetRecordCountCameraSubByStatus(e_Production_Status.Pass);
            TResult failCountResult = GetRecordCountByStatus(e_Production_Status.Fail);

            TResult notfountCount = GetRecordCountByStatus(e_Production_Status.NotFound);
            TResult readfailCount = GetRecordCountByStatus(e_Production_Status.ReadFail);
            TResult duplicateCount = GetRecordCountByStatus(e_Production_Status.Duplicate);

            int totalfailCount = failCountResult.count +
                notfountCount.count + readfailCount.count + duplicateCount.count;

            TResult awsFullOKResult = GetAWSRecordCount(e_AWS_Send_Status.Sent, e_AWS_Recive_Status.Pending, "!=");
            TResult awsNotSentResult = GetAWSRecordCount(e_AWS_Send_Status.Pending, e_AWS_Recive_Status.Pending, "=", "AND Status != 0 AND cartonCode != 'pending' AND cartonCode != '0' ");
            TResult awsSentFailedResult = GetAWSRecordCount(e_AWS_Send_Status.Failed, e_AWS_Recive_Status.Pending, "=", "AND Status != 0");
            TResult awsSentWaitingResult = GetAWSRecordCount(e_AWS_Send_Status.Sent, e_AWS_Recive_Status.Pending, "=");

            return (runCountResult.count, passCountResult.count, totalfailCount,
                    awsFullOKResult.count, awsNotSentResult.count, awsSentFailedResult.count, awsSentWaitingResult.count, passCameraSub.count);
        }

        private TResult GetRecordCount()
        {
            TResult result = Globals.ProductionData.getDataPO.Get_Record_Count(ipOrderNO.Text);
            if (!result.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy thông tin số lượng mã code thất bại: {result.message}");
                //this.ShowErrorDialog($"Lỗi PP07: {result.message}");
            }
            return result;
        }

        private TResult GetRecordCountByStatus(e_Production_Status status)
        {
            TResult result = Globals.ProductionData.getDataPO.Get_Record_Count_By_Status(ipOrderNO.Text, status);
            if (!result.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy thông tin số lượng record {status} thất bại: {result.message}");
                this.ShowErrorDialog($"Lỗi PP09-14: {result.message}");
            }
            return result;
        }

        private TResult GetRecordCountCameraSubByStatus(e_Production_Status status)
        {
            TResult result = Globals.ProductionData.getDataPO.Get_Record_Count_CameraSub_By_Status(ipOrderNO.Text, status);
            if (!result.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"Lấy thông tin số lượng record camera phụ {status} thất bại: {result.message}");
                this.ShowErrorDialog($"Lỗi PP09-14: {result.message}");
            }
            return result;
        }

        private TResult GetAWSRecordCount(e_AWS_Send_Status sendStatus, e_AWS_Recive_Status receiveStatus, string condition, string additionalCondition = "")
        {
            TResult result = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(ipOrderNO.Text, sendStatus, receiveStatus,condition,additionalCondition);
            if (!result.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy thông tin AWS record thất bại: {result.message}");
                this.ShowErrorDialog($"Lỗi PP11-14: {result.message}");
            }
            return result;
        }

        public void UpdateAWSCounters()
        {
            var orderText = ipOrderNO.Text;
            Globals.ProductionData.awsSendCounter.pendingCount = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(orderText, e_AWS_Send_Status.Pending, e_AWS_Recive_Status.Pending, "=", "AND Status != 0").count;
            Globals.ProductionData.awsSendCounter.sentCount = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(orderText, e_AWS_Send_Status.Sent, e_AWS_Recive_Status.Waiting, "=", "AND Status != 0").count;
            Globals.ProductionData.awsSendCounter.failedCount = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(orderText, e_AWS_Send_Status.Failed, e_AWS_Recive_Status.Waiting, "=", "AND Status != 0").count;
            Globals.ProductionData.awsRecivedCounter.waitingCount = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(orderText, e_AWS_Send_Status.Sent, e_AWS_Recive_Status.Waiting, "=").count;
            Globals.ProductionData.awsRecivedCounter.recivedCount = Globals.ProductionData.getDataPO.Get_Record_Sent_Recive_Count(orderText, e_AWS_Send_Status.Sent, e_AWS_Recive_Status.Waiting, "!=").count;
        }

        public void CalculateCounters(DataTable dataTable)
        {
            if (dataTable == null || dataTable.Rows.Count == 0)
            {
                ResetCounters();
                Globals.ProductionData.counter.cartonID = 1;
                return;
            }

            ProcessDataRows(dataTable);
            CalculateCartonID();
        }

        private void ProcessDataRows(DataTable dataTable)
        {
            foreach (DataRow row in dataTable.Rows)
            {
                string status = row["Status"].ToString();
                Globals.ProductionData.counter.totalCount++;

                UpdateCountersByStatus(status);
            }
        }

        private void UpdateCountersByStatus(string status)
        {
            switch (status)
            {
                case var s when s == e_Production_Status.Pass.ToString():
                    Globals.ProductionData.counter.passCount++;
                    break;
                case var s when s == e_Production_Status.ReadFail.ToString():
                    Globals.ProductionData.counter.readfailCount++;
                    break;
                case var s when s == e_Production_Status.NotFound.ToString():
                    Globals.ProductionData.counter.notfoundCount++;
                    break;
                case var s when s == e_Production_Status.Duplicate.ToString():
                    Globals.ProductionData.counter.duplicateCount++;
                    break;
                case var s when s == e_Production_Status.Error.ToString():
                    Globals.ProductionData.counter.errorCount++;
                    break;
            }

            if (status != e_Production_Status.Pass.ToString())
            {
                Globals.ProductionData.counter.failCount++;
            }
        }

        private void CalculateCartonID()
        {
            if (Globals.ProductionData.counter.passCount == 0)
            {
                Globals.ProductionData.counter.cartonID = 1;
            }
            else
            {
                // Với Records_CameraSub, cartonID được lấy trực tiếp từ database
                // Tìm cartonID lớn nhất từ các record Pass
                TResult recordsResult = Globals.ProductionData.getDataPO.Get_Records_CameraSub(ipOrderNO.Text);
                if (recordsResult.issuccess && recordsResult.data != null && recordsResult.data.Rows.Count > 0)
                {
                    int maxCartonID = 0;
                    foreach (DataRow row in recordsResult.data.Rows)
                    {
                        if (row["Status"].ToString() == e_Production_Status.Pass.ToString())
                        {
                            int currentCartonID = Convert.ToInt32(row["cartonID"]);
                            if (currentCartonID > maxCartonID)
                            {
                                maxCartonID = currentCartonID;
                            }
                        }
                    }
                    
                    // Tính số sản phẩm trong thùng hiện tại
                    int productsInCurrentCarton = 0;
                    foreach (DataRow row in recordsResult.data.Rows)
                    {
                        if (row["Status"].ToString() == e_Production_Status.Pass.ToString() 
                            && Convert.ToInt32(row["cartonID"]) == maxCartonID)
                        {
                            productsInCurrentCarton++;
                        }
                    }
                    
                    // Nếu thùng hiện tại đã đầy, chuyển sang thùng mới
                    if (productsInCurrentCarton >= AppConfigs.Current.cartonPack)
                    {
                        Globals.ProductionData.counter.cartonID = maxCartonID + 1;
                        Globals.ProductionData.counter.carton_Packing_Count = 0;
                    }
                    else
                    {
                        Globals.ProductionData.counter.cartonID = maxCartonID;
                        Globals.ProductionData.counter.carton_Packing_Count = productsInCurrentCarton;
                    }
                }
                else
                {
                    // Fallback về cách tính cũ nếu không có dữ liệu camera sub
                    int packingCount = Globals.ProductionData.counter.passCount % AppConfigs.Current.cartonPack;
                    Globals.ProductionData.counter.carton_Packing_Count = packingCount;
                    
                    Globals.ProductionData.counter.cartonID = packingCount == 0
                        ? Globals.ProductionData.counter.passCount / AppConfigs.Current.cartonPack
                        : (Globals.ProductionData.counter.passCount / AppConfigs.Current.cartonPack) + 1;
                }
            }
        }

        private void ExecuteSavingProcess()
        {
            Task.Delay(1000).Wait();
            try
            {
                if (!SaveProductionData()) return;

                // QUAN TRỌNG: Kiểm tra và tạo database trước khi load records
                var checkDbResult = Globals.ProductionData.Check_Database_File(
                    ipOrderNO.Text,
                    opOrderQty.Text);

                if (!checkDbResult.issucess)
                {
                    _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                        $"Không thể tạo database: {checkDbResult.message}");
                    this.InvokeIfRequired(() => {
                        this.ShowErrorDialog($"Lỗi EA001: {checkDbResult.message}");
                        UpdateStatusMessage("Không thể tạo file dữ liệu. Vui lòng kiểm tra lại.", Color.Red);
                    });
                    Globals.Production_State = e_Production_State.NoSelectedPO;
                    return;
                }

                TResult recordsResult = LoadProductionRecords();

                if (!recordsResult.issuccess)
                {
                    Globals.Production_State = e_Production_State.NoSelectedPO;
                    return;
                }

                // Chờ refill hoàn tất trước khi cho camera nạp dictionary và nhận mã.
                var refillResult = Globals.ProductionData.getDataPO.Check_And_Add_Missing_Codes_To_Dictionary(
                    Globals.ProductionData.orderNo, Globals.ProductionData.getfromMES);
                if (!refillResult.issuccess)
                {
                    HandleSaveError(refillResult.message);
                    return;
                }
                Globals_Database.Dictionary_ProductionCode_Data.Clear();
                Globals_Database.Dictionary_ProductionCode_CameraSub_Data.Clear();
                Globals_Database.Dictionary_ProductionCarton_Data.Clear();
                ResetAndCalculateCounters(recordsResult);

                SaveToDatabase();
            }
            catch (Exception ex)
            {
                HandleSaveException(ex);
            }
        }

        private bool SaveProductionData()
        {
            string captured_orderNo = ipOrderNO.Text;
            string captured_productionLine = opProductionLine.Text;
            string captured_uom = opUOM.Text;
            string captured_orderQty = opOrderQty.Text;
            string captured_customerOrderNo = opCustomerOrderNO.Text;
            string captured_productName = opProductName.Text;
            string captured_productCode = opProductCode.Text;
            string captured_lotNumber = opLotNumber.Text;
            string captured_gtin = opGTIN.Text;
            string captured_shift = opShift.Text;
            string captured_factory = opFactory.Text;
            string captured_site = opSite.Text;
            string captured_productionDate = ipProductionDate.Text;
            string captured_totalCZCode = opCZCodeCount.Text;
            lock (Globals.PoTransitionLock)
            {
                if (Globals.Production_State != e_Production_State.Saving || Globals_Database.HasPendingWork) return false;
                Globals.ProductionData.orderNo = captured_orderNo;
                Globals.ProductionData.productionLine = captured_productionLine;
                Globals.ProductionData.uom = captured_uom;
                Globals.ProductionData.orderQty = captured_orderQty;
                Globals.ProductionData.customerOrderNo = captured_customerOrderNo;
                Globals.ProductionData.productName = captured_productName;
                Globals.ProductionData.productCode = captured_productCode;
                Globals.ProductionData.lotNumber = captured_lotNumber;
                Globals.ProductionData.gtin = captured_gtin;
                Globals.ProductionData.shift = captured_shift;
                Globals.ProductionData.factory = captured_factory;
                Globals.ProductionData.site = captured_site;
                Globals.ProductionData.productionDate = captured_productionDate;
                Globals.ProductionData.totalCZCode = captured_totalCZCode;
                return true;
            }
        }

        private TResult LoadProductionRecords()
        {
            while(IsRender)
            {
                Task.Delay(500).Wait();
            }

            TResult result = Globals.ProductionData.getDataPO.Get_Records_CameraSub(ipOrderNO.Text);
            if (!result.issuccess)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                    $"Lấy dữ liệu đơn hàng thất bại: {result.message}");
                this.ShowErrorDialog($"Lỗi PP05121: {result.message}");
                Globals.Production_State = e_Production_State.NoSelectedPO;
            }
            return result;
        }

        private void ResetAndCalculateCounters(TResult recordsResult)
        {
            ResetCounters();
            CalculateCounters(recordsResult.data);
            UpdateAWSCounters();
        }

        private void SaveToDatabase()
        {
            try
            {
               // var productionDateUtc = DateTime.ParseExact(ipProductionDate.Text, "dd-MM-yyyy HH:mm:ss", null);

                var saveResult = Globals.ProductionData.Save_PO(ipOrderNO.Text,
                    ipProductionDate.Text, Globals.CurrentUser.Username);

                if (saveResult.issucces)
                {
                    HandleSaveSuccess();
                    Globals.Production_State = e_Production_State.Ready;
                }
                else
                {
                    HandleSaveError(saveResult.message);
                }
            }
            catch (Exception ex)
            {
                HandleSaveException(ex);
            }

        }

        private void HandleSaveSuccess()
        {
            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction, 
                $"Người dùng đã lưu đơn hàng: {ipOrderNO.Text}");

            this.InvokeIfRequired(() =>
            {
                this.ShowSuccessTip("Đã lưu thông tin đơn hàng thành công.");
                UpdateStatusMessage($"Đơn hàng {ipOrderNO.Text} đã được lưu thành công.", Color.Green);
                
                btnPO.Enabled = true;
                btnResetPO.Enabled = true;
                btnRUN.Enabled = true;
                btnPO.Text = "Đổi PO";
            });
        }

        private void HandleSaveError(string message)
        {
            _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                $"Lưu đơn hàng thất bại: {message}");
            this.ShowErrorDialog($"Lỗi PP909: {message}");
            Globals.Production_State = e_Production_State.NoSelectedPO;
        }

        private void HandleSaveException(Exception ex)
        {
            Globals.Production_State = e_Production_State.NoSelectedPO;
            _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error, 
                $"Lỗi khi lưu đơn hàng: {ex.Message}");
            this.ShowErrorDialog($"Lỗi PP088: {ex.Message}");
        }

        #endregion

        #region UI Helper Methods

        private void UpdateStatusMessage(string message, Color color)
        {
            opTer.Text = message;
            opTer.ForeColor = color;
            opTer.Font = new Font("Segoe UI", 12, FontStyle.Bold);
        }

        private void SetEditMode()
        {
            this.InvokeIfRequired(() =>
            {
                if (ipOrderNO.ReadOnly)
                {
                    ipOrderNO.ReadOnly = false;
                    ipProductionDate.ReadOnly = false;
                    ipOrderNO.FillColor = Color.Yellow;
                    ipProductionDate.FillColor = Color.Yellow;
                    ipOrderNO.ForeColor = Color.Black;
                    ipProductionDate.ForeColor = Color.Black;

                    btnPO.Enabled = true;
                    btnPO.FillColor = Color.FromArgb(0, 192, 0);
                    btnPO.Text = "Lưu PO";
                    btnPO.Symbol = 61639;

                    btnResetPO.Enabled = true;
                    //btnClosePO.Text = "Làm mới danh sách";
                    btnRUN.Enabled = false;
                }
            });
        }

        private void ConfigurePreparingMode()
        {
            this.InvokeIfRequired(() =>
            {
                btnRUN.Enabled = false;
                btnRUN.FillColor = Color.Red;
                btnRUN.Text = "Đang chuẩn bị";
                btnRUN.Symbol = 61508;

                btnPO.Enabled = false;
                btnProductionDate.Enabled = false;
                btnResetPO.Enabled = false;
            });
        }

        private void RestoreAfterRunning()
        {
            this.InvokeIfRequired(() =>
            {
                if (Globals.ProductionData.counter.totalCount <= 0)
                {
                    btnPO.Enabled = true;
                    btnPO.FillColor = Color.FromArgb(52, 152, 219);
                    btnPO.Text = "Chọn PO";
                    btnPO.Symbol = 61508;
                    btnResetPO.Enabled = true;
                    btnProductionDate.Enabled = false;
                }
                else
                {
                    btnPO.Enabled = false;
                    btnResetPO.Enabled = false;
                    btnProductionDate.Enabled = true;
                }

                btnRUN.Enabled = true;
                btnRUN.FillColor = Color.FromArgb(0, 192, 0);
                btnRUN.Text = "Chạy sản xuất";
                btnRUN.Symbol = 61515;
            });
        }

        private void ResetCounters()
        {
            Globals.ProductionData.counter.Reset();
            Globals.ProductionData.awsSendCounter.Reset();
            Globals.ProductionData.awsRecivedCounter.Reset();
        }

        #endregion

        private void btnClosePO_Click(object sender, EventArgs e)
        {
            // Only allow click when in ThieuSanPham state
            if (Globals.Production_State != e_Production_State.ThieuSanPham)
            {
                return;
            }

            Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction,
                $"Người dùng nhấn btnResetPO ở trạng thái ThieuSanPham");

            // Transition to KiemTraThieu state
            Globals.Production_State = e_Production_State.KiemTraThieu;
        }

        private void btnReport_Click(object sender, EventArgs e)
        {
            try
            {
                // Kiểm tra xem có đơn hàng nào được chọn không
                if (string.IsNullOrEmpty(ipOrderNO.Text) || ipOrderNO.Text == "TO-123-123")
                {
                    this.ShowWarningDialog("Vui lòng chọn đơn hàng trước khi xem báo cáo!");
                    return;
                }

                // Ghi log người dùng nhấn nút báo cáo
                Globals.Log.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.UserAction,
                    $"Người dùng nhấn nút xem báo cáo chi tiết cho đơn hàng: {ipOrderNO.Text}");

                // Tạo và hiển thị form báo cáo
                using (var reportForm = new Views.Reports.ProductionReportForm(ipOrderNO.Text))
                {
                    reportForm.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                _pageLogger.WriteLogAsync(Globals.CurrentUser.Username, e_LogType.Error,
                    $"Lỗi khi mở báo cáo chi tiết: {ex.Message}");
                this.ShowErrorDialog($"Lỗi khi mở báo cáo chi tiết: {ex.Message}");
            }
        }
    }
}
