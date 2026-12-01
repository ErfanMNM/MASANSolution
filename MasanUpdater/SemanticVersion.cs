using System;
using System.Globalization;
using System.Numerics;

namespace MasanUpdater
{
    /// <summary>Phiên bản SemVer tối thiểu, không cho phép so sánh mơ hồ.</summary>
    public sealed class SemanticVersion : IComparable<SemanticVersion>
    {
        public BigInteger Major { get; private set; }
        public BigInteger Minor { get; private set; }
        public BigInteger Patch { get; private set; }
        public string PreRelease { get; private set; }
        public string BuildMetadata { get; private set; }

        private SemanticVersion(BigInteger major, BigInteger minor, BigInteger patch, string preRelease, string buildMetadata)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            PreRelease = preRelease ?? string.Empty;
            BuildMetadata = buildMetadata ?? string.Empty;
        }

        public static SemanticVersion Parse(string value)
        {
            SemanticVersion result;
            if (!TryParse(value, out result))
                throw new FormatException("Version phải có dạng major.minor.patch[-prerelease].");
            return result;
        }

        public static bool TryParse(string value, out SemanticVersion result)
        {
            result = null;
            if (String.IsNullOrWhiteSpace(value)) return false;
            string input = value.Trim();
            if (!String.Equals(input, value, StringComparison.Ordinal)) return false;
            string build = String.Empty;
            int plus = input.IndexOf('+');
            if (plus >= 0)
            {
                if (input.IndexOf('+', plus + 1) >= 0) return false;
                build = input.Substring(plus + 1);
                input = input.Substring(0, plus);
                if (!IsIdentifierList(build, false)) return false;
            }
            string pre = String.Empty;
            int dash = input.IndexOf('-');
            if (dash >= 0)
            {
                pre = input.Substring(dash + 1);
                input = input.Substring(0, dash);
                if (!IsIdentifierList(pre, true)) return false;
            }
            string[] numbers = input.Split('.');
            if (numbers.Length != 3) return false;
            BigInteger major, minor, patch;
            if (!TryParseNumber(numbers[0], out major) || !TryParseNumber(numbers[1], out minor) || !TryParseNumber(numbers[2], out patch)) return false;
            result = new SemanticVersion(major, minor, patch, pre, build);
            return true;
        }

        private static bool TryParseNumber(string text, out BigInteger value)
        {
            value = BigInteger.Zero;
            if (String.IsNullOrEmpty(text) || (text.Length > 1 && text[0] == '0')) return false;
            for (int i = 0; i < text.Length; i++) if (text[i] < '0' || text[i] > '9') return false;
            return BigInteger.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsIdentifierList(string value, bool preRelease)
        {
            if (String.IsNullOrEmpty(value)) return false;
            string[] parts = value.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (String.IsNullOrEmpty(part)) return false;
                bool numeric = true;
                for (int j = 0; j < part.Length; j++)
                {
                    char c = part[j];
                    if (c < '0' || c > '9') numeric = false;
                    if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '-')) return false;
                }
                if (preRelease && numeric && part.Length > 1 && part[0] == '0') return false;
            }
            return true;
        }

        public int CompareTo(SemanticVersion other)
        {
            if (other == null) return 1;
            int c = Major.CompareTo(other.Major);
            if (c != 0) return c;
            c = Minor.CompareTo(other.Minor);
            if (c != 0) return c;
            c = Patch.CompareTo(other.Patch);
            if (c != 0) return c;
            if (String.Equals(PreRelease, other.PreRelease, StringComparison.Ordinal)) return 0;
            if (String.IsNullOrEmpty(PreRelease)) return 1;
            if (String.IsNullOrEmpty(other.PreRelease)) return -1;
            string[] a = PreRelease.Split('.');
            string[] b = other.PreRelease.Split('.');
            int count = Math.Min(a.Length, b.Length);
            for (int i = 0; i < count; i++)
            {
                BigInteger an, bn;
                bool ai = TryParseNumber(a[i], out an);
                bool bi = TryParseNumber(b[i], out bn);
                if (ai && bi) { int n = an.CompareTo(bn); if (n != 0) return n; }
                else if (ai != bi) return ai ? -1 : 1;
                else { int s = StringComparer.Ordinal.Compare(a[i], b[i]); if (s != 0) return s; }
            }
            return a.Length.CompareTo(b.Length);
        }

        public override string ToString()
        {
            return Major.ToString(CultureInfo.InvariantCulture) + "." + Minor.ToString(CultureInfo.InvariantCulture) + "." + Patch.ToString(CultureInfo.InvariantCulture) + (String.IsNullOrEmpty(PreRelease) ? String.Empty : "-" + PreRelease) + (String.IsNullOrEmpty(BuildMetadata) ? String.Empty : "+" + BuildMetadata);
        }
    }
}
