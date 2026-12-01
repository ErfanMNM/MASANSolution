using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace MasanUpdater
{
    /// <summary>Giải nén ZIP vào staging và kiểm tra đúng file manifest trước khi publish.</summary>
    public sealed class UpdateStager
    {
        public string Stage(UpdateManifest manifest, string packagePath, string stagingRoot)
        {
            if (manifest == null) throw new ArgumentNullException("manifest");
            if (String.IsNullOrWhiteSpace(packagePath) || String.IsNullOrWhiteSpace(stagingRoot)) throw new ArgumentException("Thiếu packagePath hoặc stagingRoot.");
            if (!File.Exists(packagePath)) throw new FileNotFoundException("Không tìm thấy package.", packagePath);
            // Stage is also a trust boundary.  Do not rely on a caller having
            // validated the manifest before handing it to this API.
            ManifestValidator.ValidateFiles(manifest.Files, ManifestValidator.DefaultApplicationFilePolicy);
            if (new FileInfo(packagePath).Length != manifest.PackageSize) throw new IOException("Kích thước package không khớp.");
            FileIntegrity.Verify(packagePath, manifest.PackageSize, manifest.PackageSha256);
            string stage = Path.Combine(Path.GetFullPath(stagingRoot), "stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                using (var archive = ZipFile.OpenRead(packagePath))
                {
                    var allowed = new Dictionary<string, UpdateFile>(StringComparer.OrdinalIgnoreCase);
                    foreach (UpdateFile file in manifest.Files) allowed.Add(ManifestValidator.NormalizeRelativePath(file.Path), file);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (String.IsNullOrEmpty(entry.Name)) continue;
                        string relative = ManifestValidator.NormalizeRelativePath(entry.FullName);
                        UpdateFile file;
                        if (!allowed.TryGetValue(relative, out file)) throw new ManifestValidationException("Package chứa file ngoài manifest: " + relative);
                        if (!seen.Add(relative)) throw new ManifestValidationException("Package chứa file trùng: " + relative);
                        string destination = Path.Combine(stage, relative.Replace('/', Path.DirectorySeparatorChar));
                        string full = Path.GetFullPath(destination);
                        if (!full.StartsWith(Path.GetFullPath(stage).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("Entry vượt staging root.");
                        Directory.CreateDirectory(Path.GetDirectoryName(full));
                        entry.ExtractToFile(full, false);
                        FileIntegrity.Verify(full, file.Size, file.Sha256);
                    }
                    if (seen.Count != allowed.Count) throw new ManifestValidationException("Package thiếu file theo manifest.");
                }
                return stage;
            }
            catch
            {
                TryDelete(stage);
                throw;
            }
        }

        private static void TryDelete(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
        }
    }
}
