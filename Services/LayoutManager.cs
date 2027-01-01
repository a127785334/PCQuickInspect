using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PCQuickInspect.Services
{
    public class CardRect
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public int ZIndex { get; set; }
    }

    public class SavedLayout
    {
        public double? WindowWidth { get; set; }
        public double? WindowHeight { get; set; }
        public double? WindowLeft { get; set; }
        public double? WindowTop { get; set; }
        public bool IsMaximized { get; set; }
        public bool? ShowPromoQr { get; set; }
        public bool? CleanScreenshotMode { get; set; }
        public HashSet<string> HiddenCards { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, CardRect> Cards { get; } = new Dictionary<string, CardRect>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>輕量儲存與讀取使用者的卡片位置、大小、隱藏狀態與視窗配置（不依賴外部套件）</summary>
    internal static class LayoutManager
    {
        private static string LayoutFilePath =>
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PCQuickInspect",
                "layout.cfg");

        public static SavedLayout Load()
        {
            try
            {
                string path = LayoutFilePath;
                if (!File.Exists(path)) return null;

                var layout = new SavedLayout();
                foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                    var parts = line.Split(new[] { '=' }, 2);
                    if (parts.Length != 2) continue;
                    string key = parts[0].Trim();
                    string val = parts[1].Trim();

                    if (key == "WIN")
                    {
                        var v = val.Split(',');
                        if (v.Length >= 5 &&
                            TryD(v[0], out double l) && TryD(v[1], out double t) &&
                            TryD(v[2], out double w) && TryD(v[3], out double h))
                        {
                            layout.WindowLeft = l;
                            layout.WindowTop = t;
                            layout.WindowWidth = w;
                            layout.WindowHeight = h;
                            layout.IsMaximized = v[4] == "1";
                        }
                    }
                    else if (key == "HIDDEN")
                    {
                        foreach (var id in val.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string trimmed = id.Trim();
                            if (!string.IsNullOrEmpty(trimmed))
                                layout.HiddenCards.Add(trimmed);
                        }
                    }
                    else if (key == "PROMO_QR")
                    {
                        layout.ShowPromoQr = val != "0";
                    }
                    else if (key == "CLEAN_SHOT")
                    {
                        layout.CleanScreenshotMode = val != "0";
                    }
                    else if (key.StartsWith("CARD:"))
                    {
                        string id = key.Substring(5);
                        var v = val.Split(',');
                        if (v.Length >= 5 &&
                            TryD(v[0], out double l) && TryD(v[1], out double t) &&
                            TryD(v[2], out double w) && TryD(v[3], out double h) &&
                            int.TryParse(v[4], out int z))
                        {
                            layout.Cards[id] = new CardRect { Left = l, Top = t, Width = w, Height = h, ZIndex = z };
                        }
                    }
                }
                return (layout.Cards.Count > 0 || layout.HiddenCards.Count > 0 || layout.ShowPromoQr.HasValue) ? layout : null;
            }
            catch { return null; }
        }

        public static void Save(SavedLayout layout)
        {
            try
            {
                string path = LayoutFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder();
                sb.AppendLine("# SXPC-PC QuickInspect Layout");
                if (layout.WindowLeft.HasValue && layout.WindowTop.HasValue &&
                    layout.WindowWidth.HasValue && layout.WindowHeight.HasValue)
                {
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "WIN={0:0.##},{1:0.##},{2:0.##},{3:0.##},{4}",
                        layout.WindowLeft.Value, layout.WindowTop.Value,
                        layout.WindowWidth.Value, layout.WindowHeight.Value,
                        layout.IsMaximized ? 1 : 0));
                }
                if (layout.ShowPromoQr.HasValue)
                    sb.AppendLine("PROMO_QR=" + (layout.ShowPromoQr.Value ? "1" : "0"));
                if (layout.CleanScreenshotMode.HasValue)
                    sb.AppendLine("CLEAN_SHOT=" + (layout.CleanScreenshotMode.Value ? "1" : "0"));
                if (layout.HiddenCards.Count > 0)
                    sb.AppendLine("HIDDEN=" + string.Join(",", layout.HiddenCards));

                foreach (var kv in layout.Cards)
                {
                    var r = kv.Value;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "CARD:{0}={1:0.##},{2:0.##},{3:0.##},{4:0.##},{5}",
                        kv.Key, r.Left, r.Top, r.Width, r.Height, r.ZIndex));
                }
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public static void Clear()
        {
            try
            {
                string path = LayoutFilePath;
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        private static bool TryD(string s, out double val)
            => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
    }
}
