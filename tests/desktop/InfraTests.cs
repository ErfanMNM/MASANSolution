using System;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using InfraFixtures;

internal static class InfraTests
{
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    internal static void Run(string root, Action<string, Action> run)
    {
        run("NT config permissions and active-work rejection", Settings);
        run("NT config mutation excludes concurrent PO transition", SettingsTransition);
        run("NT config rollback after Save setter and reset failures", SettingsRollback);
        run("NT checked config temp-file publication and failures", () => SettingsAtomicFile(root));
        run("NT MASAN rear recipe history and Duo reload", () => Recipes(root));
    }

    private static void Settings()
    {
        var page = new SettingsFixture();
        AppConfigs.Current = new AppConfigs();
        Globals_Database.HasPendingWork = false;
        Globals.Production_State = e_Production_State.Ready;
        foreach (var user in new User[] { null, new User { Username = "operator" }, new User { Username = "SA" } })
        {
            Globals.CurrentUser = user;
            page.Permissions();
            Check(!page.btnSave.Enabled && !page.btnReset.Enabled, "non-sa settings buttons remain enabled");
            page.SetPack(99); page.Save(); page.Reset();
            Check(AppConfigs.Current.Saves == 0 && AppConfigs.Current.Resets == 0 && AppConfigs.Current.cartonPack == 24 && page.Asks == 0,
                "unauthorized handler changed configuration or requested confirmation");
        }
        Globals.CurrentUser = new User { Username = "sa" }; page.Permissions();
        Check(page.btnSave.Enabled && page.btnReset.Enabled, "sa settings buttons not enabled");
        var allowed = new[] { e_Production_State.NoSelectedPO, e_Production_State.Completed };
        foreach (e_Production_State state in Enum.GetValues(typeof(e_Production_State)))
        {
            if (allowed.Contains(state)) continue;
            Globals.Production_State = state; page.Save(); page.Reset();
            Check(AppConfigs.Current.Saves == 0 && AppConfigs.Current.Resets == 0 && AppConfigs.Current.cartonPack == 24,
                "active state changed configuration: " + state);
        }
        Globals.Production_State = e_Production_State.Ready;
        Globals.ProductionData.totalCount = 20; Globals.ProductionData.carton_Packing_Count = 20;
        foreach (int pack in new[] { 12, 48 })
        {
            page.SetPack(pack); page.SetDuo(true); page.Save(); page.Reset();
            Check(AppConfigs.Current.Saves == 0 && AppConfigs.Current.Resets == 0 && AppConfigs.Current.cartonPack == 24 && !AppConfigs.Current.PLC_Duo_Mode,
                "Ready PO with partial carton changed pack or PLC route");
        }
        Globals.Production_State = e_Production_State.Editting_ProductionDate; page.Save(); page.Reset();
        Check(AppConfigs.Current.Saves == 0 && AppConfigs.Current.Resets == 0, "date edit of partial PO changed config");
        Globals.Production_State = e_Production_State.NoSelectedPO;
        Globals_Database.HasPendingWork = true; page.Save(); page.Reset();
        Check(AppConfigs.Current.Saves == 0 && AppConfigs.Current.Resets == 0, "pending persistence changed configuration");
        Globals_Database.HasPendingWork = false; page.SetPack(48); page.Save();
        Check(AppConfigs.Current.Saves == 1 && AppConfigs.Current.cartonPack == 48, "safe save failed");
        page.Reset(); Check(AppConfigs.Current.Resets == 1 && AppConfigs.Current.cartonPack == 24, "safe reset failed");
        Globals.CurrentUser = new User { Username = "operator" }; page.Permissions();
        Check(!page.btnSave.Enabled && !page.btnReset.Enabled, "permissions from prior sa session retained");
    }

    private static void SettingsTransition()
    {
        var page = new SettingsFixture(); page.SetPack(36);
        Globals.CurrentUser = new User(); Globals.Production_State = e_Production_State.NoSelectedPO;
        Globals_Database.HasPendingWork = false; AppConfigs.Current = new AppConfigs();
        using (var entered = new ManualResetEventSlim())
        using (var release = new ManualResetEventSlim())
        using (var attempted = new ManualResetEventSlim())
        {
            AppConfigs.Current.BeforeSave = () => { entered.Set(); Check(release.Wait(3000), "save release timeout"); };
            var save = Task.Run(() => page.Save());
            Check(entered.Wait(3000), "save did not reach persistence");
            var transition = Task.Run(() =>
            {
                attempted.Set();
                lock (Globals.PoTransitionLock) { Globals.Production_State = e_Production_State.Running; }
            });
            try { Check(attempted.Wait(3000) && !transition.Wait(100), "PO transition interleaved with config save"); }
            finally { release.Set(); }
            Check(Task.WaitAll(new[] { save, transition }, 3000), "config/transition tasks did not finish");
            Check(AppConfigs.Current.cartonPack == 36 && AppConfigs.Current.Saves == 1, "serialized config save lost");
            page.Reset(); Check(AppConfigs.Current.Resets == 0, "reset ignored newly running PO");
        }
    }

