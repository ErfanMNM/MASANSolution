[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$ArtifactDirectory,
    [Parameter(Mandatory=$true)][string]$BuildSlotGrant,
    [Parameter(Mandatory=$true)][string]$SourceCheckpoint,
    [string]$SourceRef = 'working-tree',
    [string]$Python = 'python',
    [string]$MsBuild
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ([string]::IsNullOrWhiteSpace($BuildSlotGrant)) { throw 'An explicit CEO build-slot grant is required.' }
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$output = [IO.Path]::GetFullPath($ArtifactDirectory)
if ($output.Equals($repo, [StringComparison]::OrdinalIgnoreCase) -or $output.StartsWith($repo.TrimEnd('\')+'\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Artifacts must remain outside repository.' }
if (Test-Path -LiteralPath $output) { throw 'Use a fresh external output directory.' }
if (-not $MsBuild) {
    $command = Get-Command MSBuild.exe -ErrorAction SilentlyContinue
    if ($command) { $MsBuild = $command.Source }
    else {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        if (Test-Path -LiteralPath $vswhere) {
            $found = @(& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe')
            if ($found.Count -gt 0) { $MsBuild = $found[0] }
        }
    }
}
if (-not $MsBuild -or -not (Test-Path -LiteralPath $MsBuild -PathType Leaf)) { throw 'Pass an installed full-framework MSBuild.exe.' }
$null = New-Item -ItemType Directory -Path $output
$generated = Join-Path $output 'generated'
& $Python -X utf8 (Join-Path $PSScriptRoot 'extract_workflow.py') --repo $repo --output $generated --ref $SourceRef 2>&1 | Tee-Object -FilePath (Join-Path $output 'extract.log')
if ($LASTEXITCODE -ne 0) { throw "Workflow source extraction failed: $LASTEXITCODE" }
$bin = Join-Path $output 'bin'
$obj = Join-Path $output 'obj'
$provenance = [ordered]@{
    recordedUtc = [DateTime]::UtcNow.ToString('o'); sourceCheckpointDeclaredByCaller = $SourceCheckpoint
    sourceReference = $SourceRef; buildSlotGrant = $BuildSlotGrant
    gitHead = (& git -C $repo rev-parse HEAD | Out-String).Trim()
    workingTreeStatus = @(& git -C $repo status --short)
    harnessSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Harness.cs') -Algorithm SHA256).Hash
    extractorSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'extract_workflow.py') -Algorithm SHA256).Hash
    projectSha256 = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot 'Workflow.Regression.csproj') -Algorithm SHA256).Hash
    runnerSha256 = (Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
    msbuild = $MsBuild
}
$provenance | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $output 'provenance.json') -Encoding utf8
& $MsBuild (Join-Path $PSScriptRoot 'Workflow.Regression.csproj') /t:Rebuild /p:Configuration=Release "/p:ExtractedSource=$(Join-Path $generated 'Production.Workflow.cs')" "/p:OutputPath=$bin\" "/p:IntermediateOutputPath=$obj\" /v:minimal /nologo 2>&1 | Tee-Object -FilePath (Join-Path $output 'build.log')
if ($LASTEXITCODE -ne 0) { throw "Workflow build failed: $LASTEXITCODE" }
Push-Location -LiteralPath $output
try {
    & (Join-Path $bin 'Workflow.Regression.exe') (Join-Path $output 'results.json') 2>&1 | Tee-Object -FilePath (Join-Path $output 'run.log')
    $runExit = $LASTEXITCODE
} finally { Pop-Location }
if ($runExit -ne 0) { throw "Workflow regression failed: $runExit" }
Write-Output "Workflow regression finished: $output"
