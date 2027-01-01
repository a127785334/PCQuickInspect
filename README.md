# SXPC-電腦硬體狀態監控 SXPC-PC QuickInspect

專為電腦維修與二手主機／筆電賣場打造的 Windows 10 / Windows 11 (含 26H2) 繁體中文硬體檢測、賣場自動排版與即時監控工具。

## 同步備份架構（GitHub + Google Drive 雙向方便更新）

本專案同時維護於 **GitHub 私有倉庫**（完整版本控管＋雲端自動編譯）與 **Google Drive 雲端資料夾**（`PCQuickInspect_電腦維修快檢`，含可直接執行的可攜版與完整程式碼）：

```text
PCQuickInspect_電腦維修快檢/
├── Release_Portable/                     ← 免解壓、可直接複製到隨身碟或雙擊執行的最新版本
│   ├── SXPC-電腦硬體狀態監控.exe
│   ├── SXPC-電腦硬體狀態監控.exe.config
│   ├── 使用說明.txt
│   └── libs/                             ← 相依 DLL
├── Source/                               ← 最新完整程式碼（對應 GitHub main）
├── PCQuickInspect_Portable_v1.3.0.zip    ← 可攜版壓縮檔（方便網頁單鍵下載）
├── PCQuickInspect_Source_v1.3.0.zip      ← 原始碼壓縮檔快照
└── README.md
```

## 之後修改與同步更新方式

### 方式一：Windows 一鍵編譯＋同時同步 GitHub 與 Google Drive（最推薦）
1. 在家或公司電腦先 `git clone https://github.com/a127785334/PCQuickInspect.git`（並安裝 **Google Drive 電腦版**）。
2. 修改程式碼前先 `git pull` 取得最新版本。
3. 修改完成後，直接雙擊根目錄的 **`Sync_All.bat`**（或執行 `.\sync.ps1`）：
   - 自動呼叫 `build.ps1` 編譯 Release 執行檔並打包 `Release_Portable\`（沒裝 .NET 8 SDK 也會自動下載免安裝版）。
   - 自動產生最新的 `PCQuickInspect_Portable_v<版本>.zip` 與 `PCQuickInspect_Source_v<版本>.zip`。
   - 自動 `git commit` 並推送到 **GitHub**（觸發 GitHub Actions 雲端建置）。
   - 自動偵測本機 Google Drive 掛載路徑，將 `Source\`、`Release_Portable\`、`README.md` 與兩份 `.zip` 鏡像同步到 **`PCQuickInspect_電腦維修快檢`**。
4. 若有升級 `PCQuickInspect.csproj` 的 `<Version>` 並要順便發布 GitHub Release，執行：
   ```powershell
   .\sync.ps1 -CommitMessage "feat: 升級至 v1.2.2" -TagRelease
   ```
   推送 `v1.2.2` 標籤後，GitHub Actions 會自動編譯並上架至 GitHub Releases。

### 方式二：只用 Google Drive 電腦版同步開發（免設定 Git）
1. 在家與公司電腦安裝 **Google Drive 電腦版（Google Drive for Desktop）**，登入同一個 Google 帳號。
2. 直接開啟雲端硬碟裡的 `PCQuickInspect_電腦維修快檢\Source` 資料夾修改程式碼。
3. 修改完成後雙擊 `Build_Release.bat` 或 `Sync_All.bat -SkipGitHub`，即可更新 `Release_Portable\` 與壓縮檔並由 Google Drive 自動同步。

### 方式三：透過 Antigravity / 指令列同步至 Google Drive
在已登入 `gdrive` CLI 與 `gh` CLI 的環境（例如 Antigravity 專案對話）中，直接執行：
```bash
python3 scripts/sync_gdrive.py --from-github-release
```
即可自動抓取 GitHub Release 最新可攜版執行檔，連同本機程式碼、展開資料夾與壓縮檔一併原地更新至 Google Drive（保留原本的分享連結與檔案 ID）。

## 專案結構
- `MainWindow.xaml` / `MainWindow.xaml.cs`：主儀表板、12 張可拖曳自動縮放卡片、截圖下拉選單、小螢幕自適應
- `Controls/DraggableCard.cs`：卡片拖曳移動與內容自動縮放元件
- `Controls/RegionCaptureWindow.cs`：全螢幕半透明自訂區域框選截圖視窗
- `Services/SystemCollector.cs`：CPU、記憶體通道、GPU 驅動、磁碟、BIOS、安全開機 / TPM / 虛擬化、電池偵測
- `Services/HardwareMonitorService.cs`：LibreHardwareMonitorLib 0.9.6 (PawnIO) 即時溫度、健康度與感測器整合
- `Services/SpdReader.cs`：DDR4 / DDR5 SMBus SPD（JEDEC / XMP / EXPO）CL 時序解析
- `Services/MonitorCollector.cs`：螢幕 / 筆電面板 EDID 型號與規格解析
- `Services/ScreenshotHelper.cs`：四種截圖模式（完整長圖 / 自訂區域 / 目前視窗 / 全螢幕）
- `Services/LayoutManager.cs`：視窗與卡片自訂排版記憶
- `Build_Release.bat` / `build.ps1`：一鍵自動建置與打包腳本
- `Sync_All.bat` / `sync.ps1`：Windows 一鍵建置＋同步 GitHub 與 Google Drive 腳本
- `scripts/sync_gdrive.py`：跨平台 / Antigravity 同步程式碼與執行檔至 Google Drive 腳本
- `.github/workflows/build.yml`：GitHub Actions Windows 雲端自動編譯與 Tag 自動發布 Release