    private static void SettingsRollback()
    {
        Globals.CurrentUser = new User(); Globals.Production_State = e_Production_State.NoSelectedPO;
        Globals_Database.HasPendingWork = false;
        var config = new AppConfigs { cartonPack = 24, PLC_Duo_Mode = false };
        AppConfigs.Current = config;
        var page = new SettingsFixture(); page.SetPack(48); page.SetDuo(true);
        bool sawCandidate = false;
        config.BeforeSave = () =>
        {
            sawCandidate = config.cartonPack == 48 && config.PLC_Duo_Mode;
            throw new IOException("fixture Save failure after reading new values");
        };
        page.Save();
        Check(sawCandidate && ReferenceEquals(config, AppConfigs.Current) && config.cartonPack == 24 && !config.PLC_Duo_Mode
            && config.Saves == 0 && page.Errors == 1 && page.Successes == 0, "Save failure left candidate configuration active");

        config.BeforeSave = null;
        config.RejectGuarded = 9;
        bool sawPartialMutation = false;
        config.BeforeSetterError = () => { sawPartialMutation = config.cartonPack == 48 && config.PLC_Duo_Mode; };
        page.SetGuarded(9); page.Save();
        Check(sawPartialMutation && config.cartonPack == 24 && !config.PLC_Duo_Mode && config.Guarded == 0
            && config.Saves == 0 && page.Errors == 2 && page.Successes == 0, "setter failure left earlier properties changed");

        config.cartonPack = 36; config.PLC_Duo_Mode = true;
        config.BeforeReset = () =>
        {
            config.cartonPack = 12; config.PLC_Duo_Mode = false;
            throw new IOException("fixture reset failure after partial default mutation");
        };
        page.Reset();
        Check(config.cartonPack == 36 && config.PLC_Duo_Mode && config.Resets == 0 && page.Errors == 3 && page.Successes == 0,
            "reset failure left partial defaults active");

        config.BeforeReset = null; config.RejectGuarded = int.MinValue;
        page.SetGuarded(5); page.Save();
        Check(config.cartonPack == 48 && config.PLC_Duo_Mode && config.Guarded == 5 && config.Saves == 1 && page.Successes == 1,
            "configuration could not be saved after rollback");
    }

    private static void SettingsAtomicFile(string root)
    {
        string folder = Path.Combine(root, "config-publication"); Directory.CreateDirectory(folder);
        string destination = Path.Combine(folder, "MSC.ini"); File.WriteAllText(destination, "original-config");
        foreach (Action<string> serializer in new Action<string>[]
        {
            path => { },
            path => { File.WriteAllText(path, "partial-config"); throw new IOException("fixture partial serialization failure"); }
        })
        {
            bool failed = false;
            try { AppConfigs.SaveCheckedToFile(destination, serializer); }
            catch (IOException) { failed = true; }
            Check(failed && File.ReadAllText(destination) == "original-config", "serializer failure changed the primary config");
            Check(Directory.GetFiles(folder).Length == 1, "failed serialization retained a temporary config");
        }
        using (var locked = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bool failed = false;
            try { AppConfigs.SaveCheckedToFile(destination, path => File.WriteAllText(path, "blocked-candidate")); }
            catch (IOException) { failed = true; }
            Check(failed, "locked primary config was replaced");
        }
        Check(File.ReadAllText(destination) == "original-config" && Directory.GetFiles(folder).Length == 1, "failed publication changed primary config or leaked temp file");
        AppConfigs.SaveCheckedToFile(destination, path => File.WriteAllText(path, "accepted-config"));
        Check(File.ReadAllText(destination) == "accepted-config" && Directory.GetFiles(folder).Length == 1, "checked replacement did not publish exactly one primary config");
        string first = Path.Combine(folder, "first.ini");
        AppConfigs.SaveCheckedToFile(first, path => File.WriteAllText(path, JsonConvert.SerializeObject(new { cartonPack = 36, PLC_Duo_Mode = true })));
        var firstReadback = JsonConvert.DeserializeObject<AppConfigs>(File.ReadAllText(first));
        Check(firstReadback.cartonPack == 36 && firstReadback.PLC_Duo_Mode && Directory.GetFiles(folder).Length == 2, "first checked config publication failed");
        Globals.CurrentUser = new User(); Globals.Production_State = e_Production_State.NoSelectedPO; Globals_Database.HasPendingWork = false;
        var config = new AppConfigs { cartonPack = 24, PLC_Duo_Mode = false, DestinationPath = destination, Serialize = path => { } };
        AppConfigs.Current = config;
        var page = new SettingsFixture(); page.SetPack(48); page.SetDuo(true); page.Save();
        Check(page.Errors == 1 && page.Successes == 0 && config.cartonPack == 24 && !config.PLC_Duo_Mode && File.ReadAllText(destination) == "accepted-config",
            "silently failed serializer left runtime or primary config changed");
        config.Serialize = path => File.WriteAllText(path, JsonConvert.SerializeObject(new { config.cartonPack, config.PLC_Duo_Mode }));
        byte[] originalBytes = File.ReadAllBytes(destination);
        using (var locked = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            page.Save();
            Check(page.Errors == 2 && page.Successes == 0 && config.cartonPack == 24 && !config.PLC_Duo_Mode,
                "locked config failure did not roll back RAM or reported success");
        }
        Check(File.ReadAllBytes(destination).SequenceEqual(originalBytes) && Directory.GetFiles(folder).Length == 2,
            "locked handler save changed primary bytes or leaked temporary files");
        page.Save();
        var acceptedReadback = JsonConvert.DeserializeObject<AppConfigs>(File.ReadAllText(destination));
        Check(page.Successes == 1 && acceptedReadback.cartonPack == 48 && acceptedReadback.PLC_Duo_Mode && Directory.GetFiles(folder).Length == 2,
            "valid handler save did not publish matching properties or leaked temporary files");
    }

