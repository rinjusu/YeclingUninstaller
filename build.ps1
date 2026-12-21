# Build Yecling Uninstaller (Release + Unit Tests)
$ErrorActionPreference = "Stop"
$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "Building Yecling Uninstaller (Release x64)..." -ForegroundColor Cyan
& $msbuild "$root\YeclingUninstaller.csproj" /p:Configuration=Release /t:Rebuild /v:minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Running unit tests..." -ForegroundColor Cyan
& $msbuild "$root\Tests\YeclingTests.csproj" /p:Configuration=Release /t:Rebuild /v:minimal
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& "$root\Tests\bin\Release\YeclingTests.exe"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = "$root\bin\Release\YeclingUninstaller.exe"
Write-Host ""
Write-Host "Standalone executable ready: $exe" -ForegroundColor Green
