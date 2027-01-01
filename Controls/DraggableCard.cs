using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PCQuickInspect.Controls
{
    /// <summary>
    /// 可自由拖曳移動、四向/右下角調整大小，並依尺寸自動縮放內容的儀表板卡片元件
    /// </summary>
    public class DraggableCard : ContentControl
    {
        private bool _isDragging;
        private Point _dragStartScreen;
        private double _dragStartDesignLeft;
        private double _dragStartDesignTop;
        private FrameworkElement _contentHost;

        public const double SnapGrid = 8.0;

        static DraggableCard()
        {
            DefaultStyleKeyProperty.OverrideMetadata(
                typeof(DraggableCard),
                new FrameworkPropertyMetadata(typeof(DraggableCard)));
        }

        public static readonly DependencyProperty CardIdProperty =
            DependencyProperty.Register(nameof(CardId), typeof(string), typeof(DraggableCard), new PropertyMetadata(""));

        public static readonly DependencyProperty IsInteractingProperty =
            DependencyProperty.Register(nameof(IsInteracting), typeof(bool), typeof(DraggableCard), new PropertyMetadata(false));

        public static readonly DependencyProperty ContentScaleProperty =
            DependencyProperty.Register(nameof(ContentScale), typeof(double), typeof(DraggableCard), new PropertyMetadata(1.0));

        public static readonly DependencyProperty CardPaddingProperty =
            DependencyProperty.Register(nameof(CardPadding), typeof(Thickness), typeof(DraggableCard), new PropertyMetadata(new Thickness(16, 14, 16, 14)));

        public static readonly DependencyProperty CardCornerRadiusProperty =
            DependencyProperty.Register(nameof(CardCornerRadius), typeof(CornerRadius), typeof(DraggableCard), new PropertyMetadata(new CornerRadius(14)));

        public static readonly DependencyProperty IsScreenshotModeProperty =
            DependencyProperty.Register(nameof(IsScreenshotMode), typeof(bool), typeof(DraggableCard), new PropertyMetadata(false));

        public string CardId { get => (string)GetValue(CardIdProperty); set => SetValue(CardIdProperty, value); }
        public bool IsInteracting { get => (bool)GetValue(IsInteractingProperty); private set => SetValue(IsInteractingProperty, value); }
        public double ContentScale { get => (double)GetValue(ContentScaleProperty); private set => SetValue(ContentScaleProperty, value); }
        public Thickness CardPadding { get => (Thickness)GetValue(CardPaddingProperty); set => SetValue(CardPaddingProperty, value); }
        public CornerRadius CardCornerRadius { get => (CornerRadius)GetValue(CardCornerRadiusProperty); set => SetValue(CardCornerRadiusProperty, value); }
        public bool IsScreenshotMode { get => (bool)GetValue(IsScreenshotModeProperty); set => SetValue(IsScreenshotModeProperty, value); }

        /// <summary>在基準視窗寬度座標系中的位置與大小</summary>
        public double DesignLeft { get; set; }
        public double DesignTop { get; set; }
        public double DesignWidth { get; set; } = 400;
        public double DesignHeight { get; set; } = 200;

        /// <summary>卡片原始自然基準寬高（供計算自動縮放比例）</summary>
        public double BaseWidth { get; set; } = 400;
        public double BaseHeight { get; set; } = 200;

        /// <summary>目前視窗水平縮放係數（由 MainWindow 動態更新）</summary>
        public double ViewportScale { get; set; } = 1.0;

        public event EventHandler BringToFrontRequested;
        public event EventHandler LayoutChanged;
        public event EventHandler LayoutChangeCompleted;

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _contentHost = GetTemplateChild("PART_ContentHost") as FrameworkElement;

            HookThumb("PART_ResizeRight", ResizeRight_DragDelta);
            HookThumb("PART_ResizeBottom", ResizeBottom_DragDelta);
            HookThumb("PART_ResizeCorner", ResizeCorner_DragDelta);
        }

        private void HookThumb(string name, DragDeltaEventHandler handler)
        {
            if (GetTemplateChild(name) is Thumb t)
            {
                t.DragStarted += (s, e) =>
                {
                    IsInteracting = true;
                    BringToFrontRequested?.Invoke(this, EventArgs.Empty);
                };
                t.DragDelta += handler;
                t.DragCompleted += (s, e) =>
                {
                    DesignWidth = Snap(Math.Max(MinCardWidth(), DesignWidth));
                    DesignHeight = Snap(Math.Max(MinCardHeight(), DesignHeight));
                    ApplyVisualGeometry();
                    IsInteracting = false;
                    LayoutChangeCompleted?.Invoke(this, EventArgs.Empty);
                };
            }
        }

        private double MinCardWidth() => Math.Max(150, BaseWidth * 0.55);
        private double MinCardHeight() => Math.Max(68, BaseHeight * 0.55);

        private void ResizeRight_DragDelta(object sender, DragDeltaEventArgs e)
        {
            double vs = Math.Max(0.5, ViewportScale);
            DesignWidth = Math.Max(MinCardWidth(), DesignWidth + e.HorizontalChange / vs);
            ApplyVisualGeometry();
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ResizeBottom_DragDelta(object sender, DragDeltaEventArgs e)
        {
            double vs = Math.Max(0.5, ViewportScale);
            DesignHeight = Math.Max(MinCardHeight(), DesignHeight + e.VerticalChange / vs);
            ApplyVisualGeometry();
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ResizeCorner_DragDelta(object sender, DragDeltaEventArgs e)
        {
            double vs = Math.Max(0.5, ViewportScale);
            DesignWidth = Math.Max(MinCardWidth(), DesignWidth + e.HorizontalChange / vs);
            DesignHeight = Math.Max(MinCardHeight(), DesignHeight + e.VerticalChange / vs);
            ApplyVisualGeometry();
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);

            // 若點到的是可反白複製文字框、按鈕或縮放拉柄，不攔截拖曳
            if (IsInteractiveChild(e.OriginalSource as DependencyObject))
                return;

            BringToFrontRequested?.Invoke(this, EventArgs.Empty);
            _isDragging = true;
            IsInteracting = true;
            _dragStartScreen = PointToScreen(e.GetPosition(this));
            _dragStartDesignLeft = DesignLeft;
            _dragStartDesignTop = DesignTop;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
            e.Handled = true;
        }

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            base.OnPreviewMouseMove(e);
            if (!_isDragging) return;

            var now = PointToScreen(e.GetPosition(this));
            var dpi = VisualTreeHelper.GetDpi(this);
            double dx = (now.X - _dragStartScreen.X) / Math.Max(0.5, dpi.DpiScaleX);
            double dy = (now.Y - _dragStartScreen.Y) / Math.Max(0.5, dpi.DpiScaleY);
            double vs = Math.Max(0.5, ViewportScale);

            DesignLeft = Math.Max(0, _dragStartDesignLeft + dx / vs);
            DesignTop = Math.Max(0, _dragStartDesignTop + dy / vs);
            ApplyVisualGeometry();
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonUp(e);
            if (!_isDragging) return;

            _isDragging = false;
            IsInteracting = false;
            ReleaseMouseCapture();
            ClearValue(CursorProperty);

            DesignLeft = Math.Max(0, Snap(DesignLeft));
            DesignTop = Math.Max(0, Snap(DesignTop));
            ApplyVisualGeometry();
            LayoutChangeCompleted?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>量測自然基準高度前暫時重設縮放倍率為 1.0</summary>
        public void ResetScaleForMeasure() => ContentScale = 1.0;

        /// <summary>將設計座標套用至 Canvas 位置、大小，並自動計算內部內容縮放比例</summary>
        public void ApplyVisualGeometry()
        {
            double vs = Math.Max(0.50, ViewportScale);
            double w = Math.Max(110, DesignWidth * vs);
            double h = Math.Max(52, DesignHeight * vs);

            Canvas.SetLeft(this, Math.Round(DesignLeft * vs));
            Canvas.SetTop(this, Math.Round(DesignTop * vs));
            Width = Math.Round(w);
            Height = Math.Round(h);

            UpdateContentAutoScale(w, h);
        }

        private void UpdateContentAutoScale(double actualW, double actualH)
        {
            if (BaseWidth <= 0 || BaseHeight <= 0)
            {
                ContentScale = 1.0;
                return;
            }

            double rw = actualW / BaseWidth;
            double rh = actualH / BaseHeight;

            // 智慧混合自動縮放：
            // 1. 若任一邊小於自然基準大小 → 等比縮小避免截斷
            // 2. 若寬與高都大於自然基準大小 → 等比放大讓文字與數值更醒目
            // 3. 若僅單向拉寬或拉高 → 維持 1.0 讓版面自然延伸顯示更多內容
            double scale;
            if (rw < 1.0 || rh < 1.0)
                scale = Math.Min(rw, rh);
            else if (rw > 1.02 && rh > 1.02)
                scale = Math.Min(rw, rh);
            else
                scale = 1.0;

            scale = Math.Max(0.55, Math.Min(1.85, scale));
            ContentScale = scale;
        }

        private static double Snap(double v) => Math.Round(v / SnapGrid) * SnapGrid;

        private static bool IsInteractiveChild(DependencyObject obj)
        {
            while (obj != null)
            {
                if (obj is DraggableCard) return false;
                if (obj is Thumb || obj is ButtonBase || obj is TextBoxBase || obj is ScrollBar)
                    return true;
                obj = VisualTreeHelper.GetParent(obj);
            }
            return false;
        }
    }
}
