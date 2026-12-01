using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace MasanUpdater
{
    /// <summary>Parser JSON không dùng dynamic để giữ tương thích .NET Framework 4.8.</summary>
    public static class ManifestJson
    {
        public static UpdateManifest Parse(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) throw new ManifestValidationException("Manifest rỗng.");
            object raw;
            try { raw = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024 }.DeserializeObject(json); }
            catch (Exception ex) { throw new ManifestValidationException("Manifest JSON không hợp lệ: " + ex.Message); }
            var map = raw as IDictionary<string, object>;
            if (map == null) throw new ManifestValidationException("Manifest phải là JSON object.");
            var manifest = new UpdateManifest
            {
                SchemaVersion = GetInt(map, "schemaVersion"),
                ProductId = GetString(map, "productId"),
                Version = GetString(map, "version"),
                MinLauncherVersion = GetString(map, "minLauncherVersion"),
                Channel = GetString(map, "channel"),
                Rid = GetString(map, "rid"),
                PackageUrl = GetString(map, "packageUrl"),
                PackageSize = GetLong(map, "packageSize"),
                PackageSha256 = GetString(map, "packageSha256"),
                Signature = GetString(map, "signature")
            };
            object filesObject;
            if (!map.TryGetValue("files", out filesObject)) throw new ManifestValidationException("Manifest thiếu files.");
            var files = filesObject as IEnumerable;
            if (files == null || files is string) throw new ManifestValidationException("Manifest files phải là mảng.");
            foreach (object item in files)
            {
                var fileMap = item as IDictionary<string, object>;
                if (fileMap == null) throw new ManifestValidationException("File entry phải là object.");
                manifest.Files.Add(new UpdateFile
                {
                    Path = GetString(fileMap, "path"),
                    Size = GetLong(fileMap, "size"),
                    Sha256 = GetString(fileMap, "sha256")
                });
            }
            return manifest;
        }

        private static string GetString(IDictionary<string, object> map, string name)
        {
            object value;
            if (!map.TryGetValue(name, out value) || value == null) return null;
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static int GetInt(IDictionary<string, object> map, string name)
        {
            object value;
            if (!map.TryGetValue(name, out value) || value == null) return 0;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); }
            catch { throw new ManifestValidationException("Manifest field " + name + " phải là số nguyên."); }
        }

        private static long GetLong(IDictionary<string, object> map, string name)
        {
            object value;
            if (!map.TryGetValue(name, out value) || value == null) return 0;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); }
            catch { throw new ManifestValidationException("Manifest field " + name + " phải là số."); }
        }
    }
}
