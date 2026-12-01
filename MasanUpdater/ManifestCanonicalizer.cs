using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MasanUpdater
{
    /// <summary>Tạo payload ký ổn định, không bao gồm trường Signature.</summary>
    public static class ManifestCanonicalizer
    {
        public static byte[] GetBytes(UpdateManifest manifest)
        {
            return Encoding.UTF8.GetBytes(Build(manifest));
        }

        public static string Build(UpdateManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException("manifest");
            var files = (manifest.Files ?? new List<UpdateFile>())
                .Select(file => new { File = file, Path = file == null ? null : ManifestValidator.NormalizeRelativePath(file.Path) })
                .OrderBy(item => item.Path ?? String.Empty, StringComparer.Ordinal)
                .ToList();
            var b = new StringBuilder();
            b.Append("{\"schemaVersion\":").Append(manifest.SchemaVersion);
            AppendString(b, "productId", manifest.ProductId);
            AppendString(b, "version", manifest.Version);
            AppendString(b, "minLauncherVersion", manifest.MinLauncherVersion);
            AppendString(b, "channel", manifest.Channel);
            AppendString(b, "rid", manifest.Rid);
            AppendString(b, "packageUrl", manifest.PackageUrl);
            b.Append(",\"packageSize\":").Append(manifest.PackageSize);
            AppendString(b, "packageSha256", manifest.PackageSha256);
            b.Append(",\"files\":[");
            for (int i = 0; i < files.Count; i++)
            {
                if (i > 0) b.Append(',');
                UpdateFile file = files[i].File;
                if (file == null) throw new ManifestValidationException("File entry không được null.");
                b.Append("{\"path\":"); AppendJsonString(b, files[i].Path);
                b.Append(",\"size\":").Append(file.Size);
                b.Append(",\"sha256\":"); AppendJsonString(b, file.Sha256);
                b.Append('}');
            }
            b.Append("]}");
            return b.ToString();
        }

        private static void AppendString(StringBuilder b, string name, string value)
        {
            b.Append(",\"").Append(name).Append("\":");
            AppendJsonString(b, value);
        }

        private static void AppendJsonString(StringBuilder b, string value)
        {
            if (value == null) { b.Append("null"); return; }
            b.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\b': b.Append("\\b"); break;
                    case '\f': b.Append("\\f"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 0x20) b.Append("\\u").Append(((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            b.Append('"');
        }
    }

    public sealed class ManifestValidationException : Exception
    {
        public ManifestValidationException(string message) : base(message) { }
    }
}
