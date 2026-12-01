using MasanUpdater;
using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MASAN_SERIALIZATION.Infrastructure
{
    public enum ManifestClientError { None, InvalidRequest, Timeout, Cancelled, Transport, TooLarge, InvalidJson, VerificationFailed }

    public sealed class ManifestClientResult
    {
        public ManifestClientError Error { get; private set; }
        public ManifestValidationResult Validation { get; private set; }
        public bool Success { get { return Error == ManifestClientError.None && Validation != null; } }
        internal ManifestClientResult(ManifestClientError error, ManifestValidationResult validation = null)
        { Error = error; Validation = validation; }
    }

    /// <summary>Chỉ đọc manifest HTTPS; publicKey phải lấy từ cấu hình tin cậy đã ghim, không lấy từ endpoint.</summary>
    public sealed class UpdateManifestClient
    {
        public const int MaximumBytes = 1024 * 1024;

        public async Task<ManifestClientResult> FetchAsync(Uri endpoint, RSA publicKey, string currentVersion,
            string launcherVersion, Func<string, bool> fileAllowlist, int timeoutMilliseconds = 15000,
            int maximumBytes = MaximumBytes, CancellationToken cancellationToken = default(CancellationToken))
        {
            SemanticVersion parsed;
            if (endpoint == null || !endpoint.IsAbsoluteUri || endpoint.Scheme != Uri.UriSchemeHttps ||
                !String.IsNullOrEmpty(endpoint.UserInfo) || !String.IsNullOrEmpty(endpoint.Fragment) ||
                publicKey == null || !SemanticVersion.TryParse(currentVersion, out parsed) ||
                !SemanticVersion.TryParse(launcherVersion, out parsed) || fileAllowlist == null ||
                timeoutMilliseconds < 1 || timeoutMilliseconds > 120000 || maximumBytes < 1 || maximumBytes > MaximumBytes)
                return new ManifestClientResult(ManifestClientError.InvalidRequest);

            var request = (HttpWebRequest)WebRequest.Create(endpoint);
            request.Method = "GET";
            request.AllowAutoRedirect = false; // Không cho redirect hạ HTTPS hoặc đổi trust endpoint.
            request.AutomaticDecompression = DecompressionMethods.None;
            request.Accept = "application/json";
            request.Timeout = timeoutMilliseconds;
            request.ReadWriteTimeout = timeoutMilliseconds;
            request.UseDefaultCredentials = false;
            // Giữ xác minh chứng thư TLS mặc định; không thay callback hoặc cấu hình TLS toàn cục.
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                deadline.CancelAfter(timeoutMilliseconds);
                using (deadline.Token.Register(request.Abort))
                {
                    try
                    {
                        using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                        {
                            if (response.StatusCode != HttpStatusCode.OK || !String.IsNullOrEmpty(response.ContentEncoding))
                                return new ManifestClientResult(ManifestClientError.Transport);
                            if (response.ContentLength > maximumBytes)
                                return new ManifestClientResult(ManifestClientError.TooLarge);
                            using (var input = response.GetResponseStream())
                            using (var bytes = new MemoryStream())
                            {
                                var buffer = new byte[8192];
                                while (true)
                                {
                                    deadline.Token.ThrowIfCancellationRequested();
                                    int read = await input.ReadAsync(buffer, 0, Math.Min(buffer.Length, maximumBytes - (int)bytes.Length + 1), deadline.Token).ConfigureAwait(false);
                                    if (read == 0) break;
                                    if (bytes.Length + read > maximumBytes) return new ManifestClientResult(ManifestClientError.TooLarge);
                                    bytes.Write(buffer, 0, read);
                                }
                                deadline.Token.ThrowIfCancellationRequested();
                                return Verify(bytes.ToArray(), publicKey, currentVersion, launcherVersion, fileAllowlist);
                            }
                        }
                    }
                    catch (Exception ex) when (ex is WebException || ex is IOException || ex is OperationCanceledException || ex is ObjectDisposedException)
                    {
                        return new ManifestClientResult(cancellationToken.IsCancellationRequested ? ManifestClientError.Cancelled :
                            deadline.IsCancellationRequested ? ManifestClientError.Timeout : ManifestClientError.Transport);
                    }
                }
            }
        }

        internal static ManifestClientResult Verify(byte[] bytes, RSA publicKey, string currentVersion,
            string launcherVersion, Func<string, bool> fileAllowlist)
        {
            UpdateManifest manifest;
            try
            {
                string json = new UTF8Encoding(false, true).GetString(bytes);
                if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
                manifest = ManifestJson.Parse(json);
            }
            catch (Exception ex) when (ex is ManifestValidationException || ex is DecoderFallbackException || ex is FormatException || ex is InvalidCastException)
            { return new ManifestClientResult(ManifestClientError.InvalidJson); }
            try
            {
                if (String.IsNullOrEmpty(manifest.MinLauncherVersion)) return new ManifestClientResult(ManifestClientError.VerificationFailed);
                return new ManifestClientResult(ManifestClientError.None, ManifestValidator.Validate(manifest, publicKey,
                    new ManifestValidationOptions { ExpectedProductId = "MASAN-SERIALIZATION", ExpectedRid = "win-x64",
                        CurrentVersion = currentVersion, MinLauncherVersion = launcherVersion, FilePathPolicy = fileAllowlist,
                        AllowDowngrade = false, AllowEqualVersion = false }));
            }
            catch (Exception ex) when (ex is ManifestValidationException || ex is CryptographicException || ex is FormatException)
            { return new ManifestClientResult(ManifestClientError.VerificationFailed); }
        }
    }
}
