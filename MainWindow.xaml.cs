using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PCQuickInspect.Controls;
using PCQuickInspect.Services;
using PCQuickInspect.ViewModels;
using Screen = System.Windows.Forms.Screen;

namespace PCQuickInspect
{
    public partial class MainWindow : Window
    {
        private const double DefaultWinWidth = 1160.0;
        private const double DefaultWinHeight = 780.0;
        private const double RefCanvasWidth = 1120.0;
        private const double Gap = 14.0;

        private readonly MainViewModel _vm = new MainViewModel();
        private List<DraggableCard> _cards;
        private int _zTop = 10;
        private bool _layoutReady;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _vm;

            _cards = new List<DraggableCard>
            {
                KpiCpu, KpiGpu, KpiRam, KpiDisk,
                CardCpu, CardMemory, CardDisk,
                CardBoard, CardSecurity, CardGpu, CardMonitor, CardBattery,
            };

            foreach (var c in _cards)
            {
                c.BringToFrontRequested += (s, e) => Panel.SetZIndex(c, ++_zTop);
                c.LayoutChanged += (s, e) => UpdateCanvasBounds();
                c.LayoutChangeCompleted += (s, e) =>
                {
                    UpdateCanvasBounds();
                    SaveCurrentLayout();
                };
            }

            // 視窗顯示前即先依目前螢幕工作區自適應大小與位置，確保小筆電高縮放也不會超過螢幕頂端
            FitWindowToWorkArea(SystemParameters.WorkArea, center: true);

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                Native.EnableDarkTitleBar(hwnd);
                ClampWindowToCurrentScreen();
            };