    private static int LogCount(string file)
    {
        using (var connection = new SQLiteConnection(new SQLiteConnectionStringBuilder { DataSource = file }.ConnectionString))
        {
            connection.Open();
            using (var command = new SQLiteCommand("SELECT COUNT(*) FROM Log", connection)) return Convert.ToInt32(command.ExecuteScalar());
        }
    }

    private static void Recipes(string root)
    {
        string original = Directory.GetCurrentDirectory();
        string folder = Path.Combine(root, "masan-rear-recipes"); Directory.CreateDirectory(folder);
        try
        {
            Directory.SetCurrentDirectory(folder); Directory.CreateDirectory("PLC_RECIPEs"); Directory.CreateDirectory("PLC_RECIPEs_CS");
            Globals.CurrentUser = new User();
            var page = new RecipeFixture(); page.CreateLogTable(page.log_FilePath); page.CreateLogTable(page.log_FilePath_CS);
            page.CreateDefaultRecipeTable_CS();
            Check(LogCount(page.log_FilePath) == 0 && LogCount(page.log_FilePath_CS) == 2, "rear default polluted front recipe history");
            page.PLC_Parameter_On_PC_CS = new RecipeFixture.PLC_Parameter { DelayCamera = "123", DelayReject = "456", RejectStreng = "7" };
            page.NewRecipe();
            Check(LogCount(page.log_FilePath) == 0 && LogCount(page.log_FilePath_CS) == 4, "rear creation polluted front recipe history");
            Check(page.SelectRecipeName_CS == "RearRecipe" && Convert.ToString(page.ipRecipe_CS.SelectedItem) == "RearRecipe", "rear selection used front recipe");
            var single = JsonConvert.DeserializeObject<RecipeFixture.PLC_Parameter>(File.ReadAllText("PLC_RECIPEs_CS/RearRecipe.rplc"));
            Check(single.DelayCamera == "123" && single.DelayReject == "456" && single.RejectStreng == "7", "rear creation lost settings");
            string duo = JsonConvert.SerializeObject(new { Lane1 = new { DelayCamera = "111", DelayReject = "222" }, Lane2 = new { DelayCamera = "333", DelayReject = "444" } });
            File.WriteAllText("PLC_RECIPEs_CS/DuoRecipe.rplc", duo); page.SelectRecipeName_CS = "DuoRecipe";
            page.Check_Recipe_CS("DuoRecipe", page.defaultConfig_CS);
            Check(page.PLC2_Parameter_On_PC_Lane1.DelayCamera == "111" && page.PLC2_Parameter_On_PC_Lane2.DelayReject == "444"
                && page.ipDelayTriger_CS.Text == "111" && page.ipDelayReject_CS.Text == "222", "Duo reload replaced saved delays with defaults");
            page.SelectRecipe("RearRecipe"); Check(page.ipDelayTriger_CS.Text == "123" && page.ipRejectStreng_CS.Text == "7", "legacy single recipe no longer loads");
            page.SelectRecipe("DuoRecipe"); Check(page.ipDelayTriger_CS.Text == "111" && page.ipDelayReject_CS.Text == "222", "Duo selection replaced saved delays with defaults");
            File.WriteAllText("PLC_RECIPEs/FrontRecipe.rplc", "{}"); page.DeleteFront();
            Check(page.PLC_Parameter_On_PC.RejectStreng == "20", "deleting front recipe copied delay into reject strength");
        }
        finally { Directory.SetCurrentDirectory(original); }
    }
}
