using MasanUpdater;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace UpdateCoreRegression
{
    internal static class Program
    {
        private static int Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "masan-update-core-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                SemanticVersionChecks();
                SignedManifestAndStaging(root);
                TransactionRollback(root);
                Console.WriteLine("Update core regression passed.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static void SemanticVersionChecks()
        {
            SemanticVersion parsed;
            Assert(SemanticVersion.TryParse("2.0.1", out parsed), "strict version rejected");
            Assert(!SemanticVersion.TryParse(" 2.0.1", out parsed), "leading whitespace accepted");
            Assert(!SemanticVersion.TryParse("2.01.1", out parsed), "leading numeric zero accepted");
            Assert(!SemanticVersion.TryParse("2.0.1-01", out parsed), "prerelease leading zero accepted");
            Assert(!SemanticVersion.TryParse("2.0.1-β", out parsed), "non-ASCII prerelease accepted");
            Assert(SemanticVersion.Parse("2.0.1-100000000000000000000").CompareTo(SemanticVersion.Parse("2.0.1-9")) > 0, "large numeric prerelease compared incorrectly");
        }

        private static void SignedManifestAndStaging(string root)
        {
            string package = Path.Combine(root, "package.zip");
            byte[] content = Encoding.UTF8.GetBytes("new application payload");
            using (var archive = ZipFile.Open(package, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("MASAN-SERIALIZATION.exe", CompressionLevel.NoCompression);
                using (Stream stream = entry.Open()) stream.Write(content, 0, content.Length);
            }

            UpdateManifest manifest = new UpdateManifest
            {
                SchemaVersion = 1,
                ProductId = "MASAN-SERIALIZATION",
                Version = "2.0.1",
                MinLauncherVersion = "1.0.0",
                Channel = "pilot",
                Rid = "win-x64",
                PackageUrl = "https://updates.invalid/2.0.1.zip",
                PackageSize = new FileInfo(package).Length,
                PackageSha256 = FileIntegrity.ComputeSha256(package),
                Files = { new UpdateFile { Path = "MASAN-SERIALIZATION.exe", Size = content.Length, Sha256 = Sha256(content) } }
            };
            using (var rsa = RSA.Create(3072))
            {
                manifest.Signature = Convert.ToBase64String(rsa.SignData(ManifestCanonicalizer.GetBytes(manifest), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
                ManifestValidationResult result = ManifestValidator.Validate(manifest, rsa, new ManifestValidationOptions
                {
                    ExpectedProductId = "MASAN-SERIALIZATION",
                    ExpectedRid = "win-x64",
                    CurrentVersion = "2.0.0",
                    FilePathPolicy = ManifestValidator.DefaultApplicationFilePolicy
                });
                Assert(result.CanonicalPayload == ManifestCanonicalizer.Build(manifest), "canonical payload changed during validation");

                string stage = new UpdateStager().Stage(manifest, package, Path.Combine(root, "staging"));
                string staged = Path.Combine(stage, "MASAN-SERIALIZATION.exe");
                Assert(File.Exists(staged) && File.ReadAllText(staged) == "new application payload", "staged file mismatch");

                manifest.Signature = Convert.ToBase64String(Encoding.UTF8.GetBytes("invalid"));
                Expect<ManifestValidationException>(() => ManifestValidator.Validate(manifest, rsa, new ManifestValidationOptions { ExpectedProductId = "MASAN-SERIALIZATION", ExpectedRid = "win-x64", AllowDowngrade = true, FilePathPolicy = ManifestValidator.DefaultApplicationFilePolicy }), "invalid signature accepted");
            }
        }

        private static void TransactionRollback(string root)
        {
            string install = Path.Combine(root, "install");
            string stage = Path.Combine(root, "transaction-stage");
            string backup = Path.Combine(root, "backup");
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(stage);
            string target = Path.Combine(install, "MASAN-SERIALIZATION.exe");
            string staged = Path.Combine(stage, "MASAN-SERIALIZATION.exe");
            File.WriteAllText(target, "old application");
            File.WriteAllText(staged, "new application");
            var file = new UpdateFile { Path = "MASAN-SERIALIZATION.exe", Size = new FileInfo(staged).Length, Sha256 = FileIntegrity.ComputeSha256(staged) };
            var transaction = new UpdateTransaction(Path.Combine(root, "journal", "update.json"));
            UpdateTransactionRecord record = transaction.Prepare(install, stage, backup, new[] { file });
            transaction.Backup(record);
            transaction.Apply(record);
            Assert(File.ReadAllText(target) == "new application", "transaction did not apply staged file");
            transaction.MarkTrial(record);
            transaction.Rollback(record);
            Assert(File.ReadAllText(target) == "old application", "rollback did not restore original file");
            Assert(transaction.Load().State == TransactionState.RolledBack, "rollback state was not journaled");
            transaction.Rollback(record);
            Assert(File.ReadAllText(target) == "old application", "rollback was not idempotent");
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return String.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
        }

        private static void Expect<T>(Action action, string message) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new InvalidOperationException(message);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
