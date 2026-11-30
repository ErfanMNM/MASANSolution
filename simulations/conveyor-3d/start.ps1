param([int]$Port = 8768)
$ErrorActionPreference = 'Stop'
$pythonCommand = Get-Command python -ErrorAction Stop
$serverScript = Join-Path $PSScriptRoot 'serve.py'
$stdoutLog = Join-Path $PSScriptRoot 'server.stdout.log'
$stderrLog = Join-Path $PSScriptRoot 'server.stderr.log'
$serverProcess = Start-Process -FilePath $pythonCommand.Source -ArgumentList @('-u', ('"' + $serverScript + '"'), '--port', $Port) -WorkingDirectory $PSScriptRoot -WindowStyle Hidden -RedirectStandardOutput $stdoutLog -RedirectStandardError $stderrLog -PassThru
Start-Sleep -Milliseconds 500
if ($serverProcess.HasExited) {
    throw "Không mở được mô hình. Kiểm tra cổng $Port và file server.stderr.log."
}
@{ pid = $serverProcess.Id; url = "http://127.0.0.1:$Port"; root = $PSScriptRoot } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'server-process.json') -Encoding utf8
Write-Output "Mô hình đang chạy tại http://127.0.0.1:$Port (PID $($serverProcess.Id))."
