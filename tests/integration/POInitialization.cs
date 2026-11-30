using MASAN_SERIALIZATION.Configs;
using MASAN_SERIALIZATION.Production;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using System.Text;

namespace StorageIntegration
{
    internal static partial class Program
    {
        private static void POInitializationRegressions(string sandbox)
        {
            var previousDirectory = Environment.CurrentDirectory;
            var runtimeDirectory = Path.Combine(sandbox, "isolated-runtime");
            Directory.CreateDirectory(runtimeDirectory);
            Environment.CurrentDirectory = runtimeDirectory;
            try
            {
                ConfigureSyntheticAppConfig();
                var productionOrder = UninitializedProductionOrder();

                var missing = CreateInitializationFixture(sandbox, "missing-mes", "8930000000101");
                var first = productionOrder.Check_Database_File(missing.Order, "2");
                Assert("po-init.missing-mes.first-not-ready", !first.issucess, first.message);
                WriteMesCodes(missing, 3);
                var retried = productionOrder.Check_Database_File(missing.Order, "2");
                var retryCount = RowCount(missing.Database);
                RecordKnownBaselineInvariant("po-init.missing-mes.retry-populates", retried.issucess && retryCount >= 2,
                    retried.message + "; UniqueCodes count=" + retryCount);

                var corrupt = CreateInitializationFixture(sandbox, "corrupt-old", "8930000000102");
                WriteMesCodes(corrupt, 3);
                var badSibling = Path.Combine(corrupt.BasePath, "OLD_BROKEN.db");
                File.WriteAllText(badSibling, "SYNTHETIC CORRUPT OLD DATABASE", Encoding.ASCII);
                var blocked = productionOrder.Check_Database_File(corrupt.Order, "2");
                RecordKnownBaselineInvariant("po-init.corrupt-old.first-not-ready", !blocked.issucess, blocked.message);
                File.Delete(badSibling);
                var repaired = productionOrder.Check_Database_File(corrupt.Order, "2");
                var repairedCount = RowCount(corrupt.Database);
                RecordKnownBaselineInvariant("po-init.corrupt-old.repaired-retry-populates", repaired.issucess && repairedCount >= 2,
                    repaired.message + "; UniqueCodes count=" + repairedCount);

                var existing = CreateInitializationFixture(sandbox, "existing-valid", "8930000000103");
                WriteMesCodes(existing, 3);
                var initial = productionOrder.Check_Database_File(existing.Order, "2");
                Assert("po-init.existing-valid.bootstrap", initial.issucess && RowCount(existing.Database) == 3, initial.message);
                using (var connection = Open(existing.Database))
                    Execute(connection, "UPDATE UniqueCodes SET Status=1,cartonCode='SYNTHETIC_PRESERVED_CARTON',SubCamera_ActivateDate='2026-11-01T02:03:04Z' WHERE ID=1;");
                var before = InitializationRows(existing.Database);
                File.Delete(existing.MesJson);
                var repeated = productionOrder.Check_Database_File(existing.Order, "2");
                var after = InitializationRows(existing.Database);
                Assert("po-init.existing-valid.rows-preserved", repeated.issucess && before.SequenceEqual(after),
                    repeated.message + "; row count=" + after.Length + "; existing activation/carton/subtime must remain unchanged.");

                var insufficient = CreateInitializationFixture(sandbox, "insufficient-pool", "8930000000104");
                WriteMesCodes(insufficient, 1);
                var insufficientFirst = productionOrder.Check_Database_File(insufficient.Order, "2");
                Assert("po-init.insufficient-pool.first-not-ready", !insufficientFirst.issucess, insufficientFirst.message);
                var insufficientRetry = productionOrder.Check_Database_File(insufficient.Order, "2");
                RecordKnownBaselineInvariant("po-init.insufficient-pool.retry-not-ready", !insufficientRetry.issucess,
                    insufficientRetry.message + "; UniqueCodes count=" + RowCount(insufficient.Database));

                if (!expectBaseline)
                {
                var interrupted = CreateInitializationFixture(sandbox, "interrupted-aux", "8930000000105");
                WriteMesCodes(interrupted, 3);
                var auxiliaries = new Dictionary<string, string>
                {
                    { "Record_", "Records" }, { "Record_CameraSub_", "Records_CameraSub" },
                    { "Send_AWS_Record_", "Records" }, { "Recive_AWS_Record_", "Records" }
                };
                foreach (var pair in auxiliaries)
                    using (var connection = Open(Path.Combine(interrupted.BasePath, pair.Key + interrupted.Order + ".db")))
                        Execute(connection, "CREATE TABLE InterruptedMarker (Value TEXT);");
                var recovered = productionOrder.Check_Database_File(interrupted.Order, "2");
                Assert("po-init.interrupted-aux.ready", recovered.issucess, recovered.message);
                foreach (var pair in auxiliaries)
                {
                    using (var connection = Open(Path.Combine(interrupted.BasePath, pair.Key + interrupted.Order + ".db")))
                    using (var query = new SQLiteCommand("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name;", connection))
                    {
                        query.Parameters.AddWithValue("@name", pair.Value);
                        RecordKnownBaselineInvariant("po-init.interrupted-aux." + pair.Key + ".schema-recovered",
                            Convert.ToInt32(query.ExecuteScalar()) == 1, "File tồn tại trước khởi tạo phải được tạo bù schema.");
                    }
                }
                var recordPath = Path.Combine(interrupted.BasePath, "Record_" + interrupted.Order + ".db");
                using (var connection = Open(recordPath))
                    Execute(connection, "INSERT INTO Records (Code) VALUES ('SYNTHETIC_PRESERVED_RECORD');");
                var retry = productionOrder.Check_Database_File(interrupted.Order, "2");
                using (var connection = Open(recordPath))
                using (var count = new SQLiteCommand("SELECT COUNT(*) FROM Records WHERE Code='SYNTHETIC_PRESERVED_RECORD';", connection))
                    Assert("po-init.interrupted-aux.retry-preserves-record", retry.issucess && Convert.ToInt32(count.ExecuteScalar()) == 1,
                        "Khởi tạo lại phải giữ nguyên bản ghi sản xuất đã có.");

                var logPath = Path.Combine(sandbox, "po-log-recovery", "nested", "POLog.db");
                typeof(ProductionOrder).GetField("POLog_dbPath", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, logPath);
                var createLog = typeof(ProductionOrder).GetMethod("Create_POLogDatabases", BindingFlags.NonPublic | BindingFlags.Static);
                // Không gọi bản binary cũ có literal đường dẫn ngoài sandbox.
                Assert("po-init.literal-guard.sql-is-not-path", !IsRootedPathLiteral("\r\nCREATE TABLE \"PO\" (ID INTEGER);"),
                    "SQL có quote/newline không được truyền vào Path.IsPathRooted.");
                Assert("po-init.literal-guard.rejects-roots",
                    new[] { @"C:\SYNTHETIC\POLog.db", @"\\SYNTHETIC\share", "/SYNTHETIC/POLog.db", "C:relative" }.All(IsRootedPathLiteral),
                    "Guard vẫn từ chối drive, UNC, rooted slash và drive-relative trước khi gọi initializer.");
                foreach (string literal in ReadMethodStringLiterals(createLog))
                {
                    if (IsRootedPathLiteral(literal))
                        throw new InvalidOperationException("POLog initializer còn literal đường dẫn tuyệt đối; từ chối gọi trước mọi filesystem mutation.");
                }
                createLog.Invoke(null, null);
                Assert("po-init.po-log.correct-parent", File.Exists(logPath), "Chỉ khởi tạo POLog ở đường dẫn sandbox đã redirect; không gọi constructor.");
                using (var connection = Open(logPath)) Execute(connection, "DROP TABLE PO;");
                createLog.Invoke(null, null);
                using (var connection = Open(logPath))
                using (var count = new SQLiteCommand("SELECT COUNT(*) FROM PO;", connection))
                    Assert("po-init.po-log.retry-schema", Convert.ToInt32(count.ExecuteScalar()) == 0, "POLog có file nhưng thiếu schema phải phục hồi được.");
                }
            }
            finally { Environment.CurrentDirectory = previousDirectory; }
        }

