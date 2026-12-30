# 電腦維修快檢 PC QuickInspect — 一鍵建置並同步備份至 GitHub 與 Google Drive
# 用法：直接雙擊 Sync_All.bat，或於 PowerShell 執行：
#   .\sync.ps1
#   .\sync.ps1 -CommitMessage "fix: 修正高 DPI 縮放" -TagRelease
#   .\sync.ps1 -SkipBuild -GDriveDir "G:\我的雲端硬碟\PCQuickInspect_電腦維修快檢"

param(
    [switch]$SkipBuild,
    [switch]$SkipGitHub,
    [switch]$SkipGDrive,
    [switch]$TagRelease,
    [string]$CommitMessage = "",
    [string]$GDriveDir = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$driveFolderName = "PCQuickInspect_電腦維修快檢"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   電腦維修快檢 PC QuickInspect — GitHub + Google Drive 同步" -ForegroundColor Cyan
Write-Host "============================================================" -ForegroundColor Cyan

# 1. 讀取專案版本號
$csprojPath = Join-Path $root "PCQuickInspect.csproj"
[xml]$csproj = Get-Content $csprojPath -Encoding UTF8
$version = ($csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { $version = "1.0.0" }
Write-Host "目前版本：v$version" -ForegroundColor Green

# 2. 編譯並打包 Release_Portable
if (-not $SkipBuild) {
    Write-Host ""
    Write-Host "[步驟 1/4] 編譯 Release 執行檔並打包 Release_Portable..." -ForegroundColor Yellow
    & (Join-Path $root "build.ps1")
} else {
    Write-Host "[步驟 1/4] 已略過編譯 (-SkipBuild)" -ForegroundColor DarkGray
}

# 3. 產生最新壓縮檔 (Portable + Source) 到 dist_packages\
Write-Host ""
Write-Host "[步驟 2/4] 產生可攜版與原始碼壓縮檔..." -ForegroundColor Yellow
$distDir = Join-Path $root "dist_packages"
if (-not (Test-Path $distDir)) { New-Item -ItemType Directory -Force $distDir | Out-Null }

$portableDir = Join-Path $root "Release_Portable"
$portableZip = Join-Path $distDir "PCQuickInspect_Portable_v$version.zip"
$sourceZip   = Join-Path $distDir "PCQuickInspect_Source_v$version.zip"

if (Test-Path $portableDir) {
    if (Test-Path $portableZip) { Remove-Item $portableZip -Force }
    Compress-Archive -Path (Join-Path $portableDir "*") -DestinationPath $portableZip -Force
    Write-Host "  已產生：$portableZip" -ForegroundColor Green
} else {
    Write-Host "  找不到 Release_Portable\，略過打包可攜版 zip" -ForegroundColor DarkYellow
}

# 打包乾淨原始碼 zip（排除 .git / bin / obj / .vs / Release_Portable / dist_packages / zip）
$stageSrc = Join-Path $env:TEMP ("PCQuickInspect_src_" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $stageSrc | Out-Null
try {
    $null = & robocopy $root $stageSrc /E /NFL /NDL /NJH /NJS /NC /NS `
        /XD ".git" "bin" "obj" ".vs" "Release_Portable" "dist_packages" "__pycache__" `
        /XF "*.zip" "*.pdb" "*.user" "*.suo" ".gdrive_path.local" "Thumbs.db" "Desktop.ini"
    if ($LASTEXITCODE -gt 7) { throw "整理原始碼暫存區失敗 (robocopy exit=$LASTEXITCODE)" }
    if (Test-Path $sourceZip) { Remove-Item $sourceZip -Force }
    Compress-Archive -Path (Join-Path $stageSrc "*") -DestinationPath $sourceZip -Force
    Write-Host "  已產生：$sourceZip" -ForegroundColor Green
} finally {
    if (Test-Path $stageSrc) { Remove-Item $stageSrc -Recurse -Force -ErrorAction SilentlyContinue }
}

# 4. 同步推送至 GitHub
Write-Host ""
if (-not $SkipGitHub) {
    Write-Host "[步驟 3/4] 同步程式碼至 GitHub..." -ForegroundColor Yellow
    $gitCmd = Get-Command git -ErrorAction SilentlyContinue
    if (-not $gitCmd) {
        Write-Host "  尚未安裝 Git，略過 GitHub 同步。請安裝 Git for Windows 後再執行。" -ForegroundColor DarkYellow
    } elseif (-not (Test-Path (Join-Path $root ".git"))) {
        Write-Host "  此目錄不是 Git 倉庫（沒有 .git），略過 GitHub 同步。" -ForegroundColor DarkYellow
        Write-Host "  提示：若要同步 GitHub，請先用 git clone https://github.com/a127785334/PCQuickInspect.git 取得本機倉庫。" -ForegroundColor DarkGray
    } else {
        Push-Location $root
        try {
            $status = & git status --porcelain
            if ($status) {
                Write-Host "  偵測到以下變更：" -ForegroundColor Cyan
                $status | ForEach-Object { Write-Host "    $_" }
                if (-not $CommitMessage) {
                    $defaultMsg = "chore: sync PC QuickInspect v$version ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))"
                    $inputMsg = Read-Host "  請輸入更新說明（直接按 Enter 使用預設：$defaultMsg）"
                    $CommitMessage = if ([string]::IsNullOrWhiteSpace($inputMsg)) { $defaultMsg } else { $inputMsg.Trim() }
                }
                & git add -A
                & git commit -m $CommitMessage
                if ($LASTEXITCODE -ne 0) { throw "git commit 失敗" }
            } else {
                Write-Host "  工作區沒有未提交的變更。" -ForegroundColor DarkGray
            }

            $branch = (& git rev-parse --abbrev-ref HEAD).Trim()
            Write-Host "  正在拉取遠端最新進度並推送分支 ($branch)..." -ForegroundColor Cyan
            & git pull --rebase origin $branch
            if ($LASTEXITCODE -ne 0) { throw "git pull --rebase 失敗，請先解決衝突後再重試。" }
            & git push origin $branch
            if ($LASTEXITCODE -ne 0) { throw "git push 失敗，請確認 GitHub 登入權限。" }
            Write-Host "  GitHub 推送完成！(分支：$branch)" -ForegroundColor Green

            if ($TagRelease) {
                $tagName = "v$version"
                Write-Host "  正在標記並推送版本標籤 $tagName（將自動觸發 GitHub Actions 發布 Release）..." -ForegroundColor Cyan
                & git tag -f $tagName
                & git push -f origin $tagName
                if ($LASTEXITCODE -ne 0) { throw "推送標籤 $tagName 失敗" }
                Write-Host "  已推送標籤 $tagName！" -ForegroundColor Green
            }
        } finally {
            Pop-Location
        }
    }
} else {
    Write-Host "[步驟 3/4] 已略過 GitHub 同步 (-SkipGitHub)" -ForegroundColor DarkGray
}

# 5. 同步備份至 Google Drive（Google Drive 電腦版掛載資料夾）
Write-Host ""
if (-not $SkipGDrive) {
    Write-Host "[步驟 4/4] 同步備份至 Google Drive 資料夾..." -ForegroundColor Yellow
    $localCfg = Join-Path $root ".gdrive_path.local"

    function Resolve-GDriveTarget {
        if (-not [string]::IsNullOrWhiteSpace($GDriveDir)) { return $GDriveDir.Trim('"') }
        if (Test-Path $localCfg) {
            $saved = (Get-Content $localCfg -Raw -Encoding UTF8).Trim()
            if ($saved -and (Test-Path (Split-Path $saved -Parent))) { return $saved }
        }

        $driveRoots = @()
        foreach ($letter in [char[]]([int][char]'D'..[int][char]'Z')) {
            $dl = "${letter}:\"
            if (Test-Path $dl) {
                foreach ($sub in @("我的雲端硬碟", "My Drive")) {
                    $cand = Join-Path $dl $sub
                    if (Test-Path $cand) { $driveRoots += $cand }
                }
            }
        }
        $userGDrive = Join-Path $env:USERPROFILE "Google Drive"
        if (Test-Path $userGDrive) { $driveRoots += $userGDrive }

        foreach ($r in $driveRoots) {
            $existing = Join-Path $r $driveFolderName
            if (Test-Path $existing) { return $existing }
        }
        if ($driveRoots.Count -gt 0) {
            return (Join-Path $driveRoots[0] $driveFolderName)
        }
        return ""
    }

    $targetDrive = Resolve-GDriveTarget
    if (-not $targetDrive) {
        Write-Host "  未自動偵測到 Google Drive 電腦版磁碟（例如 G:\我的雲端硬碟）。" -ForegroundColor DarkYellow
        $entered = Read-Host "  請貼上 Google Drive 的「$driveFolderName」完整資料夾路徑（直接按 Enter 略過）"
        if (-not [string]::IsNullOrWhiteSpace($entered)) {
            $targetDrive = $entered.Trim().Trim('"')
            Set-Content -Path $localCfg -Value $targetDrive -Encoding UTF8
        }
    }

    if ($targetDrive) {
        New-Item -ItemType Directory -Force $targetDrive | Out-Null
        $driveSourceDir   = Join-Path $targetDrive "Source"
        $drivePortableDir = Join-Path $targetDrive "Release_Portable"

        $normRoot        = [System.IO.Path]::GetFullPath($root).TrimEnd('\')
        $normDriveSource = [System.IO.Path]::GetFullPath($driveSourceDir).TrimEnd('\')

        if ($normRoot -ieq $normDriveSource) {
            Write-Host "  目前工作區本身即位於 Google Drive\Source，無須重複複製原始碼。" -ForegroundColor Cyan
        } else {
            Write-Host "  正在鏡像同步原始碼 -> $driveSourceDir" -ForegroundColor Cyan
            $null = & robocopy $root $driveSourceDir /MIR /NFL /NDL /NJH /NJS /NC /NS `
                /XD ".git" "bin" "obj" ".vs" "Release_Portable" "dist_packages" "__pycache__" `
                /XF "*.zip" "*.pdb" "*.user" "*.suo" ".gdrive_path.local" "Thumbs.db" "Desktop.ini"
            if ($LASTEXITCODE -gt 7) { throw "同步 Source 至 Google Drive 失敗 (robocopy exit=$LASTEXITCODE)" }
        }

        if (Test-Path $portableDir) {
            Write-Host "  正在鏡像同步可攜版執行檔 -> $drivePortableDir" -ForegroundColor Cyan
            $null = & robocopy $portableDir $drivePortableDir /MIR /NFL /NDL /NJH /NJS /NC /NS
            if ($LASTEXITCODE -gt 7) { throw "同步 Release_Portable 至 Google Drive 失敗 (robocopy exit=$LASTEXITCODE)" }
        }

        Copy-Item (Join-Path $root "README.md") (Join-Path $targetDrive "README.md") -Force
        if (Test-Path $portableZip) { Copy-Item $portableZip (Join-Path $targetDrive (Split-Path $portableZip -Leaf)) -Force }
        if (Test-Path $sourceZip)   { Copy-Item $sourceZip   (Join-Path $targetDrive (Split-Path $sourceZip -Leaf)) -Force }

        Write-Host "  Google Drive 同步完成！目錄：$targetDrive" -ForegroundColor Green
    } else {
        Write-Host "  已略過 Google Drive 同步。" -ForegroundColor DarkGray
    }
} else {
    Write-Host "[步驟 4/4] 已略過 Google Drive 同步 (-SkipGDrive)" -ForegroundColor DarkGray
}

Write-Host ""
Write-Host "============================================================" -ForegroundColor Green
Write-Host "   全部作業完成！（版本 v$version）" -ForegroundColor Green
Write-Host "============================================================" -ForegroundColor Green
