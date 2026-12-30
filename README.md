# 電腦維修快檢 PC QuickInspect

專為電腦維修人員打造的 Windows 10 / Windows 11 (含 26H2) 繁體中文硬體檢測與即時監控工具。

## 在家與公司同步開發 / Debug 方式

### 方式 A：透過 Google Drive 同步（最簡單）
1. 在家與公司電腦都安裝 **Google Drive 電腦版（Google Drive for Desktop）**，登入同一個 Google 帳號。
2. 直接開啟雲端硬碟裡的 `PCQuickInspect_電腦維修快檢\Source` 資料夾作為工作區（Workspace）。
3. 修改完程式碼後，雙擊根目錄的 `Build_Release.bat`：
   - 若該台電腦沒有安裝 Visual Studio 或 .NET SDK，腳本會**自動下載免安裝版 .NET 8 SDK** 到本機使用者目錄並完成編譯。
   - 自動輸出乾淨的防誤報可攜版到 `Release_Portable\`（包含 `.exe`、`.exe.config` 與 `libs\`）。
4. 修改存檔後 Google Drive 會自動同步到另一台電腦。

### 方式 B：透過 GitHub 私有倉庫（專業版本控管，多人／雙機不會衝突）
若希望有完整版本歷史、分支與防衝突合併，建議搭配 Git + GitHub 私有倉庫：
```bash
git init
git add .
git commit -m "Initial commit: PC QuickInspect v1.2.1"
git branch -M main
git remote add origin https://github.com/<您的帳號>/PCQuickInspect.git
git push -u origin main
```
之後在家／公司只要執行 `git pull` 抓最新程式碼，改完執行 `git push` 即可。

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
