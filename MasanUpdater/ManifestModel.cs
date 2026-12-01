using System;
using System.Collections.Generic;

namespace MasanUpdater
{
    public sealed class UpdateManifest
    {
        public int SchemaVersion { get; set; }
        public string ProductId { get; set; }
        public string Version { get; set; }
        public string MinLauncherVersion { get; set; }
        public string Channel { get; set; }
        public string Rid { get; set; }
        public string PackageUrl { get; set; }
        public long PackageSize { get; set; }
        public string PackageSha256 { get; set; }
        public string Signature { get; set; }
        public List<UpdateFile> Files { get; set; } = new List<UpdateFile>();
    }

    public sealed class UpdateFile
    {
        public string Path { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }
    }

    public sealed class ManifestValidationOptions
    {
        public ManifestValidationOptions()
        {
            FilePathPolicy = ManifestValidator.DefaultApplicationFilePolicy;
        }

        public string ExpectedProductId { get; set; }
        public string ExpectedRid { get; set; }
        public string CurrentVersion { get; set; }
        public bool AllowEqualVersion { get; set; }
        public bool AllowDowngrade { get; set; }
        public string MinLauncherVersion { get; set; }
        public Func<string, bool> FilePathPolicy { get; set; }
    }

    public sealed class ManifestValidationResult
    {
        public UpdateManifest Manifest { get; private set; }
        public string CanonicalPayload { get; private set; }
        public ManifestValidationResult(UpdateManifest manifest, string canonicalPayload)
        {
            Manifest = manifest;
            CanonicalPayload = canonicalPayload;
        }
    }
}
