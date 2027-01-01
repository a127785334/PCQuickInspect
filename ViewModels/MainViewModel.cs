using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using PCQuickInspect.Models;
using PCQuickInspect.Services;

namespace PCQuickInspect.ViewModels
{
    internal sealed class MainViewModel : ObservableObject, IDisposable
    {
        private readonly HardwareMonitorService _hw = new HardwareMonitorService();
        private readonly DispatcherTimer _timer;
        private SystemCollector.MemoryRaw _memRaw;
        private bool _updating;

        private bool _isLoading = true;
        private bool _isPaused;
        private string _statusToast = "";
        private string _lastUpdated = "初始化中…";
        private bool _isAdmin;
        private bool _isPawnIoInstalled;

        public OsInfo Os { get; private set; } = new OsInfo();
        public BoardInfo Board { get; private set; } = new BoardInfo();

        private CpuVM _cpu = new CpuVM();
        public CpuVM Cpu { get => _cpu; private set => Set(ref _cpu, value); }

        private MemoryVM _memory = new MemoryVM();
        public MemoryVM Memory { get => _memory; private set => Set(ref _memory, value); }

        public ObservableCollection<GpuVM> Gpus { get; } = new ObservableCollection<GpuVM>();
        public ObservableCollection<DiskVM> Disks { get; } = new ObservableCollection<DiskVM>();
        public ObservableCollection<MonitorVM> Monitors { get; } = new ObservableCollection<MonitorVM>();
        public ObservableCollection<BatteryVM> Batteries { get; } = new ObservableCollection<BatteryVM>();
        public ObservableCollection<SecurityItem> SecurityItems { get; } = new ObservableCollection<SecurityItem>();

        public bool IsLoading { get => _isLoading; set => Set(ref _isLoading, value); }
        public bool IsPaused { get => _isPaused; set { if (Set(ref _isPaused, value)) OnPropertyChanged(nameof(MonitorStatusText)); } }
        public string MonitorStatusText => _isPaused ? "已暫停監控" : "即時監控中";
        public string StatusToast { get => _statusToast; set => Set(ref _statusToast, value); }
        public string LastUpdated { get => _lastUpdated; set => Set(ref _lastUpdated, value); }

        public bool IsAdmin { get => _isAdmin; private set { if (Set(ref _isAdmin, value)) NotifyBanner(); } }
        public bool IsPawnIoInstalled { get => _isPawnIoInstalled; private set { if (Set(ref _isPawnIoInstalled, value)) NotifyBanner(); } }
        public bool NeedAdmin => !_isAdmin;
        public bool NeedPawnIo => !_isPawnIoInstalled;
        public bool ShowNoticeBanner => !_isAdmin || !_isPawnIoInstalled;
        public string NoticeBannerText
        {
            get
            {
                if (!_isAdmin && !_isPawnIoInstalled)
                    return "目前為一般使用者權限且未安裝 PawnIO 驅動：CPU 溫度、超頻記憶體 CL 時序與完整 TPM 資訊可能受限。";
                if (!_isAdmin)
                    return "目前非系統管理員權限：部分溫度感測器、SSD SMART 與完整 TPM 詳細資訊可能需要管理員權限。";
                if (!_isPawnIoInstalled)
                    return "未偵測到 PawnIO 驅動（Win11 26H2 / HVCI 安全相容驅動）：安裝後即可讀取 CPU 封裝溫度與記憶體 SPD 精確 CL 時序。";
                return "";
            }
        }

