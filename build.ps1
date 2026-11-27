$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = Join-Path $dir "Program.cs"
$out = Join-Path $dir "AntigravityContextMonitor.exe"

Get-Process -Name AntigravityContextMonitor -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 250

& $csc /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 `
  /r:System.dll `
  /r:System.Drawing.dll `
  /r:System.Windows.Forms.dll `
  /out:$out `
  $src

if ($LASTEXITCODE -ne 0) {
    throw "Compile failed with exit code $LASTEXITCODE"
}
Write-Host "Build succeeded: $out" -ForegroundColor Green
