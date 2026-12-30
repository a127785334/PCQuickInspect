using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace PCQuickInspect.Controls
{
    /// <summary>全螢幕半透明遮罩，讓使用者自由拖曳框選任意截圖區域（支援高 DPI 與多螢幕）</summary>
    internal sealed class RegionCaptureWindow : Window
    {
        private readonly Bitmap _screenBitmap;
        private readonly Path _dimOverlay;
        private readonly Rectangle _selectionBox;
        private readonly Border _sizeBadge;
        private readonly TextBlock _sizeText;
        private readonly Border _hintBanner;

        private bool _isSelecting;
        private Point _startPt;
        private Rect _selectedDipRect;

        public BitmapSource CapturedImage { get; private set; }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        public RegionCaptureWindow(Bitmap frozenScreen)
        {
            _screenBitmap = frozenScreen ?? throw new ArgumentNullException(nameof(frozenScreen));

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            AllowsTransparency = false;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;

            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;

            var root = new Grid();

            // 凍結的螢幕底圖
            var bgImg = new System.Windows.Controls.Image
            {
                Source = ToBitmapSource(_screenBitmap),
                Stretch = Stretch.Fill,
            };
            root.Children.Add(bgImg);

            // 半透明暗色遮罩（選取框內部會挖空顯示原亮度）
            _dimOverlay = new Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(0x88, 0x05, 0x0A, 0x14)),
                IsHitTestVisible = false,
            };
            root.Children.Add(_dimOverlay);

            var overlayCanvas = new Canvas { IsHitTestVisible = false };

            // 亮青色選取外框
            _selectionBox = new Rectangle
            {
                Stroke = new SolidColorBrush(Color.FromRgb(0x22, 0xD3, 0xEE)),
                StrokeThickness = 2,
                Visibility = Visibility.Collapsed,
            };
            overlayCanvas.Children.Add(_selectionBox);

            // 即時尺寸膠囊（顯示實體像素大小）
            _sizeText = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas, Microsoft JhengHei UI"),
            };
            _sizeBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x0F, 0x1A, 0x30)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xD3, 0xEE)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Child = _sizeText,
                Visibility = Visibility.Collapsed,
            };
            overlayCanvas.Children.Add(_sizeBadge);
            root.Children.Add(overlayCanvas);

            // 頂部操作提示
            _hintBanner = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 22, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(0xE8, 0x0F, 0x1A, 0x30)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 8, 16, 8),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = "按住滑鼠左鍵拖曳框選截圖區域  ·  按滑鼠右鍵或 ESC 取消",
                    Foreground = Brushes.White,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    FontFamily = new System.Windows.Media.FontFamily("Microsoft JhengHei UI, Segoe UI"),
                }
            };
            root.Children.Add(_hintBanner);

            Content = root;

            Loaded += (s, e) =>
            {
                UpdateDimGeometry(Rect.Empty);
                Activate();
                Focus();
            };

            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    DialogResult = false;
                    Close();
                }
            };

            MouseRightButtonDown += (s, e) =>
            {
                DialogResult = false;
                Close();
            };

            MouseLeftButtonDown += (s, e) =>
            {
                _isSelecting = true;
                _startPt = e.GetPosition(this);
                _selectedDipRect = new Rect(_startPt, new System.Windows.Size(0, 0));
                _hintBanner.Visibility = Visibility.Collapsed;
                _selectionBox.Visibility = Visibility.Visible;
                _sizeBadge.Visibility = Visibility.Visible;
                CaptureMouse();
                UpdateSelectionVisual();
            };

            MouseMove += (s, e) =>
            {
                if (!_isSelecting) return;
                var cur = e.GetPosition(this);
                double x = Math.Min(_startPt.X, cur.X);
                double y = Math.Min(_startPt.Y, cur.Y);
                double w = Math.Abs(cur.X - _startPt.X);
                double h = Math.Abs(cur.Y - _startPt.Y);
                _selectedDipRect = new Rect(x, y, w, h);
                UpdateSelectionVisual();
            };

            MouseLeftButtonUp += (s, e) =>
            {
                if (!_isSelecting) return;
                _isSelecting = false;
                ReleaseMouseCapture();

                if (_selectedDipRect.Width >= 8 && _selectedDipRect.Height >= 8)
                {
                    CapturedImage = CropSelectedRegion();
                    DialogResult = CapturedImage != null;
                }
                else
                {
                    DialogResult = false;
                }
                Close();
            };
        }

        private void UpdateSelectionVisual()
        {
            UpdateDimGeometry(_selectedDipRect);
            Canvas.SetLeft(_selectionBox, _selectedDipRect.X);
            Canvas.SetTop(_selectionBox, _selectedDipRect.Y);
            _selectionBox.Width = _selectedDipRect.Width;
            _selectionBox.Height = _selectedDipRect.Height;

            double rx = ActualWidth > 0 ? _screenBitmap.Width / ActualWidth : 1.0;
            double ry = ActualHeight > 0 ? _screenBitmap.Height / ActualHeight : 1.0;
            int pxW = Math.Max(1, (int)Math.Round(_selectedDipRect.Width * rx));
            int pxH = Math.Max(1, (int)Math.Round(_selectedDipRect.Height * ry));
            _sizeText.Text = $"{pxW} × {pxH}";

            double bx = _selectedDipRect.X;
            double by = _selectedDipRect.Y >= 32 ? _selectedDipRect.Y - 28 : _selectedDipRect.Y + 6;
            Canvas.SetLeft(_sizeBadge, bx);
            Canvas.SetTop(_sizeBadge, by);
        }

        private void UpdateDimGeometry(Rect hole)
        {
            var full = new RectangleGeometry(new Rect(0, 0, Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)));
            if (hole.Width > 0 && hole.Height > 0)
            {
                _dimOverlay.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, new RectangleGeometry(hole));
            }
            else
            {
                _dimOverlay.Data = full;
            }
        }

        private BitmapSource CropSelectedRegion()
        {
            double rx = ActualWidth > 0 ? _screenBitmap.Width / ActualWidth : 1.0;
            double ry = ActualHeight > 0 ? _screenBitmap.Height / ActualHeight : 1.0;

            int x = Math.Max(0, (int)Math.Round(_selectedDipRect.X * rx));
            int y = Math.Max(0, (int)Math.Round(_selectedDipRect.Y * ry));
            int w = Math.Min(_screenBitmap.Width - x, Math.Max(1, (int)Math.Round(_selectedDipRect.Width * rx)));
            int h = Math.Min(_screenBitmap.Height - y, Math.Max(1, (int)Math.Round(_selectedDipRect.Height * ry)));
            if (w <= 0 || h <= 0) return null;

            using (var cropped = _screenBitmap.Clone(new System.Drawing.Rectangle(x, y, w, h), _screenBitmap.PixelFormat))
            {
                return ToBitmapSource(cropped);
            }
        }

        public static BitmapSource ToBitmapSource(Bitmap bmp)
        {
            IntPtr hBmp = bmp.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                DeleteObject(hBmp);
            }
        }
    }
}