        // 系統摘要抬頭
        public string OsBadgeText => string.IsNullOrEmpty(Os.Name) ? "掃描系統中…" : $"{Os.Name} {Os.Version}（組建 {Os.Build}）";
        public string MachineBadgeText => string.IsNullOrEmpty(Board.ChassisText) ? Os.ComputerName : $"{Os.ComputerName}  ·  {Board.ChassisText}";
        public string BoardFullName => $"{Board.BoardManufacturer} {Board.BoardProduct}".Trim();
        public string SystemModelFull
        {
            get
            {
                var s = $"{Board.SystemManufacturer} {Board.SystemModel}".Trim();
                return string.IsNullOrWhiteSpace(s) || string.Equals(s, Board.SystemManufacturer, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(Board.SystemModel)
                    ? (Board.IsLaptop ? "筆記型電腦" : "自組電腦 / OEM 桌機")
                    : s;
            }
        }
        public string BiosSummary => string.IsNullOrEmpty(Board.BiosVersion) ? "--" : $"{Board.BiosVersion}";
        public string BiosSubInfo => $"{Board.BiosVendor}  ·  {Board.BiosDate}  ·  {Board.BiosMode}".Trim(' ', '·');
        public bool HasBattery => Batteries.Count > 0;
        public bool NoBattery => Batteries.Count == 0;
        public bool HasMonitor => Monitors.Count > 0;

        // 頂部 4 張 KPI 卡片摘要
        public GpuVM PrimaryGpu => Gpus.FirstOrDefault();
        public string KpiGpuTempText => PrimaryGpu?.TempText ?? "--";
        public Level KpiGpuTempLevel => PrimaryGpu?.TempLevel ?? Level.Neutral;
        public string KpiGpuName => PrimaryGpu?.Name ?? "無獨顯/內顯";

        public string KpiDiskTempText
        {
            get
            {
                var max = Disks.Where(d => d.Temperature.HasValue).Select(d => d.Temperature.Value).DefaultIfEmpty(-1).Max();
                return max > 0 ? $"{max:0} °C" : "--";
            }
        }
        public Level KpiDiskTempLevel
        {
            get
            {
                var max = Disks.Where(d => d.Temperature.HasValue).Select(d => d.Temperature.Value).DefaultIfEmpty(-1).Max();
                return max <= 0 ? Level.Neutral : max < 55 ? Level.Good : max < 70 ? Level.Warn : Level.Bad;
            }
        }
        public string KpiDiskHealthText
        {
            get
            {
                var minH = Disks.Where(d => d.Health.HasValue).Select(d => d.Health.Value).DefaultIfEmpty(-1).Min();
                if (minH >= 0) return $"最低健康度 {minH:0}%（共 {Disks.Count} 顆）";
                return Disks.Count > 0 ? $"共 {Disks.Count} 顆磁碟 · {Disks[0].SmartStatus}" : "偵測中…";
            }
        }
        public Level KpiDiskHealthLevel
        {
            get
            {
                var minH = Disks.Where(d => d.Health.HasValue).Select(d => d.Health.Value).DefaultIfEmpty(-1).Min();
                if (minH >= 0) return minH >= 80 ? Level.Good : minH >= 50 ? Level.Warn : Level.Bad;
                return Level.Good;
            }
        }

        public MainViewModel()
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += async (s, e) => await PollSensorsAsync();
        }

        private void NotifyBanner()
        {
            OnPropertyChanged(nameof(NeedAdmin));
            OnPropertyChanged(nameof(NeedPawnIo));
            OnPropertyChanged(nameof(ShowNoticeBanner));
            OnPropertyChanged(nameof(NoticeBannerText));
        }

