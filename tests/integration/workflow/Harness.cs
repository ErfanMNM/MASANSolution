using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace WorkflowRegression
{
    // Chỉ các boundary bên dưới là fake. Mọi quyết định vòng đời được trích từ source.
    internal sealed class FakeControl
    {
        internal string Text = "";
        internal bool Enabled = true, ReadOnly = true;
        internal Color FillColor, ForeColor;
        internal int Symbol;
        internal Font Font;
        internal readonly List<object> Items = new List<object>();
        private DateTime value = new DateTime(2026, 11, 30, 8, 0, 0);
        internal DateTime Value { get { return value; } set { this.value = value; Text = value.ToString("yyyy-MM-dd HH:mm:ss.fff"); } }
    }

    internal enum e_LogType { Info, Warning, Error, UserAction }
    internal sealed class FakeLogger
    {
        internal readonly List<string> Messages = new List<string>();
        internal void WriteLogAsync(string owner, e_LogType kind, string message, string payload = null)
        {
            Messages.Add(message);
            ShutdownEvents.Items.Add("log.enqueue");
            LogFlushRegistry.AcceptedLogs++;
        }
    }

    // Registry là boundary fake; chỉ kiểm hợp đồng gọi/ngoại lệ/thứ tự của FMain.
    // Việc persist log thật thuộc regression của owner SpT.Logs.
    internal static class LogFlushRegistry
    {
        internal static int AcceptedLogs, FlushedLogs, FlushCalls, LastSnapshotCount;
        internal static bool ThrowOnFlush;
        internal static void FlushAll()
        {
            if (System.Threading.Monitor.IsEntered(Globals.PoTransitionLock))
                throw new InvalidOperationException("Flush invoked while lifecycle lock is held.");
            if (Globals.Production_State != e_Production_State.NoSelectedPO)
                throw new InvalidOperationException("Flush invoked before camera admission was frozen.");
            ShutdownEvents.Items.Add("logs.flush");
            FlushCalls++;
            LastSnapshotCount = AcceptedLogs;
            if (ThrowOnFlush) throw new IOException("synthetic flush failure");
            FlushedLogs = LastSnapshotCount;
        }
        internal static void Reset()
        {
            AcceptedLogs = FlushedLogs = FlushCalls = LastSnapshotCount = 0;
            ThrowOnFlush = false;
        }
    }

    internal static class ShutdownEvents
    {
        internal static readonly List<string> Items = new List<string>();
    }

    internal static class Numbers
    {
        internal static int ToInt32(this string value) { int result; return int.TryParse(value, out result) ? result : 0; }
        internal static int ToInt(this string value) { return value.ToInt32(); }
    }

    internal sealed class FakeTask
    {
        private static readonly Queue<Action> scheduled = new Queue<Action>();
        internal static FakeTask Run(Action action) { scheduled.Enqueue(action); return new FakeTask(); }
        internal static FakeTask Delay(int delay) { return new FakeTask(); }
        internal void Wait() { }
        internal static void Drain()
        {
            int count = 0;
            while (scheduled.Count > 0)
            {
                if (++count > 100) throw new InvalidOperationException("Fake scheduler exceeded bounded work budget.");
                scheduled.Dequeue()();
            }
        }
        internal static void Clear() { scheduled.Clear(); }
    }
    internal static class FakeThread { internal static void Sleep(int delay) { } }

    // Chặn process exit thật: phương thức FMain được trích vẫn gọi Environment.Exit.
    internal static class Environment
    {
        internal static int ExitCalls, LastExit;
        internal static void Exit(int value) { ShutdownEvents.Items.Add("process.exit"); ExitCalls++; LastExit = value; }
    }
    internal sealed class FakeWorker
    {
        internal int CancelCalls;
        internal void CancelAsync() { ShutdownEvents.Items.Add("worker.cancel"); CancelCalls++; }
    }

    internal static class AppConfigs
    {
        internal static readonly Config Current = new Config();
        internal sealed class Config { internal int cartonPack = 24; }
    }

    internal static class Globals
    {
        internal static readonly object PoTransitionLock = new object();
        internal static int PendingCameraRequests;
        internal static e_Production_State Production_State;
        internal static ProductionOrder ProductionData;
        internal static bool APP_Ready = true, Device_Ready = true;
        internal static FakeLogger Log = new FakeLogger();
        internal static readonly FakeUser CurrentUser = new FakeUser();
    }
    internal sealed class FakeUser { internal string Username = "synthetic-operator"; }

    internal static partial class Globals_Database
    {
        internal static ConcurrentQueue<object> Update_Product_To_SQLite_Queue = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> Insert_Product_To_Record_Queue = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> Insert_Product_To_Record_CS_Queue = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> Update_Product_To_Record_Carton_Queue = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> Activate_Carton = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> aWS_Recive_Datas = new ConcurrentQueue<object>();
        internal static ConcurrentQueue<object> aWS_Send_Datas = new ConcurrentQueue<object>();
        internal static readonly Dictionary<string, object> Dictionary_ProductionCode_Data = new Dictionary<string, object>();
        internal static readonly Dictionary<string, object> Dictionary_ProductionCode_CameraSub_Data = new Dictionary<string, object>();
        internal static readonly Dictionary<int, object> Dictionary_ProductionCarton_Data = new Dictionary<int, object>();
        internal static IEnumerable<ConcurrentQueue<object>> Queues
        {
            get { return new[] { Update_Product_To_SQLite_Queue, Insert_Product_To_Record_Queue, Insert_Product_To_Record_CS_Queue,
                Update_Product_To_Record_Carton_Queue, Activate_Carton, aWS_Recive_Datas, aWS_Send_Datas }; }
        }
        internal static void Drain()
        {
            object ignored;
            foreach (var queue in Queues) while (queue.TryDequeue(out ignored)) { }
            Globals.PendingCameraRequests = 0;
        }
    }

    internal partial class ProductionOrder
    {
        internal string orderNo = "PO-OLD", productionLine = "LINE", uom = "EA", orderQty = "2", customerOrderNo = "CUSTOMER",
            productName = "SYNTHETIC", productCode = "ITEM", lotNumber = "LOT", gtin = "8930000009999", shift = "1",
            factory = "FACTORY", site = "SITE", productionDate = "2026-11-30 08:00:00.000", totalCZCode = "3";
        internal readonly Product_Counter counter = new Product_Counter();
        internal readonly AWS_Send_Counter awsSendCounter = new AWS_Send_Counter();
        internal readonly AWS_Recived_Counter awsRecivedCounter = new AWS_Recived_Counter();
        internal readonly FakeDao getDataPO = new FakeDao();
        internal readonly FakeMes getfromMES = new FakeMes();
        internal bool DatabaseReady = true, SaveReady = true;
        internal int SaveCalls, DatabaseChecks;
        internal readonly List<string> Calls = new List<string>();
        internal (bool issucess, string message) Check_Database_File(string order, string quantity)
        {
            DatabaseChecks++; Calls.Add("initialize:" + order);
            return (DatabaseReady, "synthetic initialization result");
        }
        internal (bool issucces, string message) Save_PO(string order, string date, string owner)
        {
            SaveCalls++; Calls.Add("save:" + order);
            return (SaveReady, "synthetic save result");
        }
    }

    internal sealed class FakeDao
    {
        internal bool Deleted, Completed, ThrowRecords;
        internal TResult RecordCount = new TResult(true, "synthetic count", 0);
        internal TResult Records = new TResult(true, "synthetic records", 0, Program.EmptyRecords());
        internal TResult Refill = new TResult(true, "synthetic refill", 0);
        internal int RefillCalls;
        internal bool Is_PO_Deleted(string order) { return Deleted; }
        internal bool Is_PO_Completed(string order) { return Completed; }
        internal TResult Get_Record_Count(string order) { return RecordCount; }
        internal TResult Get_Records_CameraSub(string order)
        {
            if (ThrowRecords) throw new IOException("synthetic storage read failure");
            return Records;
        }
        internal (bool issucess, DataTable logPO, string message) Get_PO_Run_History_By_OrderNo(string order)
        {
            var table = new DataTable(); table.Columns.Add("productionDate", typeof(string));
            return (true, table, "synthetic history");
        }
        internal TResult Check_And_Add_Missing_Codes_To_Dictionary(string order, FakeMes mes)
        {
            RefillCalls++; Globals.ProductionData.Calls.Add("refill:" + order); return Refill;
        }
        internal TResult Get_Record_Sent_Recive_Count(string order, e_AWS_Send_Status send, e_AWS_Recive_Status receive, string condition, string additionalCondition = "")
        { return new TResult(true, "synthetic AWS counters"); }
    }

    internal sealed class FakeMes
    {
        internal int Reloads;
        internal TResult Detail = new TResult(true, "synthetic MES", 1, Program.OrderTable());
        internal TResult Count = new TResult(true, "synthetic MES count", 3);
        internal Action OnDetail;
        internal TResult ProductionOrder_Detail(string order) { if (OnDetail != null) OnDetail(); return Detail; }
        internal TResult Get_Unique_Code_MES_Count(string order) { return Count; }
        internal (bool issucess, string message) MES_Load_OrderNo_ToComboBox(FakeControl combo)
        {
            Reloads++; combo.Text = "RELOADED-PLACEHOLDER"; combo.Items.Clear(); combo.Items.Add("PO-NEW");
            return (true, "synthetic combo reload");
        }
    }

    internal partial class PPOInfo
    {
        private volatile bool IsRender;
        private volatile string _validatedOrderNo;
        private readonly object _renderLock = new object();
        private readonly FakeLogger _pageLogger = new FakeLogger();
        private readonly FakeControl ipOrderNO = new FakeControl { Text = "PO-NEW", ReadOnly = true };
        private readonly FakeControl ipProductionDate = new FakeControl();
        private readonly FakeControl opOrderQty = new FakeControl { Text = "2" };
        private readonly FakeControl opCZCodeCount = new FakeControl { Text = "3" };
        private readonly FakeControl opProductionLine = new FakeControl { Text = "LINE" }, opUOM = new FakeControl { Text = "EA" },
            opCustomerOrderNO = new FakeControl { Text = "CUSTOMER" }, opProductName = new FakeControl { Text = "SYNTHETIC" },
            opProductCode = new FakeControl { Text = "ITEM" }, opLotNumber = new FakeControl { Text = "LOT" },
            opGTIN = new FakeControl { Text = "8930000009999" }, opShift = new FakeControl { Text = "1" },
            opFactory = new FakeControl { Text = "FACTORY" }, opSite = new FakeControl { Text = "SITE" },
            opCZRunCount = new FakeControl(), opTer = new FakeControl();
        private readonly FakeControl btnPO = new FakeControl(), btnResetPO = new FakeControl(),
            btnRUN = new FakeControl(), btnProductionDate = new FakeControl();
        internal readonly List<string> Dialogs = new List<string>();
        internal bool ThrowNextInvoke;
        private void InvokeIfRequired(Action action)
        {
            if (ThrowNextInvoke) { ThrowNextInvoke = false; throw new IOException("synthetic UI capture failure"); }
            action();
        }
        private void ShowErrorDialog(string text, bool show = true, int duration = 0) { Dialogs.Add(text); }
        private void ShowSuccessTip(string text) { }
        private void LoadCountersAsync() { }
        internal void ClickPO() { btnPO_Click(null, EventArgs.Empty); }
        internal bool Validate() { return ValidateOrderForSaving(); }
        internal void Save() { ExecuteSavingProcess(); }
        internal void Start() { HandleRunButtonInReadyState(); }
        internal void Stop() { HandleRunButtonInRunningState(); }
        internal void CheckDrain() { HandleCheckingQueueState(); }
        internal void SaveDate() { HandleSaveProductionDate(); }
        internal void StartDateEdit() { HandleProductionDateInReadyState(); }
        internal string Selection { get { return ipOrderNO.Text; } set { ipOrderNO.Text = value; } }
        internal string ValidatedSelection { get { return _validatedOrderNo; } }
        internal bool ComboReadOnly { get { return ipOrderNO.ReadOnly; } }
        internal bool RunEnabled { get { return btnRUN.Enabled; } }
        internal bool POEnabled { get { return btnPO.Enabled; } }
        internal bool RenderBusy { get { return IsRender; } set { IsRender = value; } }
        internal void SetQuantity(string value) { opOrderQty.Text = value; }
        internal void SetDate(DateTime value) { ipProductionDate.Value = value; }
        internal void DateEditForTest() { ipProductionDate.ReadOnly = false; }
        internal bool DateReadOnly { get { return ipProductionDate.ReadOnly; } }
    }

    internal partial class FMain
    {
        private readonly FakeWorker WK_Main_Proccess = new FakeWorker();
        internal int Dialogs;
        private void ShowErrorDialog(string message) { ShutdownEvents.Items.Add("close.dialog"); Dialogs++; }
        internal void ClickClose() { btnAppClose_Click(null, EventArgs.Empty); }
        internal bool PrepareNormalClose() { return TryPrepareApplicationClose(); }
        internal int CancelCalls { get { return WK_Main_Proccess.CancelCalls; } }
    }

    internal static class Program
    {
        private static readonly List<object> results = new List<object>();
        private static int failed;
        internal static DataTable EmptyRecords()
        {
            var table = new DataTable(); table.Columns.Add("Status", typeof(string)); table.Columns.Add("cartonID", typeof(int));
            return table;
        }
        internal static DataTable OrderTable()
        {
            var table = new DataTable();
            foreach (var column in new[] { "orderQty", "productionLine", "customerOrderNo", "productName", "productCode", "lotNumber", "gtin", "shift", "factory", "site", "uom" }) table.Columns.Add(column, typeof(string));
            table.Rows.Add("2", "LINE", "CUSTOMER", "SYNTHETIC", "ITEM", "LOT", "8930000009999", "1", "FACTORY", "SITE", "EA");
            return table;
        }
        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        private static PPOInfo Reset(e_Production_State state = e_Production_State.NoSelectedPO)
        {
            Globals_Database.Drain(); FakeTask.Clear();
            Globals_Database.Dictionary_ProductionCode_Data.Clear();
            Globals_Database.Dictionary_ProductionCode_CameraSub_Data.Clear();
            Globals_Database.Dictionary_ProductionCarton_Data.Clear();
            Globals.ProductionData = new ProductionOrder(); Globals.Production_State = state;
            Globals.APP_Ready = Globals.Device_Ready = true; Globals.Log = new FakeLogger();
            Environment.ExitCalls = Environment.LastExit = 0;
            ShutdownEvents.Items.Clear(); LogFlushRegistry.Reset();
            var page = new PPOInfo(); page.SetDate(new DateTime(2026, 11, 30, 8, 0, 0));
            return page;
        }
        private static void Case(string name, Action test)
        {
            try { test(); results.Add(new { name, passed = true }); Console.WriteLine("PASS " + name); }
            catch (Exception error) { failed++; results.Add(new { name, passed = false, error = error.ToString() }); Console.WriteLine("FAIL " + name + ": " + error.Message); }
        }
        private static PPOInfo Ready()
        {
            var page = Reset();
            page.ClickPO(); Require(Globals.Production_State == e_Production_State.Editing && !page.ComboReadOnly, "First selection did not enter editable mode.");
            page.Selection = "PO-NEW"; page.RenderOrderInfo();
            Require(page.ValidatedSelection == "PO-NEW", "Actual render did not publish validated selection.");
            page.ClickPO(); Require(Globals.Production_State == e_Production_State.Saving, "Validated PO did not enter Saving.");
            Require(page.Validate(), "Valid synthetic PO was rejected.");
            page.Save(); Require(Globals.Production_State == e_Production_State.Ready, "Actual save pipeline did not reach Ready.");
            return page;
        }
        private static void SelectionAndSaveCases()
        {
            Case("first-po-opens-editing", () => {
                var page = Reset(); page.ClickPO();
                Require(Globals.Production_State == e_Production_State.Editing && !page.ComboReadOnly && page.POEnabled, "First PO selection remained locked or entered Saving.");
                Require(Globals.ProductionData.SaveCalls == 0 && Globals.ProductionData.orderNo == "PO-OLD", "Opening selection changed active PO.");
            });
            Case("select-validate-save-ready", () => {
                var page = Ready();
                Require(Globals.ProductionData.orderNo == "PO-NEW" && Globals.ProductionData.SaveCalls == 1 && page.RunEnabled, "Ready PO identity/save/UI mismatch.");
                Require(Globals.ProductionData.Calls.IndexOf("refill:PO-NEW") < Globals.ProductionData.Calls.IndexOf("save:PO-NEW"), "PO was persisted ready before refill completed.");
            });
            Case("selection-without-render-cannot-save", () => {
                var page = Reset(e_Production_State.Editing); page.ClickPO();
                Require(Globals.Production_State == e_Production_State.Editing && page.POEnabled && !page.Validate(), "Unvalidated selection entered Saving.");
            });
            Case("database-validation-failure-blocks-save", () => {
                var page = Reset(e_Production_State.Editing); Globals.ProductionData.DatabaseReady = false;
                page.RenderOrderInfo(); page.ClickPO();
                Require(page.ValidatedSelection == null && Globals.Production_State == e_Production_State.Editing && !page.Validate(), "Failed database validation published save readiness.");
            });
            Case("mes-count-failure-blocks-save", () => {
                var page = Reset(e_Production_State.Editing); Globals.ProductionData.getfromMES.Count = new TResult(false, "synthetic MES down");
                page.RenderOrderInfo(); page.ClickPO(); Require(page.ValidatedSelection == null && !page.Validate(), "MES failure became save-ready.");
            });
            Case("stale-render-cannot-validate-new-selection", () => {
                var page = Reset(e_Production_State.Editing); Globals.ProductionData.getfromMES.OnDetail = () => page.Selection = "PO-NEXT";
                page.RenderOrderInfo(); Require(page.ValidatedSelection != "PO-NEXT" && !page.Validate(), "Stale metadata validated a new selection.");
            });
            Case("render-in-progress-blocks-save", () => {
                var page = Reset(e_Production_State.Editing); page.RenderOrderInfo(); page.RenderBusy = true;
                page.ClickPO(); Require(Globals.Production_State == e_Production_State.Editing, "Concurrent render admitted save.");
                Require(!page.Validate(), "Concurrent render passed validation.");
            });
            foreach (var stage in new[] { "mes", "database", "count" })
            {
                var capturedStage = stage;
                Case("same-po-repeat-render-" + stage + "-failure-invalidates-selection", () => {
                    var page = Reset(e_Production_State.Editing); page.RenderOrderInfo();
                    Require(page.ValidatedSelection == page.Selection, "Healthy render precondition did not validate PO.");
                    if (capturedStage == "mes") Globals.ProductionData.getfromMES.Detail = new TResult(false, "synthetic repeated MES failure");
                    if (capturedStage == "database") Globals.ProductionData.DatabaseReady = false;
                    if (capturedStage == "count") Globals.ProductionData.getfromMES.Count = new TResult(false, "synthetic repeated count failure");
                    page.RenderOrderInfo(); page.ClickPO();
                    Require(page.ValidatedSelection == null && !page.RenderBusy && Globals.Production_State == e_Production_State.Editing && !page.Validate(), "Failed repeated render retained stale save readiness.");
                });
            }
            Case("render-capture-failure-clears-busy-and-validation", () => {
                var page = Reset(e_Production_State.Editing); page.RenderOrderInfo(); page.ThrowNextInvoke = true;
                IOException observed = null;
                try { page.RenderOrderInfo(); } catch (IOException error) { observed = error; }
                Require(observed != null && observed.Message == "synthetic UI capture failure" && !page.RenderBusy && page.ValidatedSelection == null,
                    "UI capture failure stranded render flag or stale validation.");
            });
            foreach (var invalid in new[] { "0", "-1", "invalid" })
            {
                var quantity = invalid;
                Case("invalid-quantity-" + quantity, () => {
                    var page = Reset(e_Production_State.Editing); page.RenderOrderInfo(); page.SetQuantity(quantity);
                    Require(!page.Validate() && Globals.ProductionData.SaveCalls == 0, "Invalid order quantity was accepted.");
                });
            }
            Case("record-read-failure-blocks-po-switch", () => {
                var page = Reset(e_Production_State.Ready); Globals.ProductionData.getDataPO.RecordCount = new TResult(false, "synthetic count unavailable");
                var before = page.Selection; page.ClickPO();
                Require(Globals.Production_State == e_Production_State.Ready && page.Selection == before && Globals.ProductionData.getfromMES.Reloads == 0 && page.POEnabled, "Read failure admitted PO switch or stranded retry UI.");
            });
            int queueIndex = 0;
            foreach (var queue in Globals_Database.Queues)
            {
                var captured = queue; var index = queueIndex++;
                Case("pending-queue-blocks-switch-before-reload-" + index, () => {
                    var page = Reset(e_Production_State.Ready); captured.Enqueue(new object()); var before = page.Selection;
                    page.ClickPO();
                    Require(Globals.Production_State == e_Production_State.Ready && before == page.Selection && Globals.ProductionData.getfromMES.Reloads == 0, "Pending work allowed combo reload/PO switch.");
                });
            }
            Case("pending-camera-blocks-switch", () => {
                var page = Reset(e_Production_State.Ready); Globals.PendingCameraRequests = 1; page.ClickPO();
                Require(Globals.Production_State == e_Production_State.Ready && Globals.ProductionData.getfromMES.Reloads == 0, "Admitted camera work allowed PO switch.");
            });
            Case("refill-failure-never-ready", () => {
                var page = Reset(e_Production_State.Editing); page.RenderOrderInfo(); page.ClickPO();
                Globals.ProductionData.getDataPO.Refill = new TResult(false, "synthetic refill unavailable");
                page.Save(); Require(Globals.Production_State != e_Production_State.Ready && Globals.ProductionData.SaveCalls == 0, "Failed refill persisted a ready PO.");
            });
            Case("save-failure-never-ready", () => {
                var page = Reset(e_Production_State.Editing); page.RenderOrderInfo(); page.ClickPO(); Globals.ProductionData.SaveReady = false;
                page.Save(); Require(Globals.Production_State != e_Production_State.Ready && Globals.ProductionData.SaveCalls == 1, "Failed persistence became Ready.");
            });
        }
        private static void RunStopCases()
        {
            Case("prepare-read-failure-restores-retry", () => {
                var page = Reset(e_Production_State.Ready); Globals.ProductionData.getDataPO.Records = new TResult(false, "synthetic read failure");
                page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Ready && page.RunEnabled && page.POEnabled, "Read failure stranded preparing UI.");
            });
            Case("prepare-exception-restores-retry", () => {
                var page = Reset(e_Production_State.Ready); Globals.ProductionData.getDataPO.ThrowRecords = true;
                page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Ready && page.RunEnabled, "Thrown read failure stranded preparing UI.");
            });
            Case("application-not-ready-restores-retry", () => {
                var page = Reset(e_Production_State.Ready); Globals.APP_Ready = false; page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Ready && page.RunEnabled, "Application readiness failure stranded UI.");
            });
            Case("new-po-run-stop-drain-restart", () => {
                var page = Ready(); page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Pushing_new_PO_to_PLC, "Empty record history did not request new PO start.");
                // Boundary PLC/camera owner hoàn tất khởi động; fixture không giả lập quyết định PLC.
                Globals.Production_State = e_Production_State.Running;
                Globals_Database.Insert_Product_To_Record_Queue.Enqueue(new object()); page.Stop(); page.CheckDrain();
                Require(Globals.Production_State == e_Production_State.Checking_Queue, "Stop returned Ready with persistence pending.");
                Globals_Database.Drain(); page.CheckDrain(); Require(Globals.Production_State == e_Production_State.Ready, "Drained stop did not return Ready.");
                var records = EmptyRecords(); records.Rows.Add(e_Production_Status.Pass.ToString(), 1);
                Globals.ProductionData.getDataPO.Records = new TResult(true, "synthetic persisted camera-sub", 1, records);
                page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Pushing_continue_PO_to_PLC && Globals.ProductionData.counter.passCount == 1, "Persisted record restart did not preserve counter/continue PO decision.");
            });
            Case("pending-camera-prevents-restart", () => {
                var page = Reset(e_Production_State.Ready); Globals.PendingCameraRequests = 1; page.Start(); FakeTask.Drain();
                Require(Globals.Production_State == e_Production_State.Ready && page.RunEnabled, "Pending camera allowed start or stranded retry.");
            });
            Case("date-save-failure-retains-editing", () => {
                var page = Reset(e_Production_State.Editting_ProductionDate); page.DateEditForTest();
                var oldDate = Globals.ProductionData.productionDate; page.SetDate(new DateTime(2026, 11, 29, 9, 0, 0)); Globals.ProductionData.SaveReady = false;
                page.SaveDate(); Require(Globals.Production_State == e_Production_State.Editting_ProductionDate && Globals.ProductionData.productionDate == oldDate && !page.DateReadOnly, "Failed date save left edit mode or changed production metadata.");
            });
            Case("pending-work-blocks-date-edit", () => {
                var page = Reset(e_Production_State.Ready); Globals.PendingCameraRequests = 1; page.StartDateEdit();
                Require(Globals.Production_State == e_Production_State.Ready && page.DateReadOnly, "Pending camera admitted date editing.");
            });
            Case("idle-ready-opens-date-edit", () => {
                var page = Reset(e_Production_State.Ready); page.StartDateEdit();
                Require(Globals.Production_State == e_Production_State.Editting_ProductionDate && !page.DateReadOnly, "Idle PO could not enter date editing.");
            });
            Case("date-save-success-returns-ready", () => {
                var page = Reset(e_Production_State.Editting_ProductionDate); page.DateEditForTest(); page.SetDate(new DateTime(2026, 11, 29, 9, 0, 0));
                page.SaveDate(); Require(Globals.Production_State == e_Production_State.Ready && page.DateReadOnly && Globals.ProductionData.productionDate.StartsWith("2026-11-29 09:00:00", StringComparison.Ordinal), "Successful date save failed to publish persisted date.");
            });
        }
        private static void CloseCases()
        {
            foreach (var state in new[] { e_Production_State.Running, e_Production_State.Saving, e_Production_State.Checking_Queue,
                e_Production_State.Pushing_to_Dic, e_Production_State.Pushing_new_PO_to_PLC, e_Production_State.Pushing_continue_PO_to_PLC,
                e_Production_State.Waiting_Stop, e_Production_State.Check_After_Completed })
            {
                var captured = state;
                Case("close-blocked-" + state, () => {
                    Reset(captured); var main = new FMain(); main.ClickClose();
                    Require(Environment.ExitCalls == 0 && main.CancelCalls == 0 && Globals.Production_State == captured, "Active lifecycle admitted process exit/cancel.");
                });
            }
            int queueIndex = 0;
            foreach (var queue in Globals_Database.Queues)
            {
                var captured = queue; var index = queueIndex++;
                Case("close-blocked-persistence-" + index, () => {
                    Reset(e_Production_State.Ready); captured.Enqueue(new object()); var main = new FMain(); main.ClickClose();
                    Require(Environment.ExitCalls == 0 && main.CancelCalls == 0, "Pending persistence admitted process exit.");
                });
            }
            Case("close-blocked-admitted-camera", () => {
                Reset(e_Production_State.Ready); Globals.PendingCameraRequests = 1; var main = new FMain(); main.ClickClose();
                Require(Environment.ExitCalls == 0 && main.CancelCalls == 0, "Admitted camera request was discarded by process exit.");
            });
            Case("close-idle-freezes-admission-before-exit", () => {
                Reset(e_Production_State.Ready); var main = new FMain(); main.ClickClose();
                Require(Environment.ExitCalls == 1 && Environment.LastExit == 0 && main.CancelCalls == 1 && Globals.Production_State == e_Production_State.NoSelectedPO, "Idle close did not freeze lifecycle before exit.");
                Require(ShutdownEvents.Items.SequenceEqual(new[] { "log.enqueue", "logs.flush", "worker.cancel", "process.exit" }), "Closing log/flush/cancel/exit order changed.");
                Require(LogFlushRegistry.FlushCalls == 1 && LogFlushRegistry.AcceptedLogs == 1 && LogFlushRegistry.FlushedLogs == 1, "Closing log was not included in flush snapshot.");
            });
            Case("close-flush-failure-retains-app-and-retry-succeeds", () => {
                Reset(e_Production_State.Ready); var main = new FMain(); LogFlushRegistry.ThrowOnFlush = true;
                main.ClickClose();
                Require(Environment.ExitCalls == 0 && main.CancelCalls == 0 && Globals.Production_State == e_Production_State.Ready && main.Dialogs == 1,
                    "Flush failure exited/cancelled worker or failed to restore Ready for retry.");
                Require(ShutdownEvents.Items.SequenceEqual(new[] { "log.enqueue", "logs.flush", "close.dialog" }) && LogFlushRegistry.AcceptedLogs == 1 && LogFlushRegistry.FlushedLogs == 0,
                    "Failed flush was acknowledged or shutdown order changed.");
                LogFlushRegistry.ThrowOnFlush = false; main.ClickClose();
                Require(Environment.ExitCalls == 1 && main.CancelCalls == 1 && Globals.Production_State == e_Production_State.NoSelectedPO,
                    "Successful retry could not close application.");
                Require(LogFlushRegistry.FlushCalls == 2 && LogFlushRegistry.AcceptedLogs == 2 && LogFlushRegistry.FlushedLogs == 2,
                    "Retry did not flush both previously accepted and retried closing logs.");
                Require(ShutdownEvents.Items.SequenceEqual(new[] { "log.enqueue", "logs.flush", "close.dialog", "log.enqueue", "logs.flush", "worker.cancel", "process.exit" }),
                    "Successful retry did not flush before cancel and exit.");
            });
            Case("normal-close-seam-prepares-without-process-exit", () => {
                Reset(e_Production_State.Ready); var main = new FMain();
                Require(main.PrepareNormalClose(), "Actual close preparation helper rejected idle normal close.");
                Require(Environment.ExitCalls == 0 && main.CancelCalls == 1 && Globals.Production_State == e_Production_State.NoSelectedPO && LogFlushRegistry.FlushedLogs == 1,
                    "Normal close seam failed to flush/freeze/cancel without forced exit.");
                Require(ShutdownEvents.Items.SequenceEqual(new[] { "log.enqueue", "logs.flush", "worker.cancel" }), "Normal close preparation order changed.");
            });
            Case("normal-close-seam-flush-failure-refuses-close", () => {
                Reset(e_Production_State.Ready); var main = new FMain(); LogFlushRegistry.ThrowOnFlush = true;
                Require(!main.PrepareNormalClose(), "Normal close seam accepted flush failure.");
                Require(Environment.ExitCalls == 0 && main.CancelCalls == 0 && Globals.Production_State == e_Production_State.Ready && main.Dialogs == 1,
                    "Normal close preparation failure changed lifecycle or cancelled worker.");
            });
            Case("normal-close-seam-pending-blocks-before-log-or-flush", () => {
                Reset(e_Production_State.Ready); Globals.PendingCameraRequests = 1; var main = new FMain();
                Require(!main.PrepareNormalClose(), "Normal close seam accepted pending camera.");
                Require(LogFlushRegistry.FlushCalls == 0 && LogFlushRegistry.AcceptedLogs == 0 && main.CancelCalls == 0 && Environment.ExitCalls == 0 && Globals.Production_State == e_Production_State.Ready,
                    "Blocked close logged/flushed/cancelled or changed lifecycle.");
            });
        }
        private static int Main(string[] args)
        {
            if (args.Length != 1) throw new ArgumentException("Pass an external results.json path.");
            SelectionAndSaveCases(); RunStopCases(); CloseCases();
            var result = new { passed = failed == 0, caseCount = results.Count, failedCount = failed, cases = results,
                bounds = "Exact source PO/FMain decisions; fake UI/DAO/scheduler/log-flush-registry/exit. No application constructor, app assembly, production DB, camera, cloud or PLC. Normal-close seam invokes actual preparation helper; no real FormClosing event/constructor executes. Log flush snapshot covers accepted logs only; late producers excluded. Running assignment is an explicit external startup-completion boundary; PLC implementation belongs to camera suite." };
            File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(result));
            Console.WriteLine("Cases=" + results.Count + "; Failed=" + failed);
            return failed == 0 ? 0 : 1;
        }
    }
}
