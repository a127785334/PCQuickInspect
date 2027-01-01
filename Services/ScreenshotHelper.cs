using System;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PCQuickInspect.Controls;
using Clipboard = System.Windows.Clipboard;
using Color = System.Windows.Media.Color;

namespace PCQuickInspect.Services
{
    public class CaptureResult
    {
        public bool Cancelled { get; set; }
        public string SavedPath { get; set; }
        public int PixelWidth { get; set; }
        public int PixelHeight { get; set; }
    }

    /// <summary>提供完整儀表板長圖、自訂區域框選、目前視窗與全螢幕四種截圖模式</summary>
    internal static class ScreenshotHelper
    {
        /// <summary>模式 1：完整檢測畫面（含捲動區所有卡片長圖）</summary>
        public static CaptureResult CaptureFullDashboard(FrameworkElement header, FrameworkElement dashboardCanvas, string computerName, bool saveToDesktop)
        {
            if (dashboardCanvas == null) throw new InvalidOperationException("找不到儀表板內容");

            var dpi = VisualTreeHelper.GetDpi(dashboardCanvas);
            double scaleX = Math.Max(1.0, dpi.DpiScaleX);
            double scaleY = Math.Max(1.0, dpi.DpiScaleY);

            double headerH = header != null ? header.ActualHeight : 0;
            double contentW = Math.Max(header?.ActualWidth ?? 0, dashboardCanvas.ActualWidth + 40);
            double contentH = headerH + dashboardCanvas.ActualHeight + 36;

            int pxW = Math.Max(1, (int)Math.Ceiling(contentW * scaleX));
            int pxH = Math.Max(1, (int)Math.Ceiling(contentH * scaleY));

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = new SolidColorBrush(Color.FromRgb(0x09, 0x0F, 0x1D));
                dc.DrawRectangle(bg, null, new Rect(0, 0, contentW, contentH));

                if (header != null && header.ActualWidth > 0 && header.ActualHeight > 0)
                {
                    var headerBg = new SolidColorBrush(Color.FromRgb(0x0E, 0x17, 0x2A));
                    dc.DrawRectangle(headerBg, null, new Rect(0, 0, contentW, header.ActualHeight));
                    var hb = new VisualBrush(header) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                    dc.DrawRectangle(hb, null, new Rect(0, 0, header.ActualWidth, header.ActualHeight));
                    var borderBrush = new SolidColorBrush(Color.FromRgb(0x1D, 0x2D, 0x4E));
                    dc.DrawRectangle(borderBrush, null, new Rect(0, header.ActualHeight - 1, contentW, 1));
                }

                double leftPad = Math.Max(20, (contentW - dashboardCanvas.ActualWidth) / 2.0);
                var cb = new VisualBrush(dashboardCanvas) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                dc.DrawRectangle(cb, null, new Rect(leftPad, headerH + 16, dashboardCanvas.ActualWidth, dashboardCanvas.ActualHeight));
            }

            var rtb = new RenderTargetBitmap(pxW, pxH, 96 * scaleX, 96 * scaleY, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();

            return FinalizeImage(rtb, computerName, "完整畫面", saveToDesktop);
        }

        /// <summary>模式 2：自訂區域截圖（拖曳框選）</summary>
        public static CaptureResult CaptureCustomRegion(string computerName, bool saveToDesktop)
        {
            var vs = SystemInformation.VirtualScreen;
            using (var fullBmp = new Bitmap(vs.Width, vs.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(fullBmp))
                {
                    g.CopyFromScreen(vs.Left, vs.Top, 0, 0, new System.Drawing.Size(vs.Width, vs.Height), CopyPixelOperation.SourceCopy);
                }

                var overlay = new RegionCaptureWindow(fullBmp);
                bool? ok = overlay.ShowDialog();
                if (ok != true || overlay.CapturedImage == null)
                    return new CaptureResult { Cancelled = true };

                return FinalizeImage(overlay.CapturedImage, computerName, "自訂區域", saveToDesktop);
            }
        }

        /// <summary>模式 3：目前軟體視窗可見區域</summary>
        public static CaptureResult CaptureCurrentWindow(Window window, string computerName, bool saveToDesktop)
        {
            if (window == null) throw new InvalidOperationException("找不到主視窗");
            var target = window.Content as FrameworkElement ?? window;
            var dpi = VisualTreeHelper.GetDpi(target);
            double sx = Math.Max(1.0, dpi.DpiScaleX);
            double sy = Math.Max(1.0, dpi.DpiScaleY);
            int pxW = Math.Max(1, (int)Math.Ceiling(target.ActualWidth * sx));
            int pxH = Math.Max(1, (int)Math.Ceiling(target.ActualHeight * sy));

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var bg = new SolidColorBrush(Color.FromRgb(0x09, 0x0F, 0x1D));
                dc.DrawRectangle(bg, null, new Rect(0, 0, target.ActualWidth, target.ActualHeight));
                var vb = new VisualBrush(target) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                dc.DrawRectangle(vb, null, new Rect(0, 0, target.ActualWidth, target.ActualHeight));
            }
            var rtb = new RenderTargetBitmap(pxW, pxH, 96 * sx, 96 * sy, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();

            return FinalizeImage(rtb, computerName, "視窗", saveToDesktop);
        }

        /// <summary>模式 4：全螢幕截圖（目前視窗所在螢幕）</summary>
        public static CaptureResult CaptureFullScreen(Window window, string computerName, bool saveToDesktop)
        {
            Screen scr = Screen.PrimaryScreen;
            try
            {
                if (window != null)
                {
                    var hwnd = new WindowInteropHelper(window).Handle;
                    if (hwnd != IntPtr.Zero) scr = Screen.FromHandle(hwnd);
                }
            }
            catch { }

            var b = scr.Bounds;
            using (var bmp = new Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(b.Left, b.Top, 0, 0, new System.Drawing.Size(b.Width, b.Height), CopyPixelOperation.SourceCopy);
                }
                var src = RegionCaptureWindow.ToBitmapSource(bmp);
                return FinalizeImage(src, computerName, "全螢幕", saveToDesktop);
            }
        }

        private static CaptureResult FinalizeImage(BitmapSource img, string computerName, string modeTag, bool saveToDesktop)
        {
            try { Clipboard.SetImage(img); } catch { }

            string fullPath = null;
            if (saveToDesktop)
            {
                string safeName = string.IsNullOrWhiteSpace(computerName) ? "PC" : computerName;
                foreach (var c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string fileName = $"SXPC檢測截圖_{safeName}_{modeTag}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
                fullPath = Path.Combine(desktop, fileName);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(img));
                using (var fs = File.Create(fullPath))
                    encoder.Save(fs);
            }

            return new CaptureResult
            {
                Cancelled = false,
                SavedPath = fullPath,
                PixelWidth = img.PixelWidth,
                PixelHeight = img.PixelHeight,
            };
        }
    }
}
