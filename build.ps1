# 電腦維修快檢 PC QuickInspect — 一鍵建置與打包腳本（在家 / 公司電腦皆可直接使用）
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   電腦維修快檢 PC QuickInspect — 自動建置與打包工具" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# 1. 尋找 dotnet SDK（若這台電腦尚未安裝，自動下載免安裝版到 LocalAppData）
$dotnet = $null
$cmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($cmd) { $dotnet = $cmd.Source }
elseif (Test-Path "$env:LOCALAPPDATA\dotnet-sdk\dotnet.exe") { $dotnet = "$env:LOCALAPPDATA\dotnet-sdk\dotnet.exe" }

if (-not $dotnet) {
    Write-Host "[1/3] 偵測到此電腦尚未安裝 .NET 8 SDK，正在自動下載免安裝 SDK..." -ForegroundColor Yellow
    $inst = Join-Path $env:TEMP "dotnet-install.ps1"
    Invoke-WebRequest "https://dot.net/v1/dotnet-install.ps1" -OutFile $inst -UseBasicParsing
    & $inst -Channel 8.0 -InstallDir "$env:LOCALAPPDATA\dotnet-sdk" -NoPath
    $dotnet = "$env:LOCALAPPDATA\dotnet-sdk\dotnet.exe"
}
Write-Host "[1/3] 使用編譯器：$dotnet" -ForegroundColor Green

# 2. 編譯 Release 版本
Write-Host "[2/3] 正在編譯 Release 版本..." -ForegroundColor Yellow
Push-Location $root
try {
    & $dotnet build -c Release -v minimal
    if ($LASTEXITCODE -ne 0) { throw "建置失敗 (ExitCode=$LASTEXITCODE)" }
} finally {
    Pop-Location
}

# 3. 打包防誤報免加殼可攜版到 Release_Portable
Write-Host "[3/3] 正在打包至 Release_Portable\ ..." -ForegroundColor Yellow
$src = Join-Path $root "bin\Release\net48"
$out = Join-Path $root "Release_Portable"
$libs = Join-Path $out "libs"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $libs | Out-Null

Copy-Item (Join-Path $src "PCQuickInspect.exe") (Join-Path $out "電腦維修快檢_PCQuickInspect.exe") -Force
Copy-Item (Join-Path $src "PCQuickInspect.exe.config") (Join-Path $out "電腦維修快檢_PCQuickInspect.exe.config") -Force
$guide = Join-Path $root "Assets\使用說明.txt"
if (Test-Path $guide) {
    Copy-Item $guide (Join-Path $out "使用說明.txt") -Force
}
Get-ChildItem (Join-Path $src "*.dll") | Copy-Item -Destination $libs -Force

Write-Host ""
Write-Host "建置與打包完成！" -ForegroundColor Green
Write-Host "輸出目錄：$out" -ForegroundColor Cyan
Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