        private static bool IsRootedPathLiteral(string literal)
        {
            // Không đưa literal SQL bất kỳ qua API kiểm tra ký tự đường dẫn của .NET Framework.
            return !string.IsNullOrEmpty(literal) && (literal[0] == '\\' || literal[0] == '/' ||
                (literal.Length >= 2 && char.IsLetter(literal[0]) && literal[1] == ':'));
        }

        private static IEnumerable<string> ReadMethodStringLiterals(MethodInfo method)
        {
            if (method == null || method.GetMethodBody() == null)
                throw new InvalidOperationException("POLog initializer thiếu method body; từ chối gọi.");
            var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.FieldType == typeof(OpCode)).Select(field => (OpCode)field.GetValue(null))
                .GroupBy(opcode => opcode.Value).ToDictionary(group => group.Key, group => group.First());
            var il = method.GetMethodBody().GetILAsByteArray();
            for (int offset = 0; offset < il.Length;)
            {
                short value = il[offset++];
                if (value == 0xfe)
                {
                    if (offset >= il.Length) throw new InvalidOperationException("IL prefix bị cắt; từ chối gọi initializer.");
                    value = unchecked((short)(0xfe00 | il[offset++]));
                }
                OpCode opcode;
                if (!opcodes.TryGetValue(value, out opcode)) throw new InvalidOperationException("IL opcode không hợp lệ; từ chối gọi initializer.");
                int size;
                switch (opcode.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget:
                    case OperandType.ShortInlineI:
                    case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineI8:
                    case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineBrTarget:
                    case OperandType.InlineField:
                    case OperandType.InlineI:
                    case OperandType.InlineMethod:
                    case OperandType.InlineSig:
                    case OperandType.InlineString:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                    case OperandType.ShortInlineR: size = 4; break;
                    case OperandType.InlineSwitch:
                        if (offset + 4 > il.Length) throw new InvalidOperationException("IL switch bị cắt.");
                        int count = BitConverter.ToInt32(il, offset);
                        if (count < 0) throw new InvalidOperationException("IL switch count không hợp lệ.");
                        size = checked(4 + 4 * count); break;
                    default: throw new InvalidOperationException("IL operand chưa được hỗ trợ; từ chối gọi initializer.");
                }
                if (size > il.Length - offset) throw new InvalidOperationException("IL operand bị cắt; từ chối gọi initializer.");
                if (opcode.OperandType == OperandType.InlineString)
                    yield return method.Module.ResolveString(BitConverter.ToInt32(il, offset));
                offset += size;
            }
        }

