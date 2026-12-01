using System;
using System.IO;
using System.Security.Cryptography;

namespace MasanUpdater
{
    public static class FileIntegrity
    {
        public static string ComputeSha256(string path)
        {
            if (path == null) throw new ArgumentNullException("path");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        public static void Verify(string path, long expectedSize, string expectedSha256)
        {
            if (!File.Exists(path)) throw new IOException("Không tìm thấy file: " + path);
            var info = new FileInfo(path);
            if (info.Length != expectedSize) throw new IOException("Kích thước file không khớp: " + path);
            if (!String.Equals(ComputeSha256(path), expectedSha256, StringComparison.OrdinalIgnoreCase)) throw new IOException("SHA-256 file không khớp: " + path);
        }

        public static string ToHex(byte[] bytes)
        {
            var chars = new char[bytes.Length * 2];
            const string alphabet = "0123456789abcdef";
            for (int i = 0; i < bytes.Length; i++) { chars[i * 2] = alphabet[bytes[i] >> 4]; chars[i * 2 + 1] = alphabet[bytes[i] & 15]; }
            return new string(chars);
        }
    }
}
