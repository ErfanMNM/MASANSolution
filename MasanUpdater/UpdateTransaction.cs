using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace MasanUpdater
{
    public enum TransactionState { Prepared, BackedUp, Applied, Trial, Committed, RolledBack }

    public sealed class TransactionFile
    {
        public string RelativePath { get; set; }
        public string TargetPath { get; set; }
        public string BackupPath { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
        public bool Existed { get; set; }
        public long OriginalSize { get; set; }
        public string OriginalSha256 { get; set; }
    }

    public sealed class UpdateTransactionRecord
    {
        public string Id { get; set; }
        public string InstallRoot { get; set; }
        public string BackupRoot { get; set; }
        public string StageRoot { get; set; }
        public TransactionState State { get; set; }
        public List<TransactionFile> Files { get; set; } = new List<TransactionFile>();
    }

    /// <summary>Journal JSON và thao tác replace/rollback idempotent cho launcher.</summary>
    public sealed class UpdateTransaction
    {
        private readonly string _journalPath;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
        public UpdateTransaction(string journalPath)
        {
            if (String.IsNullOrWhiteSpace(journalPath)) throw new ArgumentException("Thiếu journalPath.");
            _journalPath = Path.GetFullPath(journalPath);
        }

        public UpdateTransactionRecord Prepare(string installRoot, string stageRoot, string backupRoot, IList<UpdateFile> files)
        {
            if (files == null || files.Count == 0) throw new ArgumentException("Transaction phải có file.");
            ManifestValidator.ValidateFiles(files, ManifestValidator.DefaultApplicationFilePolicy);
            installRoot = NormalizeRoot(installRoot, "installRoot"); stageRoot = NormalizeRoot(stageRoot, "stageRoot"); backupRoot = NormalizeRoot(backupRoot, "backupRoot");
            if (!Directory.Exists(stageRoot)) throw new DirectoryNotFoundException(stageRoot);
            var record = new UpdateTransactionRecord { Id = Guid.NewGuid().ToString("N"), InstallRoot = installRoot, StageRoot = stageRoot, BackupRoot = backupRoot, State = TransactionState.Prepared };
            foreach (UpdateFile file in files)
            {
                string rel = ManifestValidator.NormalizeRelativePath(file.Path);
                string target = SafeCombine(installRoot, rel);
                record.Files.Add(new TransactionFile { RelativePath = rel, TargetPath = target, BackupPath = SafeCombine(backupRoot, rel), Size = file.Size, Sha256 = file.Sha256, Existed = File.Exists(target) });
            }
            ValidateRecord(record);
            Save(record);
            return record;
        }

        public void Backup(UpdateTransactionRecord record)
        {
            RequireState(record, TransactionState.Prepared);
            ValidateRecord(record);
            EnsureRootDirectory(record.InstallRoot, false);
            EnsureNoReparseInExistingAncestors(record.BackupRoot);
            Directory.CreateDirectory(record.BackupRoot);
            EnsureRootDirectory(record.BackupRoot, false);
            foreach (TransactionFile file in record.Files)
            {
                if (!file.Existed) continue;
                EnsureNoReparsePath(record.InstallRoot, file.TargetPath, false);
                string originalSha = FileIntegrity.ComputeSha256(file.TargetPath);
                long originalSize = new FileInfo(file.TargetPath).Length;
                file.OriginalSize = originalSize;
                file.OriginalSha256 = originalSha;
                Directory.CreateDirectory(Path.GetDirectoryName(file.BackupPath));
                EnsureNoReparsePath(record.BackupRoot, file.BackupPath, true);
                File.Copy(file.TargetPath, file.BackupPath, true);
                FileIntegrity.Verify(file.BackupPath, originalSize, originalSha);
            }
            record.State = TransactionState.BackedUp; Save(record);
        }

        public void Apply(UpdateTransactionRecord record)
        {
            RequireState(record, TransactionState.BackedUp);
            ValidateRecord(record);
            EnsureRootDirectory(record.InstallRoot, false);
            EnsureRootDirectory(record.StageRoot, false);
            EnsureRootDirectory(record.BackupRoot, false);
            foreach (TransactionFile file in record.Files)
            {
                string staged = SafeCombine(record.StageRoot, file.RelativePath);
                EnsureNoReparsePath(record.StageRoot, staged, false);
                FileIntegrity.Verify(staged, file.Size, file.Sha256);
                EnsureNoReparseInExistingAncestors(file.TargetPath);
                EnsureNoReparsePath(record.InstallRoot, file.TargetPath, true);
            }
            foreach (TransactionFile file in record.Files)
            {
                string staged = SafeCombine(record.StageRoot, file.RelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath));
                string temp = file.TargetPath + ".update-" + record.Id;
                EnsureNoReparsePath(record.InstallRoot, temp, true);
                File.Copy(staged, temp, true);
                if (File.Exists(file.TargetPath)) File.Replace(temp, file.TargetPath, null, true);
                else File.Move(temp, file.TargetPath);
            }
            record.State = TransactionState.Applied; Save(record);
        }

        public void MarkTrial(UpdateTransactionRecord record) { RequireState(record, TransactionState.Applied); ValidateRecord(record); record.State = TransactionState.Trial; Save(record); }
        public void Commit(UpdateTransactionRecord record) { if (record == null || (record.State != TransactionState.Trial && record.State != TransactionState.Applied)) throw new InvalidOperationException("Transaction chưa ở Trial/Applied."); ValidateRecord(record); record.State = TransactionState.Committed; Save(record); }

        public void Rollback(UpdateTransactionRecord record)
        {
            if (record == null) throw new ArgumentNullException("record");
            ValidateRecord(record);
            if (record.State == TransactionState.Committed || record.State == TransactionState.RolledBack) return;
            if (record.State == TransactionState.Prepared)
            {
                record.State = TransactionState.RolledBack;
                Save(record);
                return;
            }
            EnsureRootDirectory(record.InstallRoot, false);
            EnsureRootDirectory(record.BackupRoot, false);
            // Preflight every file before restoring any file. A missing/corrupt backup must fail closed.
            foreach (TransactionFile file in record.Files)
            {
                EnsureNoReparsePath(record.InstallRoot, file.TargetPath, true);
                if (file.Existed)
                {
                    if (file.OriginalSize < 0 || !ManifestValidator.IsSha256(file.OriginalSha256)) throw new IOException("Transaction thiếu metadata backup: " + file.RelativePath);
                    EnsureNoReparsePath(record.BackupRoot, file.BackupPath, false);
                    FileIntegrity.Verify(file.BackupPath, file.OriginalSize, file.OriginalSha256);
                }
            }
            for (int i = record.Files.Count - 1; i >= 0; i--)
            {
                TransactionFile file = record.Files[i];
                if (file.Existed) { Directory.CreateDirectory(Path.GetDirectoryName(file.TargetPath)); File.Copy(file.BackupPath, file.TargetPath, true); }
                else if (File.Exists(file.TargetPath)) { EnsureNoReparsePath(record.InstallRoot, file.TargetPath, false); File.Delete(file.TargetPath); }
            }
            record.State = TransactionState.RolledBack; Save(record);
        }

        public UpdateTransactionRecord Load()
        {
            if (!File.Exists(_journalPath)) return null;
            UpdateTransactionRecord record;
            try { record = _json.Deserialize<UpdateTransactionRecord>(File.ReadAllText(_journalPath, Encoding.UTF8)); }
            catch (Exception ex) { throw new IOException("Journal transaction không đọc được.", ex); }
            ValidateRecord(record);
            return record;
        }

        private void Save(UpdateTransactionRecord record)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_journalPath));
            string temp = _journalPath + ".tmp";
            byte[] bytes = Encoding.UTF8.GetBytes(_json.Serialize(record));
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(_journalPath)) File.Replace(temp, _journalPath, null, true); else File.Move(temp, _journalPath);
        }

        private static string SafeCombine(string root, string relative)
        {
            string normalizedRoot = NormalizeRoot(root, "root");
            string normalizedRelative = ManifestValidator.NormalizeRelativePath(relative);
            string full = Path.GetFullPath(Path.Combine(normalizedRoot, normalizedRelative.Replace('/', Path.DirectorySeparatorChar)));
            string prefix = normalizedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!String.Equals(full, normalizedRoot, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("Đường dẫn transaction vượt root.");
            return full;
        }

        private static string NormalizeRoot(string value, string name)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new IOException("Thiếu " + name + ".");
            try { return Path.GetFullPath(value); }
            catch (Exception ex) { throw new IOException("Đường dẫn " + name + " không hợp lệ.", ex); }
        }

        private static void ValidateRecord(UpdateTransactionRecord record)
        {
            if (record == null || String.IsNullOrWhiteSpace(record.Id) || record.Id.Length > 64) throw new IOException("Transaction record không hợp lệ.");
            if (!Enum.IsDefined(typeof(TransactionState), record.State)) throw new IOException("Transaction state không hợp lệ.");
            record.InstallRoot = NormalizeRoot(record.InstallRoot, "installRoot");
            record.StageRoot = NormalizeRoot(record.StageRoot, "stageRoot");
            record.BackupRoot = NormalizeRoot(record.BackupRoot, "backupRoot");
            if (IsWithin(record.InstallRoot, record.StageRoot) || IsWithin(record.StageRoot, record.InstallRoot) || IsWithin(record.InstallRoot, record.BackupRoot) || IsWithin(record.BackupRoot, record.InstallRoot) || IsWithin(record.StageRoot, record.BackupRoot) || IsWithin(record.BackupRoot, record.StageRoot))
                throw new IOException("Transaction roots không được lồng nhau.");
            if (record.Files == null || record.Files.Count == 0 || record.Files.Count > 10000) throw new IOException("Transaction files không hợp lệ.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TransactionFile file in record.Files)
            {
                if (file == null) throw new IOException("Transaction có file null.");
                string relative = ManifestValidator.NormalizeRelativePath(file.RelativePath);
                if (!seen.Add(relative)) throw new IOException("Transaction có file trùng.");
                if (!String.Equals(relative, file.RelativePath, StringComparison.Ordinal)) throw new IOException("Transaction relative path không canonical.");
                if (!ManifestValidator.DefaultApplicationFilePolicy(relative)) throw new IOException("Transaction file nằm ngoài application inventory: " + relative);
                if (!String.Equals(SafeCombine(record.InstallRoot, relative), NormalizeRoot(file.TargetPath, "targetPath"), StringComparison.OrdinalIgnoreCase) || !String.Equals(SafeCombine(record.BackupRoot, relative), NormalizeRoot(file.BackupPath, "backupPath"), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Transaction file path không thuộc root.");
                if (file.Size < 0 || !ManifestValidator.IsSha256(file.Sha256)) throw new IOException("Transaction staged file metadata không hợp lệ.");
                if (file.Existed && (file.OriginalSize < 0 || (file.OriginalSha256 != null && !ManifestValidator.IsSha256(file.OriginalSha256)))) throw new IOException("Transaction original file metadata không hợp lệ.");
            }
        }

        private static bool IsWithin(string root, string candidate)
        {
            string a = NormalizeRoot(root, "root").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string b = NormalizeRoot(candidate, "candidate").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
        }

        private static void EnsureRootDirectory(string path, bool allowMissing)
        {
            EnsureNoReparseInExistingAncestors(path);
            if (!Directory.Exists(path))
            {
                if (!allowMissing) throw new DirectoryNotFoundException(path);
                Directory.CreateDirectory(path);
            }
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0) throw new IOException("Root là reparse point: " + path);
        }

        private static void EnsureNoReparseInExistingAncestors(string path)
        {
            string full = NormalizeRoot(path, "path");
            string root = Path.GetPathRoot(full);
            string current = root;
            string remainder = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string segment in remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                if (Directory.Exists(current) || File.Exists(current))
                {
                    FileAttributes attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) throw new IOException("Đường dẫn chứa reparse point: " + current);
                }
                else break;
            }
        }

        private static void EnsureNoReparsePath(string root, string path, bool allowMissingLeaf)
        {
            string normalizedRoot = NormalizeRoot(root, "root");
            string full = NormalizeRoot(path, "path");
            if (!IsWithinOrEqual(normalizedRoot, full)) throw new IOException("Đường dẫn vượt root.");
            EnsureRootDirectory(normalizedRoot, false);
            string remainder = full.Substring(normalizedRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string current = normalizedRoot;
            string[] segments = remainder.Length == 0 ? new string[0] : remainder.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length; i++)
            {
                current = Path.Combine(current, segments[i]);
                if (Directory.Exists(current) || File.Exists(current))
                {
                    FileAttributes attrs = File.GetAttributes(current);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) throw new IOException("Đường dẫn chứa reparse point: " + current);
                    if (i == segments.Length - 1 && Directory.Exists(current) && !allowMissingLeaf) throw new IOException("Đường dẫn file là thư mục: " + current);
                }
                else if (!allowMissingLeaf || i < segments.Length - 1) break;
            }
        }

        private static bool IsWithinOrEqual(string root, string candidate)
        {
            string a = NormalizeRoot(root, "root").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string b = NormalizeRoot(candidate, "candidate").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return String.Equals(a, b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static void RequireState(UpdateTransactionRecord record, TransactionState expected)
        {
            if (record == null || record.State != expected) throw new InvalidOperationException("Trạng thái transaction không hợp lệ.");
        }
    }
}