        private static void ConfigureSyntheticAppConfig()
        {
            // Inspect metadata only before setting the cache. Never invoke the configuration loader/default writer.
            var type = typeof(AppConfigs);
            FieldInfo cache = null;
            for (var ancestor = type; ancestor != null; ancestor = ancestor.BaseType)
            {
                if (ancestor.TypeInitializer != null) throw new InvalidOperationException("Config static initializer changed; refusing to initialize external configuration.");
                var candidate = ancestor.GetField("current", BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly);
                if (candidate != null && candidate.FieldType == type) { cache = candidate; break; }
            }
            if (cache == null || cache.IsInitOnly || cache.IsLiteral) throw new MissingFieldException("Writable AppConfigs cache was not found.");
            var getter = cache.DeclaringType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).GetGetMethod();
            var il = getter.GetMethodBody().GetILAsByteArray();
            // SunnyUI3.8.6 non-null cache fast path: ldsfld; box; brfalse.s(+6); ldsfld; ret.
            if (il.Length < 18 || il[0] != 0x7e || il[5] != 0x8c || il[10] != 0x2c || il[11] != 6 || il[12] != 0x7e || il[17] != 0x2a ||
                !il.Skip(1).Take(4).SequenceEqual(il.Skip(13).Take(4)))
                throw new InvalidOperationException("Config Current getter changed; refusing to run its loader.");
            var config = (AppConfigs)FormatterServices.GetUninitializedObject(type);
            config.cartonPack = 24;
            cache.SetValue(null, config);
            if (!ReferenceEquals(cache.GetValue(null), config)) throw new InvalidOperationException("Synthetic config cache was not installed.");
            Assert("po-init.config-isolated", config.cartonPack == 24, "Synthetic uninitialized AppConfigs cache installed; configuration loader/default writer bypassed.");
        }

        private static ProductionOrder UninitializedProductionOrder()
        {
            var instance = (ProductionOrder)FormatterServices.GetUninitializedObject(typeof(ProductionOrder));
            var daos = new Dictionary<string, object>
            {
                { "<getDataPO>k__BackingField", new ProductionOrder.GetDataPO() },
                { "<getfromMES>k__BackingField", new ProductionOrder.GetfromMES() }
            };
            foreach (var pair in daos)
            {
                var field = typeof(ProductionOrder).GetField(pair.Key, BindingFlags.NonPublic | BindingFlags.Instance);
                if (field == null || !field.FieldType.IsInstanceOfType(pair.Value)) throw new MissingFieldException("DAO backing field changed: " + pair.Key);
                field.SetValue(instance, pair.Value);
            }
            return instance;
        }

        private static InitializationFixture CreateInitializationFixture(string sandbox, string name, string gtin)
        {
            var root = Path.Combine(sandbox, "po-init-" + name);
            var metadata = Path.Combine(root, "metadata");
            var data = Path.Combine(root, "po-data");
            var codes = Path.Combine(root, "unused-codes");
            Directory.CreateDirectory(metadata);
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(codes);
            SetSandboxPaths(root, metadata, data);
            var order = "INIT_" + name.Replace('-', '_').ToUpperInvariant();
            File.WriteAllText(Path.Combine(metadata, order + ".json"), JsonConvert.SerializeObject(new Dictionary<string, string>
            { { "orderNo", order }, { "productionDate", ProductionDate }, { "GTIN", gtin }, { "orderQty", "2" } }), new UTF8Encoding(false));
            var basePath = ProductionOrder.GetOrderBasePath(order);
            var expected = Path.Combine(data, "2026-11", gtin);
            if (!string.Equals(Path.GetFullPath(basePath), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Initialization fixture escaped its sandbox.");
            return new InitializationFixture { Name = name, Order = order, BasePath = basePath, Database = Path.Combine(basePath, order + ".db"), MesJson = Path.Combine(codes, "GTIN_" + gtin + ".json") };
        }

        private static void WriteMesCodes(InitializationFixture fixture, int count)
        {
            var codes = new JArray(Enumerable.Range(1, count).Select(index => new JObject
            { ["code"] = fixture.Order + "_" + index.ToString("D4"), ["createdAt"] = "2026-11-01T00:00:00Z", ["blockNo"] = 0 }));
            var json = new JObject { ["blocks"] = new JObject { ["0"] = new JObject { ["codes"] = codes } } };
            File.WriteAllText(fixture.MesJson, json.ToString(Formatting.None), new UTF8Encoding(false));
        }

        private static long RowCount(string path)
        {
            if (!File.Exists(path)) return 0;
            using (var connection = Open(path))
            using (var command = new SQLiteCommand("SELECT COUNT(*) FROM UniqueCodes;", connection)) return Convert.ToInt64(command.ExecuteScalar());
        }

        private static string[] InitializationRows(string path)
        {
            var rows = new List<string>();
            using (var connection = Open(path))
            using (var command = new SQLiteCommand("SELECT ID,Code,Status,cartonCode,SubCamera_ActivateDate FROM UniqueCodes ORDER BY ID;", connection))
            using (var reader = command.ExecuteReader())
                while (reader.Read()) rows.Add(string.Join("|", Enumerable.Range(0, 5).Select(index => reader.GetValue(index).ToString())));
            return rows.ToArray();
        }

        private sealed class InitializationFixture { public string Name, Order, BasePath, Database, MesJson; }
    }
}