        public async Task InitializeAsync()
        {
            IsLoading = true;
            IsAdmin = SystemCollector.IsAdmin();
            IsPawnIoInstalled = _hw.IsPawnIoInstalled;

            var snapshot = await Task.Run(() =>
            {
                var os = SystemCollector.GetOs();
                var board = SystemCollector.GetBoard();
                var cpu = SystemCollector.GetCpu();
                var mem = SystemCollector.GetMemory();
                var gpus = SystemCollector.GetGpus();
                var disks = SystemCollector.GetDisks();
                var monitors = MonitorCollector.Collect();
                var batteries = SystemCollector.GetBatteries();
                var sec = SystemCollector.GetSecurity(cpu.Vendor);

                _hw.Open();
                _hw.UpdateSensors(cpu, mem, gpus, disks, batteries);

                return new { os, board, cpu, mem, gpus, disks, monitors, batteries, sec };
            });

            Os = snapshot.os;
            Board = snapshot.board;
            Cpu = snapshot.cpu;
            _memRaw = snapshot.mem;
            Memory = snapshot.mem.VM;

            Replace(Gpus, snapshot.gpus);
            Replace(Disks, snapshot.disks);
            Replace(Monitors, snapshot.monitors);
            Replace(Batteries, snapshot.batteries);
            Replace(SecurityItems, snapshot.sec);

            IsPawnIoInstalled = _hw.IsPawnIoInstalled;
            LastUpdated = $"更新於 {DateTime.Now:HH:mm:ss}";
            IsLoading = false;
            NotifyAllDerived();

            if (!_timer.IsEnabled && !_isPaused) _timer.Start();
        }

        public async Task PollSensorsAsync()
        {
            if (_updating || _isPaused || IsLoading) return;
            _updating = true;
            try
            {
                var gpus = Gpus.ToList();
                var disks = Disks.ToList();
                var bats = Batteries.ToList();
                await Task.Run(() => _hw.UpdateSensors(Cpu, _memRaw, gpus, disks, bats));
                LastUpdated = $"更新於 {DateTime.Now:HH:mm:ss}";
                OnPropertyChanged(nameof(KpiGpuTempText));
                OnPropertyChanged(nameof(KpiGpuTempLevel));
                OnPropertyChanged(nameof(KpiDiskTempText));
                OnPropertyChanged(nameof(KpiDiskTempLevel));
                OnPropertyChanged(nameof(KpiDiskHealthText));
                OnPropertyChanged(nameof(KpiDiskHealthLevel));
            }
            catch { }
            finally { _updating = false; }
        }

        public async Task RefreshAllAsync()
        {
            _timer.Stop();
            _hw.Dispose();
            await InitializeAsync();
            ShowToast("已重新掃描所有硬體資訊");
        }

        public void TogglePause()
        {
            IsPaused = !IsPaused;
            if (IsPaused) _timer.Stop(); else _timer.Start();
        }

        public void CopyReport()
        {
            try
            {
                string txt = BuildCurrentReport();
                Clipboard.SetText(txt);
                ShowToast("已複製完整檢測報告至剪貼簿！");
            }
            catch (Exception ex)
            {
                ShowToast("複製失敗：" + ex.Message);
            }
        }

