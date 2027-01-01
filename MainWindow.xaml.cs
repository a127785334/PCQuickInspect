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
        private const double DefaultWinWidth = 1280.0;
        private const double DefaultWinHeight = 800.0;
        private const double RefCanvasWidth = 1120.0;
        private const double Gap = 14.0;

        private readonly MainViewModel _vm = new MainViewModel();
        private List<DraggableCard> _kpiCards;
        private List<DraggableCard> _detailCards;
        private List<DraggableCard> _cards;
        private Dictionary<string, DraggableCard> _cardById;
        private Dictionary<string, MenuItem> _cardToggleMenus;
        private static readonly Dictionary<string, string> CardDisplayNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CardCpu"]      = "處理器 CPU",
            ["CardMemory"]   = "記憶體 RAM",
            ["CardDisk"]     = "儲存裝置 SSD / 硬碟",
            ["CardBoard"]    = "主機板與 BIOS 版本",
            ["CardSecurity"] = "安全與模擬器虛擬化狀態",
            ["CardGpu"]      = "顯示卡與驅動程式",
            ["CardMonitor"]  = "螢幕 / 筆電面板資訊",
            ["CardBattery"]  = "筆電電池與耗損狀態",
        };

        private int _zTop = 10;
        private bool _layoutReady;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = _vm;

            _kpiCards = new List<DraggableCard> { KpiCpu, KpiGpu, KpiRam, KpiDisk };
            _detailCards = new List<DraggableCard>
            {
                CardCpu, CardMemory, CardDisk,
                CardBoard, CardSecurity, CardGpu, CardMonitor, CardBattery,
            };
            _cards = _kpiCards.Concat(_detailCards).ToList();
            _cardById = _cards.ToDictionary(c => c.CardId, StringComparer.OrdinalIgnoreCase);

            _cardToggleMenus = new Dictionary<string, MenuItem>(StringComparer.OrdinalIgnoreCase)
            {
                ["CardCpu"]      = ToggleCardCpu,
                ["CardMemory"]   = ToggleCardMemory,
                ["CardDisk"]     = ToggleCardDisk,
                ["CardBoard"]    = ToggleCardBoard,
                ["CardSecurity"] = ToggleCardSecurity,
                ["CardGpu"]      = ToggleCardGpu,
                ["CardMonitor"]  = ToggleCardMonitor,
                ["CardBattery"]  = ToggleCardBattery,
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
            {
                RestoreWindowBounds(saved);
                if (saved.ShowPromoQr.HasValue) _vm.ShowPromoQr = saved.ShowPromoQr.Value;
                if (saved.CleanScreenshotMode.HasValue) _vm.CleanScreenshotMode = saved.CleanScreenshotMode.Value;
            }
            else
            {
                FitWindowToCurrentScreen(center: true);
            }

            ClampWindowToCurrentScreen();

            await _vm.InitializeAsync();

            // 等待資料繫結完成一次排版後再量測各卡片自然高度
            await Dispatcher.InvokeAsync(() =>
            {
                ComputeCardBaselines();
                if (saved != null && (saved.Cards.Count > 0 || saved.HiddenCards.Count > 0))
                    ApplySavedCardLayout(saved);
                else
                    ApplyDefaultCardLayout();

                SyncCardToggleMenuChecks();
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

            foreach (var kpi in _kpiCards)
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
            var oldVis = card.Visibility;
            double oldW = card.Width, oldH = card.Height;
            if (oldVis == Visibility.Collapsed) card.Visibility = Visibility.Hidden;
            card.ResetScaleForMeasure();
            card.Width = width;
            card.Height = double.NaN;
            card.Measure(new Size(width, double.PositiveInfinity));
            double h = Math.Ceiling(card.DesiredSize.Height) + 6;
            card.Width = oldW;
            card.Height = oldH;
            card.Visibility = oldVis;
            return h;
        }

        private void ApplyDefaultCardLayout()
        {
            foreach (var c in _cards) c.Visibility = Visibility.Visible;

            double kpiW = KpiCpu.BaseWidth;
            double kpiH = _kpiCards.Max(x => x.BaseHeight);
            for (int i = 0; i < _kpiCards.Count; i++)
            {
                _kpiCards[i].DesignLeft = i * (kpiW + Gap);
                _kpiCards[i].DesignTop = 0;
                _kpiCards[i].DesignWidth = kpiW;
                _kpiCards[i].DesignHeight = kpiH;
                Panel.SetZIndex(_kpiCards[i], i + 1);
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
            foreach (var c in _detailCards)
            {
                c.Visibility = saved.HiddenCards.Contains(c.CardId) ? Visibility.Collapsed : Visibility.Visible;
            }
            _zTop = maxZ;
        }

        // ==================== 卡片顯示／關閉與 QR 開關 ====================

        private void SyncCardToggleMenuChecks()
        {
            foreach (var kv in _cardToggleMenus)
            {
                if (_cardById.TryGetValue(kv.Key, out var card))
                    kv.Value.IsChecked = card.Visibility == Visibility.Visible;
            }
        }

        private void SetDetailCardsVisibility(IEnumerable<string> hiddenIds)
        {
            var hideSet = new HashSet<string>(hiddenIds ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var c in _kpiCards) c.Visibility = Visibility.Visible;
            foreach (var c in _detailCards)
                c.Visibility = hideSet.Contains(c.CardId) ? Visibility.Collapsed : Visibility.Visible;
            SyncCardToggleMenuChecks();
        }

        private void BtnCloseCard_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            string cardId = (sender as FrameworkElement)?.Tag as string;
            if (string.IsNullOrEmpty(cardId) || !_cardById.TryGetValue(cardId, out var card)) return;
            if (_kpiCards.Contains(card)) return; // 頂部 4 張 KPI 小卡必定顯示

            card.Visibility = Visibility.Collapsed;
            SyncCardToggleMenuChecks();
            UpdateCanvasBounds();
            SaveCurrentLayout();

            string name = CardDisplayNames.TryGetValue(cardId, out var n) ? n : cardId;
            _vm.NotifyToast($"已關閉「{name}」（可由「自動排版 ▾ → 顯示 / 隱藏方塊」重新開啟）");
        }

        private void MenuToggleCard_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is MenuItem mi)) return;
            string cardId = mi.Tag as string;
            if (string.IsNullOrEmpty(cardId) || !_cardById.TryGetValue(cardId, out var card)) return;

            card.Visibility = mi.IsChecked ? Visibility.Visible : Visibility.Collapsed;
            if (card.Visibility == Visibility.Visible)
            {
                if (card.DesignWidth < 150) card.DesignWidth = card.BaseWidth;
                if (card.DesignHeight < 68) card.DesignHeight = card.BaseHeight;
            }
            SyncViewportScale();
            UpdateCanvasBounds();
            SaveCurrentLayout();
        }

        private void MenuShowAllCards_Click(object sender, RoutedEventArgs e)
        {
            foreach (var c in _cards) c.Visibility = Visibility.Visible;
            SyncCardToggleMenuChecks();
            SyncViewportScale();
            UpdateCanvasBounds();
            SaveCurrentLayout();
            _vm.NotifyToast("已顯示全部 12 張硬體方塊");
        }

        private void BtnHidePromoQr_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            _vm.ShowPromoQr = false;
            SaveCurrentLayout();
            _vm.NotifyToast("已隱藏 QR Code 與 @SXPC（防蝦皮導外違規；可於「自動排版 ▾」或「截圖 ▾」重新開啟）");
        }

        private void MenuPromoQrChanged_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentLayout();
            _vm.NotifyToast(_vm.ShowPromoQr
                ? "已開啟顯示 QR Code 與 @SXPC（官方 LINE 諮詢）"
                : "已隱藏 QR Code 與 @SXPC（適合蝦皮賣場防導外違規）");
        }

        private void MenuCleanShotChanged_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentLayout();
            _vm.NotifyToast(_vm.CleanScreenshotMode
                ? "已開啟截圖淨化模式（截圖時自動隱藏按鈕、× 與縮放線）"
                : "已關閉截圖淨化模式（截圖將保留介面按鈕）");
        }

        // ==================== 自動排版分割按鈕與 6 種排版演算法 ====================

        private void GetDesignViewport(out double designW, out double designH, out double scale)
        {
            double availW = MainScroll.ViewportWidth > 100
                ? MainScroll.ViewportWidth - 40
                : Math.Max(580, ActualWidth - 56);
            double headerH = HeaderBar.ActualHeight > 20 ? HeaderBar.ActualHeight : 82;
            double availH = MainScroll.ViewportHeight > 100
                ? MainScroll.ViewportHeight - 40
                : Math.Max(320, ActualHeight - headerH - 64);

            scale = Math.Max(0.55, Math.Min(1.75, availW / RefCanvasWidth));
            designW = Math.Max(520, availW / scale);
            designH = Math.Max(300, availH / scale);
        }

        private void FinishLayoutApply(string toastMessage)
        {
            SyncCardToggleMenuChecks();
            SyncViewportScale();
            UpdateCanvasBounds();
            MainScroll.ScrollToTop();
            MainScroll.ScrollToLeftEnd();
            SaveCurrentLayout();
            if (!string.IsNullOrEmpty(toastMessage))
                _vm.NotifyToast(toastMessage);
        }

        /// <summary>主按鈕預設動作：方案 2（依目前視窗大小自動鋪滿）</summary>
        private void BtnAutoLayout_Click(object sender, RoutedEventArgs e)
            => ApplyLayoutFitViewport();

        private void BtnAutoLayoutMenu_Click(object sender, RoutedEventArgs e)
        {
            if (AutoLayoutSplitHost.ContextMenu == null) return;
            SyncCardToggleMenuChecks();
            AutoLayoutSplitHost.ContextMenu.DataContext = _vm;
            AutoLayoutSplitHost.ContextMenu.PlacementTarget = AutoLayoutSplitHost;
            AutoLayoutSplitHost.ContextMenu.Placement = PlacementMode.Bottom;
            AutoLayoutSplitHost.ContextMenu.IsOpen = true;
        }

        private void MenuLayoutSmart_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.Board.IsLaptop || _vm.HasBattery)
                ApplyLayoutLaptopSale("智慧偵測為「筆電」：已套用二手筆電精選賣場排版");
            else
                ApplyLayoutDesktopSale("智慧偵測為「桌機」：已套用二手桌機精簡賣場排版（已隱藏電池、螢幕、安全虛擬化）");
        }

        private void MenuLayoutPackCustom_Click(object sender, RoutedEventArgs e) => ApplyLayoutPackCustomSize();
        private void MenuLayoutFitViewport_Click(object sender, RoutedEventArgs e) => ApplyLayoutFitViewport();
        private void MenuLayoutDesktopSale_Click(object sender, RoutedEventArgs e) => ApplyLayoutDesktopSale();
        private void MenuLayoutLaptopSale_Click(object sender, RoutedEventArgs e) => ApplyLayoutLaptopSale();
        private void MenuLayoutShopeeSquare_Click(object sender, RoutedEventArgs e) => ApplyLayoutShopeeSquare();
        private void MenuLayoutWideThreeCol_Click(object sender, RoutedEventArgs e) => ApplyLayoutWideThreeCol();

        /// <summary>方案 1：保留各卡片目前自訂寬高，使用 2D Skyline 填縫演算法緊密排滿目前視窗寬度</summary>
        private void ApplyLayoutPackCustomSize()
        {
            GetDesignViewport(out double designW, out _, out _);

            var visibleCards = _kpiCards
                .Concat(_detailCards
                    .Where(c => c.Visibility == Visibility.Visible)
                    .OrderBy(c => Math.Round(c.DesignTop / 40.0))
                    .ThenBy(c => c.DesignLeft))
                .ToList();

            var placed = new List<Rect>();
            int z = 1;

            foreach (var c in visibleCards)
            {
                double w = Math.Min(designW, Math.Max(150, c.DesignWidth));
                double h = Math.Max(68, c.DesignHeight);

                var candX = new SortedSet<double> { 0 };
                var candY = new SortedSet<double> { 0 };
                foreach (var r in placed)
                {
                    if (r.Right + Gap + w <= designW + 1.0)
                        candX.Add(Math.Round(r.Right + Gap));
                    candY.Add(Math.Round(r.Bottom + Gap));
                }

                double bestX = 0;
                double bestY = placed.Count > 0 ? Math.Round(placed.Max(r => r.Bottom) + Gap) : 0;
                bool found = false;

                foreach (double y in candY)
                {
                    foreach (double x in candX)
                    {
                        if (x + w > designW + 1.0) continue;
                        var candidate = new Rect(x, y, w, h);
                        if (!IntersectsAnyWithGap(candidate, placed, Gap - 0.5))
                        {
                            bestX = x;
                            bestY = y;
                            found = true;
                            break;
                        }
                    }
                    if (found) break;
                }

                c.DesignLeft = bestX;
                c.DesignTop = bestY;
                c.DesignWidth = w;
                c.DesignHeight = h;
                Panel.SetZIndex(c, z++);
                placed.Add(new Rect(bestX, bestY, w, h));
            }
            _zTop = Math.Max(10, z + 2);

            FinishLayoutApply("方案 1：已保留自訂方塊大小並智慧鋪滿目前視窗");
        }

        private static bool IntersectsAnyWithGap(Rect cand, List<Rect> placed, double minGap)
        {
            foreach (var r in placed)
            {
                if (cand.Left < r.Right + minGap &&
                    cand.Right + minGap > r.Left &&
                    cand.Top < r.Bottom + minGap &&
                    cand.Bottom + minGap > r.Top)
                    return true;
            }
            return false;
        }

        /// <summary>方案 2（預設）：依目前視窗寬高自動計算最適欄數與卡片尺寸，所有可見方塊免捲動鋪滿一頁</summary>
        private void ApplyLayoutFitViewport(List<DraggableCard> customOrder = null, string toast = null)
        {
            GetDesignViewport(out double designW, out double designH, out _);

            // 頂部 4 張 KPI 小卡等寬鋪滿
            double kpiW = Math.Floor((designW - Gap * 3) / 4.0);
            double kpiNaturalH = _kpiCards.Max(k => k.BaseHeight);
            double kpiH = Math.Round(Math.Max(66, Math.Min(kpiNaturalH, designH * 0.16)));

            for (int i = 0; i < _kpiCards.Count; i++)
            {
                var k = _kpiCards[i];
                k.Visibility = Visibility.Visible;
                k.DesignLeft = i * (kpiW + Gap);
                k.DesignTop = 0;
                k.DesignWidth = (i == _kpiCards.Count - 1) ? (designW - i * (kpiW + Gap)) : kpiW;
                k.DesignHeight = kpiH;
                Panel.SetZIndex(k, i + 1);
            }

            var visDetails = (customOrder ?? _detailCards)
                .Where(c => c.Visibility == Visibility.Visible)
                .ToList();

            if (visDetails.Count > 0)
            {
                double startY = kpiH + Gap;
                double remH = Math.Max(220, designH - startY - 4);
                int maxCols = Math.Min(4, visDetails.Count);
                int bestCols = Math.Min(2, maxCols);
                double bestScore = double.NegativeInfinity;
                List<List<DraggableCard>> bestAssign = null;

                for (int cols = 1; cols <= maxCols; cols++)
                {
                    if (cols == 1 && maxCols > 1 && designW > 680) continue;
                    double colW = (designW - Gap * (cols - 1)) / cols;
                    if (colW < 230 && cols > 1) continue;

                    var assign = AssignBalancedColumns(visDetails, cols);
                    double minScale = double.MaxValue;
                    double sumScale = 0;
                    int count = 0;

                    for (int j = 0; j < cols; j++)
                    {
                        var colList = assign[j];
                        if (colList.Count == 0) continue;
                        double availColH = Math.Max(80, remH - Gap * (colList.Count - 1));
                        double totalBaseH = colList.Sum(c => Math.Max(100, c.BaseHeight));
                        foreach (var c in colList)
                        {
                            double h = availColH * (Math.Max(100, c.BaseHeight) / totalBaseH);
                            double sc = Math.Min(colW / Math.Max(1, c.BaseWidth), h / Math.Max(1, c.BaseHeight));
                            if (sc < minScale) minScale = sc;
                            sumScale += sc;
                            count++;
                        }
                    }

                    double avgScale = count > 0 ? sumScale / count : 0;
                    double score = minScale * 0.78 + avgScale * 0.22;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestCols = cols;
                        bestAssign = assign;
                    }
                }

                if (bestAssign == null)
                {
                    bestCols = Math.Min(2, visDetails.Count);
                    bestAssign = AssignBalancedColumns(visDetails, bestCols);
                }

                double finalColW = Math.Floor((designW - Gap * (bestCols - 1)) / bestCols);
                int z = 5;
                for (int j = 0; j < bestCols; j++)
                {
                    var colList = bestAssign[j];
                    if (colList.Count == 0) continue;
                    double x = j * (finalColW + Gap);
                    double colActualW = (j == bestCols - 1) ? (designW - x) : finalColW;
                    double availColH = Math.Max(80, remH - Gap * (colList.Count - 1));
                    double totalBaseH = colList.Sum(c => Math.Max(100, c.BaseHeight));
                    double y = startY;

                    for (int idx = 0; idx < colList.Count; idx++)
                    {
                        var c = colList[idx];
                        double h = (idx == colList.Count - 1)
                            ? Math.Max(68, (startY + remH) - y)
                            : Math.Max(68, Math.Round(availColH * (Math.Max(100, c.BaseHeight) / totalBaseH)));

                        c.DesignLeft = x;
                        c.DesignTop = y;
                        c.DesignWidth = colActualW;
                        c.DesignHeight = h;
                        Panel.SetZIndex(c, z++);
                        y += h + Gap;
                    }
                }
                _zTop = Math.Max(10, z + 2);
            }

            FinishLayoutApply(toast ?? "方案 2：已依目前視窗大小自動鋪滿一頁（免捲動）");
        }

        /// <summary>方案 3：賣場模式 — 二手桌機精簡（隱藏電池、螢幕、安全虛擬化）</summary>
        private void ApplyLayoutDesktopSale(string toast = null)
        {
            SetDetailCardsVisibility(new[] { "CardBattery", "CardMonitor", "CardSecurity" });
            var order = new List<DraggableCard> { CardCpu, CardGpu, CardMemory, CardDisk, CardBoard };
            ApplyLayoutFitViewport(order, toast ?? "方案 3：已套用「二手桌機精簡」模式（隱藏電池、螢幕、安全虛擬化）");
        }

        /// <summary>方案 4：賣場模式 — 二手筆電精選（強調電池健康度＋螢幕面板，隱藏安全虛擬化）</summary>
        private void ApplyLayoutLaptopSale(string toast = null)
        {
            SetDetailCardsVisibility(new[] { "CardSecurity" });
            var order = new List<DraggableCard> { CardCpu, CardBattery, CardMemory, CardMonitor, CardDisk, CardGpu, CardBoard };
            ApplyLayoutFitViewport(order, toast ?? "方案 4：已套用「二手筆電精選」模式（強調電池健康度與面板，隱藏安全虛擬化）");
        }

        /// <summary>方案 5：賣場比例 — 蝦皮方圖 (1:1 / 4:3)，固定 2 欄緊湊比例並自動關閉 QR/@SXPC 防導外違規</summary>
        private void ApplyLayoutShopeeSquare()
        {
            _vm.ShowPromoQr = false;

            const double targetW = RefCanvasWidth; // 1120 基準寬度，產出約 1:1~4:3 清晰方圖
            PlaceKpiRow(targetW, out double startY);

            var visDetails = _detailCards.Where(c => c.Visibility == Visibility.Visible).ToList();
            if (visDetails.Count > 0)
            {
                int cols = Math.Min(2, visDetails.Count);
                PlaceNaturalMasonry(visDetails, cols, targetW, startY);
            }

            FinishLayoutApply("方案 5：已套用「蝦皮方圖」排版，並自動隱藏 QR Code / @SXPC 防導外違規（按「截圖」即可產出完整方圖）");
        }

        /// <summary>方案 6：賣場比例 — 寬版三欄總覽 (16:9)，適合 FB 社團 / LINE 傳圖</summary>
        private void ApplyLayoutWideThreeCol()
        {
            GetDesignViewport(out double designW, out _, out _);
            double targetW = Math.Max(designW, 1380.0);
            PlaceKpiRow(targetW, out double startY);

            var visDetails = _detailCards.Where(c => c.Visibility == Visibility.Visible).ToList();
            if (visDetails.Count > 0)
            {
                int cols = Math.Min(3, visDetails.Count);
                PlaceNaturalMasonry(visDetails, cols, targetW, startY);
            }

            FinishLayoutApply("方案 6：已套用「寬版三欄總覽 (16:9)」排版（按「截圖」可輸出完整三欄橫圖）");
        }

        private void PlaceKpiRow(double totalW, out double nextY)
        {
            double kpiW = Math.Floor((totalW - Gap * 3) / 4.0);
            double kpiH = _kpiCards.Max(x => x.BaseHeight);
            for (int i = 0; i < _kpiCards.Count; i++)
            {
                var k = _kpiCards[i];
                k.Visibility = Visibility.Visible;
                k.DesignLeft = i * (kpiW + Gap);
                k.DesignTop = 0;
                k.DesignWidth = (i == _kpiCards.Count - 1) ? (totalW - i * (kpiW + Gap)) : kpiW;
                k.DesignHeight = kpiH;
                Panel.SetZIndex(k, i + 1);
            }
            nextY = kpiH + Gap;
        }

        private void PlaceNaturalMasonry(List<DraggableCard> cards, int cols, double totalW, double startY)
        {
            double colW = Math.Floor((totalW - Gap * (cols - 1)) / cols);
            var assign = AssignBalancedColumns(cards, cols);
            int z = 5;

            for (int j = 0; j < cols; j++)
            {
                double x = j * (colW + Gap);
                double w = (j == cols - 1) ? (totalW - x) : colW;
                double y = startY;
                foreach (var c in assign[j])
                {
                    double ratio = w / Math.Max(1, c.BaseWidth);
                    double h = Math.Max(110, Math.Round(c.BaseHeight * Math.Min(1.0, Math.Max(0.76, ratio))));
                    c.DesignLeft = x;
                    c.DesignTop = y;
                    c.DesignWidth = w;
                    c.DesignHeight = h;
                    Panel.SetZIndex(c, z++);
                    y += h + Gap;
                }
            }
            _zTop = Math.Max(10, z + 2);
        }

        /// <summary>將可見卡片依高度均衡分配至指定欄數（保留前排重點順序，避免高低落差過大）</summary>
        private static List<List<DraggableCard>> AssignBalancedColumns(List<DraggableCard> cards, int cols)
        {
            var result = new List<List<DraggableCard>>(cols);
            var heights = new double[cols];
            for (int j = 0; j < cols; j++) result.Add(new List<DraggableCard>());

            foreach (var c in cards)
            {
                int bestCol = 0;
                double minH = heights[0];
                for (int j = 1; j < cols; j++)
                {
                    if (heights[j] < minH - 1.0)
                    {
                        minH = heights[j];
                        bestCol = j;
                    }
                }
                result[bestCol].Add(c);
                heights[bestCol] += Math.Max(100, c.BaseHeight) + Gap;
            }
            return result;
        }

        // ==================== 螢幕工作區自適應與視窗邊界保護 ====================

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
                ShowPromoQr = _vm.ShowPromoQr,
                CleanScreenshotMode = _vm.CleanScreenshotMode,
            };
            foreach (var c in _detailCards)
            {
                if (c.Visibility != Visibility.Visible)
                    layout.HiddenCards.Add(c.CardId);
            }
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
                if (c.Visibility != Visibility.Visible) continue;
                double r = Canvas.GetLeft(c) + c.Width;
                double b = Canvas.GetTop(c) + c.Height;
                if (r > maxR) maxR = r;
                if (b > maxB) maxB = b;
            }
            DashboardCanvas.Width = Math.Ceiling(maxR);
            DashboardCanvas.Height = Math.Ceiling(maxB + 8);
        }

        // ==================== 工具列動作與截圖淨化模式 ====================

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
            bool clean = _vm.CleanScreenshotMode;
            try
            {
                if (clean) SetCleanScreenshotVisualState(true);
                await Task.Delay(200);
                var res = ScreenshotHelper.CaptureCustomRegion(_vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("自訂區域截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("自訂區域截圖失敗：" + ex.Message); }
            finally
            {
                if (clean) SetCleanScreenshotVisualState(false);
            }
        }

        private async void MenuCapWindow_Click(object sender, RoutedEventArgs e)
        {
            bool clean = _vm.CleanScreenshotMode;
            try
            {
                if (clean) SetCleanScreenshotVisualState(true);
                await Task.Delay(180);
                var res = ScreenshotHelper.CaptureCurrentWindow(this, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("目前視窗截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("視窗截圖失敗：" + ex.Message); }
            finally
            {
                if (clean) SetCleanScreenshotVisualState(false);
            }
        }

        private async void MenuCapFullScreen_Click(object sender, RoutedEventArgs e)
        {
            bool clean = _vm.CleanScreenshotMode;
            try
            {
                if (clean) SetCleanScreenshotVisualState(true);
                await Task.Delay(220);
                var res = ScreenshotHelper.CaptureFullScreen(this, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("全螢幕截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("全螢幕截圖失敗：" + ex.Message); }
            finally
            {
                if (clean) SetCleanScreenshotVisualState(false);
            }
        }

        private void SetCleanScreenshotVisualState(bool active)
        {
            _vm.IsScreenshotCleanActive = active;
            foreach (var c in _cards) c.IsScreenshotMode = active;
            HeaderBar.UpdateLayout();
            DashboardCanvas.UpdateLayout();
            UpdateLayout();
        }

        private void RunCaptureFullDashboard()
        {
            bool clean = _vm.CleanScreenshotMode;
            try
            {
                if (clean) SetCleanScreenshotVisualState(true);
                UpdateCanvasBounds();
                DashboardCanvas.UpdateLayout();
                var res = ScreenshotHelper.CaptureFullDashboard(HeaderBar, DashboardCanvas, _vm.Os.ComputerName, _vm.SaveScreenshotToDesktop);
                ReportCaptureResult("完整畫面截圖", res);
            }
            catch (Exception ex) { _vm.NotifyToast("截圖失敗：" + ex.Message); }
            finally
            {
                if (clean) SetCleanScreenshotVisualState(false);
            }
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

            // 恢復 QR Code 顯示、淨化截圖預設開啟，與所有 12 張方塊顯示
            _vm.ShowPromoQr = true;
            _vm.CleanScreenshotMode = true;

            // 恢復視窗原始大小並依目前螢幕工作區自適應置中（保證不超出小螢幕頂端）
            WindowState = WindowState.Normal;
            FitWindowToCurrentScreen(center: true);

            // 重新量測並恢復所有 12 個框框原始位置與大小
            ComputeCardBaselines();
            ApplyDefaultCardLayout();
            SyncCardToggleMenuChecks();
            SyncViewportScale();
            UpdateCanvasBounds();
            MainScroll.ScrollToTop();
            MainScroll.ScrollToLeftEnd();

            _vm.NotifyToast("已恢復視窗、QR Code 與全部 12 張方塊的預設排版！");
        }
    }
}