            DpiChanged += (s, e) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ClampWindowToCurrentScreen();
                    if (_layoutReady) { SyncViewportScale(); UpdateCanvasBounds(); }
                }), DispatcherPriority.Loaded);
            };

            Loaded += MainWindow_Loaded;
            Closed += (s, e) =>
            {
                if (_layoutReady) SaveCurrentLayout();
                _vm.Dispose();
            };
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            var saved = LayoutManager.Load();
            if (saved != null)
                RestoreWindowBounds(saved);
            else
                FitWindowToCurrentScreen(center: true);

            ClampWindowToCurrentScreen();

            await _vm.InitializeAsync();

            // 等待資料繫結完成一次排版後再量測各卡片自然高度
            await Dispatcher.InvokeAsync(() =>
            {
                ComputeCardBaselines();
                if (saved != null && saved.Cards.Count > 0)
                    ApplySavedCardLayout(saved);
                else
                    ApplyDefaultCardLayout();

                _layoutReady = true;
                SyncViewportScale();
                UpdateCanvasBounds();
            }, DispatcherPriority.Loaded);
        }

        private void ComputeCardBaselines()
        {
            double kpiW = Math.Floor((RefCanvasWidth - Gap * 3) / 4.0);
            double leftW = Math.Floor((RefCanvasWidth - Gap) * 0.53);
            double rightW = RefCanvasWidth - Gap - leftW;

            foreach (var kpi in new[] { KpiCpu, KpiGpu, KpiRam, KpiDisk })
            {
                kpi.BaseWidth = kpiW;
                kpi.BaseHeight = Math.Max(88, MeasureCardHeight(kpi, kpiW));
            }
            foreach (var c in new[] { CardCpu, CardMemory, CardDisk })
            {
                c.BaseWidth = leftW;
                c.BaseHeight = Math.Max(140, MeasureCardHeight(c, leftW));
            }
            foreach (var c in new[] { CardBoard, CardSecurity, CardGpu, CardMonitor, CardBattery })
            {
                c.BaseWidth = rightW;
                c.BaseHeight = Math.Max(120, MeasureCardHeight(c, rightW));
            }
        }

        private static double MeasureCardHeight(DraggableCard card, double width)
        {
            double oldW = card.Width, oldH = card.Height;
            card.ResetScaleForMeasure();
            card.Width = width;
            card.Height = double.NaN;
            card.Measure(new Size(width, double.PositiveInfinity));
            double h = Math.Ceiling(card.DesiredSize.Height) + 6;
            card.Width = oldW;
            card.Height = oldH;
            return h;
        }

        private void ApplyDefaultCardLayout()
        {
            double kpiW = KpiCpu.BaseWidth;
            double kpiH = new[] { KpiCpu, KpiGpu, KpiRam, KpiDisk }.Max(x => x.BaseHeight);
            var kpis = new[] { KpiCpu, KpiGpu, KpiRam, KpiDisk };
            for (int i = 0; i < kpis.Length; i++)
            {
                kpis[i].DesignLeft = i * (kpiW + Gap);
                kpis[i].DesignTop = 0;
                kpis[i].DesignWidth = kpiW;
                kpis[i].DesignHeight = kpiH;
                Panel.SetZIndex(kpis[i], i + 1);
            }

            double startY = kpiH + Gap;
            double yL = startY;
            foreach (var c in new[] { CardCpu, CardMemory, CardDisk })
            {
                c.DesignLeft = 0;
                c.DesignTop = yL;
                c.DesignWidth = c.BaseWidth;
                c.DesignHeight = c.BaseHeight;
                Panel.SetZIndex(c, 5);
                yL += c.BaseHeight + Gap;
            }

            double rightX = CardCpu.BaseWidth + Gap;
            double yR = startY;
            foreach (var c in new[] { CardBoard, CardSecurity, CardGpu, CardMonitor, CardBattery })
            {
                c.DesignLeft = rightX;
                c.DesignTop = yR;
                c.DesignWidth = c.BaseWidth;
                c.DesignHeight = c.BaseHeight;
                Panel.SetZIndex(c, 5);
                yR += c.BaseHeight + Gap;
            }
            _zTop = 10;
        }

        private void ApplySavedCardLayout(SavedLayout saved)
        {
            // 先排預設作為缺少項目的後備
            ApplyDefaultCardLayout();
            int maxZ = 10;
            foreach (var c in _cards)
            {
                if (saved.Cards.TryGetValue(c.CardId, out var r))
                {
                    c.DesignLeft = Math.Max(0, r.Left);
                    c.DesignTop = Math.Max(0, r.Top);
                    c.DesignWidth = Math.Max(150, r.Width);
                    c.DesignHeight = Math.Max(68, r.Height);
                    Panel.SetZIndex(c, r.ZIndex);
                    if (r.ZIndex > maxZ) maxZ = r.ZIndex;
                }
            }
            _zTop = maxZ;
        }

        /// <summary>取得目前視窗所在螢幕的可見工作區（已扣除工作列並正確換算 DPI）</summary>
        private Rect GetCurrentScreenWorkAreaDip()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    var scr = Screen.FromHandle(hwnd);
                    var waPx = scr.WorkingArea;
                    var dpi = VisualTreeHelper.GetDpi(this);
                    double sx = Math.Max(0.5, dpi.DpiScaleX);
                    double sy = Math.Max(0.5, dpi.DpiScaleY);
                    return new Rect(waPx.Left / sx, waPx.Top / sy, waPx.Width / sx, waPx.Height / sy);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        /// <summary>依指定螢幕工作區自動調整視窗尺寸與置中，保證不會超過四邊與頂端標題列</summary>
        private void FitWindowToWorkArea(Rect wa, bool center)
        {
            if (wa.Width <= 100 || wa.Height <= 100) return;
            MinWidth = Math.Min(640, wa.Width * 0.85);
            MinHeight = Math.Min(400, wa.Height * 0.80);

            double maxW = Math.Floor(wa.Width * 0.95);
            double maxH = Math.Floor(wa.Height * 0.92);

            Width = Math.Max(MinWidth, Math.Min(DefaultWinWidth, maxW));
            Height = Math.Max(MinHeight, Math.Min(DefaultWinHeight, maxH));

            if (center)
            {
                Left = Math.Round(wa.Left + Math.Max(0, (wa.Width - Width) / 2.0));
                Top = Math.Round(wa.Top + Math.Max(0, (wa.Height - Height) / 2.0));
            }
            ClampToRect(wa);
        }

        private void FitWindowToCurrentScreen(bool center)
            => FitWindowToWorkArea(GetCurrentScreenWorkAreaDip(), center);

        /// <summary>硬性確保視窗頂端與尺寸永遠不超出目前螢幕可見工作區（特別防小筆電高 DPI 裁切標題列）</summary>
        private void ClampWindowToCurrentScreen()
        {
            if (WindowState == WindowState.Maximized) return;
            ClampToRect(GetCurrentScreenWorkAreaDip());
        }

        private void ClampToRect(Rect wa)
        {
            if (wa.Width <= 100 || wa.Height <= 100) return;
            MinWidth = Math.Min(640, wa.Width * 0.85);
            MinHeight = Math.Min(400, wa.Height * 0.80);

            if (Width > wa.Width) Width = Math.Floor(wa.Width);
            if (Height > wa.Height) Height = Math.Floor(wa.Height);

            if (Left + Width > wa.Right) Left = Math.Floor(wa.Right - Width);
            if (Top + Height > wa.Bottom) Top = Math.Floor(wa.Bottom - Height);
            if (Left < wa.Left) Left = Math.Ceiling(wa.Left);
            if (Top < wa.Top) Top = Math.Ceiling(wa.Top);
        }

        private void RestoreWindowBounds(SavedLayout saved)
        {
            try
            {
                var wa = GetCurrentScreenWorkAreaDip();
                MinWidth = Math.Min(640, wa.Width * 0.85);
                MinHeight = Math.Min(400, wa.Height * 0.80);

                if (saved.WindowWidth.HasValue && saved.WindowHeight.HasValue)
                {
                    Width = Math.Max(MinWidth, Math.Min(wa.Width, saved.WindowWidth.Value));
                    Height = Math.Max(MinHeight, Math.Min(wa.Height, saved.WindowHeight.Value));
                }
                if (saved.WindowLeft.HasValue && saved.WindowTop.HasValue)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = saved.WindowLeft.Value;
                    Top = saved.WindowTop.Value;
                }
                ClampToRect(wa);
                if (saved.IsMaximized) WindowState = WindowState.Maximized;
            }
            catch { }
        }

        private void SaveCurrentLayout()
        {
            var layout = new SavedLayout
            {
                IsMaximized = WindowState == WindowState.Maximized,
                WindowLeft = WindowState == WindowState.Normal ? Left : RestoreBounds.Left,
                WindowTop = WindowState == WindowState.Normal ? Top : RestoreBounds.Top,
                WindowWidth = WindowState == WindowState.Normal ? Width : RestoreBounds.Width,
                WindowHeight = WindowState == WindowState.Normal ? Height : RestoreBounds.Height,
            };
            foreach (var c in _cards)
            {
                layout.Cards[c.CardId] = new CardRect
                {
                    Left = c.DesignLeft,
                    Top = c.DesignTop,
                    Width = c.DesignWidth,
                    Height = c.DesignHeight,
                    ZIndex = Panel.GetZIndex(c),
                };
            }
            LayoutManager.Save(layout);
        }

        private void MainScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!_layoutReady) return;
            SyncViewportScale();
            UpdateCanvasBounds();
        }

        private void SyncViewportScale()
        {
            double avail = MainScroll.ViewportWidth > 100
                ? MainScroll.ViewportWidth - 40
                : Math.Max(580, ActualWidth - 56);
            double scale = Math.Max(0.55, Math.Min(1.75, avail / RefCanvasWidth));

            foreach (var c in _cards)
            {
                c.ViewportScale = scale;
                c.ApplyVisualGeometry();
            }
        }

        private void UpdateCanvasBounds()
        {
            if (_cards == null || _cards.Count == 0) return;
            double maxR = 0, maxB = 0;
            foreach (var c in _cards)
            {
                double r = Canvas.GetLeft(c) + c.Width;
                double b = Canvas.GetTop(c) + c.Height;
                if (r > maxR) maxR = r;
                if (b > maxB) maxB = b;
            }
            DashboardCanvas.Width = Math.Ceiling(maxR);
            DashboardCanvas.Height = Math.Ceiling(maxB + 8);
        }

        private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await _vm.RefreshAllAsync();
            await Dispatcher.InvokeAsync(() =>
            {
                ComputeCardBaselines();
                SyncViewportScale();
                UpdateCanvasBounds();
            }, DispatcherPriority.Loaded);
        }

        private void BtnTogglePause_Click(object sender, RoutedEventArgs e) => _vm.TogglePause();
        private void BtnCopy_Click(object sender, RoutedEventArgs e) => _vm.CopyReport();
        private void BtnExport_Click(object sender, RoutedEventArgs e) => _vm.ExportReport();
        private void BtnElevate_Click(object sender, RoutedEventArgs e) => _vm.RestartAsAdmin();
        private void BtnInstallPawnIo_Click(object sender, RoutedEventArgs e) => _vm.InstallPawnIo();

        private void BtnScreenshot_Click(object sender, RoutedEventArgs e)
            => RunCaptureFullDashboard();

        private void BtnScreenshotMenu_Click(object sender, RoutedEventArgs e)
        {
            if (ScreenshotSplitHost.ContextMenu == null) return;
            ScreenshotSplitHost.ContextMenu.DataContext = _vm;
            ScreenshotSplitHost.ContextMenu.PlacementTarget = ScreenshotSplitHost;
            ScreenshotSplitHost.ContextMenu.Placement = PlacementMode.Bottom;
            ScreenshotSplitHost.ContextMenu.IsOpen = true;
        }

        private void MenuCapFullDashboard_Click(object sender, RoutedEventArgs e)
            => RunCaptureFullDashboard();

        private async void MenuCapRegion_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await Task.Delay(200);
                var res = ScreenshotHelper.CaptureCustomRegion(_vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("自訂區域截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("自訂區域截圖失敗：" + ex.Message); }
        }

        private async void MenuCapWindow_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await Task.Delay(180);
                var res = ScreenshotHelper.CaptureCurrentWindow(this, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("目前視窗截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("視窗截圖失敗：" + ex.Message); }
        }

        private async void MenuCapFullScreen_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await Task.Delay(220);
                var res = ScreenshotHelper.CaptureFullScreen(this, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("全螢幕截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("全螢幕截圖失敗：" + ex.Message); }
        }

        private void RunCaptureFullDashboard()
        {
            try
            {
                UpdateCanvasBounds();
                DashboardCanvas.UpdateLayout();
                var res = ScreenshotHelper.CaptureFullDashboard(HeaderBar, DashboardCanvas, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("完整畫面截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("截圖失敗：" + ex.Message); }
        }

        private void ReportCaptureResult(string label, CaptureResult res)
        {
            if (res == null || res.Cancelled)
            {
                _vm.NotifyToast("已取消截圖");
                return;
            }
            if (!string.IsNullOrEmpty(res.SavedPath))
                _vm.NotifyToast($"{label}完成 ({res.PixelWidth}×{res.PixelHeight})！已複製到剪貼簿並存至桌面：{Path.GetFileName(res.SavedPath)}");
            else
                _vm.NotifyToast($"{label}完成 ({res.PixelWidth}×{res.PixelHeight})！已複製到剪貼簿");
        }

        private void BtnResetLayout_Click(object sender, RoutedEventArgs e)
        {
            LayoutManager.Clear();

            // 恢復視窗原始大小並依目前螢幕工作區自適應置中（保證不超出小螢幕頂端）
            WindowState = WindowState.Normal;
            FitWindowToCurrentScreen(center: true);

            // 重新量測並恢復所有 12 個框框原始位置與大小
            ComputeCardBaselines();
            ApplyDefaultCardLayout();
            SyncViewportScale();
            UpdateCanvasBounds();
            MainScroll.ScrollToTop();
            MainScroll.ScrollToLeftEnd();

            _vm.NotifyToast("已恢復視窗與所有框框的原始位置及大小！");
        }
    }
}
