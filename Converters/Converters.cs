using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using PCQuickInspect.Models;

namespace PCQuickInspect.Converters
{
    public class LevelToForegroundConverter : IValueConverter
    {
        private static readonly SolidColorBrush Good = Freeze(0x34, 0xD3, 0x99);
        private static readonly SolidColorBrush Warn = Freeze(0xFB, 0xBF, 0x24);
        private static readonly SolidColorBrush Bad = Freeze(0xFB, 0x71, 0x85);
        private static readonly SolidColorBrush Info = Freeze(0x38, 0xBD, 0xF8);
        private static readonly SolidColorBrush Neutral = Freeze(0xCB, 0xD5, 0xE1);

        private static SolidColorBrush Freeze(byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Level lvl)
            {
                switch (lvl)
                {
                    case Level.Good: return Good;
                    case Level.Warn: return Warn;
                    case Level.Bad: return Bad;
                    case Level.Info: return Info;
                }
            }
            return Neutral;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public class LevelToBadgeBgConverter : IValueConverter
    {
        private static readonly SolidColorBrush Good = Freeze(0x22, 0x34, 0xD3, 0x99);
        private static readonly SolidColorBrush Warn = Freeze(0x22, 0xFB, 0xBF, 0x24);
        private static readonly SolidColorBrush Bad = Freeze(0x22, 0xFB, 0x71, 0x85);
        private static readonly SolidColorBrush Info = Freeze(0x22, 0x38, 0xBD, 0xF8);
        private static readonly SolidColorBrush Neutral = Freeze(0x22, 0x94, 0xA3, 0xB8);

        private static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Level lvl)
            {
                switch (lvl)
                {
                    case Level.Good: return Good;
                    case Level.Warn: return Warn;
                    case Level.Bad: return Bad;
                    case Level.Info: return Info;
                }
            }
            return Neutral;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public class LevelToBadgeBorderConverter : IValueConverter
    {
        private static readonly SolidColorBrush Good = Freeze(0x55, 0x34, 0xD3, 0x99);
        private static readonly SolidColorBrush Warn = Freeze(0x55, 0xFB, 0xBF, 0x24);
        private static readonly SolidColorBrush Bad = Freeze(0x55, 0xFB, 0x71, 0x85);
        private static readonly SolidColorBrush Info = Freeze(0x55, 0x38, 0xBD, 0xF8);
        private static readonly SolidColorBrush Neutral = Freeze(0x40, 0x94, 0xA3, 0xB8);

        private static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
        {
            var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Level lvl)
            {
                switch (lvl)
                {
                    case Level.Good: return Good;
                    case Level.Warn: return Warn;
                    case Level.Bad: return Bad;
                    case Level.Info: return Info;
                }
            }
            return Neutral;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public class StringNotEmptyToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => !string.IsNullOrWhiteSpace(value as string) ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool b = value is bool bv && bv;
            if (Invert) b = !b;
            return b ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }

    public class IconKeyToGeometryConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string key && !string.IsNullOrEmpty(key))
                return Application.Current.TryFindResource(key) as Geometry;
            return null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
