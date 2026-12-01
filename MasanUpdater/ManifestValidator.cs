using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace MasanUpdater
{
    public static class ManifestValidator
    {
        public const int SupportedSchemaVersion = 1;
        public const long MaximumPackageSize = 256L * 1024L * 1024L;

        public static ManifestValidationResult Validate(UpdateManifest manifest, RSA publicKey, ManifestValidationOptions options)
        {
            if (manifest == null) throw new ManifestValidationException("Manifest không được null.");
            if (publicKey == null) throw new ManifestValidationException("Thiếu public key để xác minh manifest.");
            if (options == null) options = new ManifestValidationOptions();
            if (manifest.SchemaVersion != SupportedSchemaVersion) throw new ManifestValidationException("Schema manifest không được hỗ trợ.");
            Require(manifest.ProductId, "productId");
            Require(manifest.Version, "version");
            Require(manifest.Rid, "rid");
            Require(manifest.Channel, "channel");
            Require(manifest.PackageSha256, "packageSha256");
            Require(manifest.Signature, "signature");
            if (!String.IsNullOrEmpty(options.ExpectedProductId) && !String.Equals(options.ExpectedProductId, manifest.ProductId, StringComparison.Ordinal))
                throw new ManifestValidationException("Manifest sai productId.");
            if (!String.IsNullOrEmpty(options.ExpectedRid) && !String.Equals(options.ExpectedRid, manifest.Rid, StringComparison.Ordinal))
                throw new ManifestValidationException("Manifest sai rid.");
            if (!String.Equals(manifest.Channel, "pilot", StringComparison.OrdinalIgnoreCase) && !String.Equals(manifest.Channel, "stable", StringComparison.OrdinalIgnoreCase))
                throw new ManifestValidationException("Channel chỉ được là pilot hoặc stable.");
            SemanticVersion version = SemanticVersion.Parse(manifest.Version);
            if (!options.AllowDowngrade && !String.IsNullOrEmpty(options.CurrentVersion))
            {
                SemanticVersion current = SemanticVersion.Parse(options.CurrentVersion);
                int comparison = version.CompareTo(current);
                if (comparison < 0 || (comparison == 0 && !options.AllowEqualVersion))
                    throw new ManifestValidationException("Manifest không phải phiên bản mới hơn phiên bản đang chạy.");
            }
            if (!String.IsNullOrEmpty(options.MinLauncherVersion) && !String.IsNullOrEmpty(manifest.MinLauncherVersion))
            {
                if (SemanticVersion.Parse(options.MinLauncherVersion).CompareTo(SemanticVersion.Parse(manifest.MinLauncherVersion)) < 0)
                    throw new ManifestValidationException("Launcher hiện tại không đạt minLauncherVersion.");
            }
            if (manifest.PackageSize <= 0 || manifest.PackageSize > MaximumPackageSize)
                throw new ManifestValidationException("packageSize vượt giới hạn cho phép.");
            if (!IsSha256(manifest.PackageSha256)) throw new ManifestValidationException("packageSha256 phải là SHA-256 hex.");
            byte[] signature;
            try { signature = Convert.FromBase64String(manifest.Signature); }
            catch { throw new ManifestValidationException("signature không phải Base64."); }
            if (signature.Length == 0) throw new ManifestValidationException("signature rỗng.");
            ValidateFiles(manifest.Files, options.FilePathPolicy);
            string canonical = ManifestCanonicalizer.Build(manifest);
            bool valid;
            try { valid = publicKey.VerifyData(System.Text.Encoding.UTF8.GetBytes(canonical), signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
            catch (Exception ex) { throw new ManifestValidationException("Không thể xác minh signature: " + ex.Message); }
            if (!valid) throw new ManifestValidationException("Signature manifest không hợp lệ.");
            return new ManifestValidationResult(manifest, canonical);
        }

        public static void ValidateFiles(IList<UpdateFile> files, Func<string, bool> filePathPolicy)
        {
            if (files == null || files.Count == 0) throw new ManifestValidationException("Manifest phải có ít nhất một file.");
            if (filePathPolicy == null) throw new ManifestValidationException("Manifest bắt buộc có application file allowlist.");
            if (files.Count > 10000) throw new ManifestValidationException("Manifest có quá nhiều file.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Count; i++)
            {
                UpdateFile file = files[i];
                if (file == null) throw new ManifestValidationException("File entry không được null.");
                string path = NormalizeRelativePath(file.Path);
                if (!seen.Add(path)) throw new ManifestValidationException("Manifest có file trùng: " + path);
                if (file.Size < 0) throw new ManifestValidationException("Kích thước file không hợp lệ: " + path);
                if (!IsSha256(file.Sha256)) throw new ManifestValidationException("SHA-256 file không hợp lệ: " + path);
                // The caller may narrow the inventory, but can never broaden the
                // updater's application inventory.  The package boundary is a
                // security boundary, so a missing or permissive callback fails
                // closed through the built-in inventory below.
                if (!DefaultApplicationFilePolicy(path) || !filePathPolicy(path)) throw new ManifestValidationException("File nằm ngoài allowlist: " + path);
            }
        }

        public static string NormalizeRelativePath(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ManifestValidationException("Đường dẫn file rỗng.");
            if (!String.Equals(value, value.Trim(), StringComparison.Ordinal) || value.IndexOf('\\') >= 0)
                throw new ManifestValidationException("Đường dẫn file phải là canonical POSIX path: " + value);
            string path = value;
            if (path.StartsWith("/", StringComparison.Ordinal) || path.Contains(":") || path.Split('/').Any(p => p == ".." || p.Length == 0 || p == "."))
                throw new ManifestValidationException("Đường dẫn file không an toàn: " + value);
            if (path.IndexOf('\0') >= 0) throw new ManifestValidationException("Đường dẫn file chứa ký tự null.");
            return path;
        }

        public static bool IsSha256(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        public static Func<string, bool> DefaultApplicationFilePolicy
        {
            get
            {
                return IsApprovedApplicationFile;
            }
        }

        // This is deliberately an exact, versioned inventory.  New application
        // binaries/resources must be added here as part of a reviewed release;
        // extension- or directory-based fallbacks would turn the package into a
        // launcher/bootstrap/config/data replacement channel.
        private static readonly HashSet<string> ApprovedApplicationFiles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "MASAN-SERIALIZATION.exe",
                "MasanUpdater.dll"
            };

        public static bool IsApprovedApplicationFile(string path)
        {
            string normalized = NormalizeRelativePath(path);
            if (normalized.IndexOf("/Server_Service/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.StartsWith("Server_Service/", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("bootstrap/", StringComparison.OrdinalIgnoreCase)) return false;
            string extension = Path.GetExtension(normalized).ToLowerInvariant();
            if (extension == ".config" || extension == ".ini" || extension == ".json" || extension == ".xml" ||
                extension == ".db" || extension == ".db3" || extension == ".sqlite" || extension == ".sqlite3" ||
                extension == ".log" || extension == ".lic" || extension == ".bak" || extension == ".pem" || extension == ".key") return false;
            return ApprovedApplicationFiles.Contains(normalized);
        }

        private static void Require(string value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ManifestValidationException("Manifest thiếu " + field + ".");
        }
    }
}