        public void ExportReport()
        {
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "匯出電腦維修檢測報告",
                    Filter = "文字檔案 (*.txt)|*.txt",
                    FileName = $"檢測報告_{Os.ComputerName}_{DateTime.Now:yyyyMMdd_HHmm}.txt",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                };
                if (dlg.ShowDialog() == true)
                {
                    File.WriteAllText(dlg.FileName, BuildCurrentReport(), new UTF8Encoding(true));
                    ShowToast($"已匯出至 {Path.GetFileName(dlg.FileName)}");
                }
            }
            catch (Exception ex)
            {
                ShowToast("匯出失敗：" + ex.Message);
            }
        }

        private bool _saveScreenshotToDesktop = true;
        public bool SaveScreenshotToDesktop { get => _saveScreenshotToDesktop; set => Set(ref _saveScreenshotToDesktop, value); }

        private bool _showPromoQr = true;
        public bool ShowPromoQr { get => _showPromoQr; set => Set(ref _showPromoQr, value); }

        private bool _cleanScreenshotMode = true;
        public bool CleanScreenshotMode { get => _cleanScreenshotMode; set => Set(ref _cleanScreenshotMode, value); }

        private bool _isScreenshotCleanActive;
        public bool IsScreenshotCleanActive { get => _isScreenshotCleanActive; set => Set(ref _isScreenshotCleanActive, value); }

        private ImageSource _promoQrImage;
        public ImageSource PromoQrImage => _promoQrImage ?? (_promoQrImage = LoadPromoQrImage());

        private static ImageSource LoadPromoQrImage()
        {
            try
            {
                string extPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sxpc_qr.png");
                if (File.Exists(extPath))
                {
                    var extBmp = new BitmapImage();
                    extBmp.BeginInit();
                    extBmp.CacheOption = BitmapCacheOption.OnLoad;
                    extBmp.UriSource = new Uri(extPath, UriKind.Absolute);
                    extBmp.EndInit();
                    extBmp.Freeze();
                    return extBmp;
                }
            }
            catch { }

            try
            {
                var resBmp = new BitmapImage(new Uri("pack://application:,,,/Assets/sxpc_qr.png", UriKind.Absolute));
                resBmp.Freeze();
                return resBmp;
            }
            catch { return null; }
        }

        public void RestartAsAdmin()
        {
            ShowToast("請於程式圖示按右鍵選擇「以系統管理員身分執行」");
        }

        public void InstallPawnIo()
        {
            // 直接透過 winget.exe 一鍵安裝官方簽章 PawnIO 驅動（無需經過 cmd.exe，若系統無 winget 則自動開啟官網）
            try
            {
                string wingetPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", "winget.exe");
                string exe = File.Exists(wingetPath) ? wingetPath : "winget.exe";

                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "install --id namazso.PawnIO -e --accept-package-agreements --accept-source-agreements",
                    UseShellExecute = true,
                };
                Process.Start(psi);
                ShowToast("已啟動 winget 一鍵安裝 PawnIO，完成後請點「重新掃描」");
            }
            catch
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://pawnio.eu/") { UseShellExecute = true });
                    ShowToast("此系統無 winget，已開啟 PawnIO 官方下載頁面");
                }
                catch
                {
                    ShowToast("請手動前往 https://pawnio.eu/ 下載安裝 PawnIO 驅動");
                }
            }
        }

        private string BuildCurrentReport() => ReportBuilder.Build(
            Os, Board, Cpu, Memory, Gpus.ToList(), Disks.ToList(), Monitors.ToList(), Batteries.ToList(), SecurityItems.ToList());

        public void NotifyToast(string msg) => ShowToast(msg);

        private async void ShowToast(string msg)
        {
            StatusToast = msg;
            await Task.Delay(3200);
            if (StatusToast == msg) StatusToast = "";
        }

        private static void Replace<T>(ObservableCollection<T> col, IEnumerable<T> items)
        {
            col.Clear();
            foreach (var i in items) col.Add(i);
        }

        private void NotifyAllDerived()
        {
            OnPropertyChanged(nameof(Os));
            OnPropertyChanged(nameof(Board));
            OnPropertyChanged(nameof(OsBadgeText));
            OnPropertyChanged(nameof(MachineBadgeText));
            OnPropertyChanged(nameof(BoardFullName));
            OnPropertyChanged(nameof(SystemModelFull));
            OnPropertyChanged(nameof(BiosSummary));
            OnPropertyChanged(nameof(BiosSubInfo));
            OnPropertyChanged(nameof(HasBattery));
            OnPropertyChanged(nameof(NoBattery));
            OnPropertyChanged(nameof(HasMonitor));
            OnPropertyChanged(nameof(PrimaryGpu));
            OnPropertyChanged(nameof(KpiGpuTempText));
            OnPropertyChanged(nameof(KpiGpuTempLevel));
            OnPropertyChanged(nameof(KpiGpuName));
            OnPropertyChanged(nameof(KpiDiskTempText));
            OnPropertyChanged(nameof(KpiDiskTempLevel));
            OnPropertyChanged(nameof(KpiDiskHealthText));
            OnPropertyChanged(nameof(KpiDiskHealthLevel));
        }

        public void Dispose()
        {
            _timer.Stop();
            _hw.Dispose();
        }
    }
}
