using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PCQuickInspect.Models
{
    public enum Level { Neutral, Good, Warn, Bad, Info }

    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(name);
            return true;
        }

        protected void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>一列「標籤：數值」資料</summary>
    public class InfoRow : ObservableObject
    {
        private string _value;
        private Level _level;
        public string Label { get; set; }
        public string Value { get => _value; set => Set(ref _value, value); }
        public Level Level { get => _level; set => Set(ref _level, value); }
        public InfoRow() { }
        public InfoRow(string label, string value, Level level = Level.Neutral) { Label = label; _value = value; _level = level; }
    }

    public class CpuVM : ObservableObject
    {
        private string _name = "偵測中…";
        private double? _temp;
        private string _tempSource = "";
        private double? _load;
        private double? _clock;
        private double? _power;
        public string Name { get => _name; set => Set(ref _name, value); }
        public string Vendor { get; set; } = "";
        public string CoresText { get; set; } = "";
        public string Socket { get; set; } = "";
        public string BaseClock { get; set; } = "";
        public string Cache { get; set; } = "";
        public string Codename { get; set; } = "";
        public double? Temperature { get => _temp; set { if (Set(ref _temp, value)) { OnPropertyChanged(nameof(TempText)); OnPropertyChanged(nameof(TempLevel)); } } }
        public string TempText => _temp.HasValue ? $"{_temp.Value:0} °C" : "--";
        public Level TempLevel => !_temp.HasValue ? Level.Neutral : _temp < 65 ? Level.Good : _temp < 82 ? Level.Warn : Level.Bad;
        public string TempSource { get => _tempSource; set => Set(ref _tempSource, value); }
        public double? Load { get => _load; set { if (Set(ref _load, value)) OnPropertyChanged(nameof(LoadText)); } }
        public string LoadText => _load.HasValue ? $"{_load.Value:0}%" : "--";
        public double? Clock { get => _clock; set { if (Set(ref _clock, value)) OnPropertyChanged(nameof(ClockText)); } }
        public string ClockText => _clock.HasValue ? $"{_clock.Value / 1000.0:0.00} GHz" : "--";
        public double? Power { get => _power; set { if (Set(ref _power, value)) OnPropertyChanged(nameof(PowerText)); } }
        public string PowerText => _power.HasValue ? $"{_power.Value:0.0} W" : "--";
    }

    public class MemoryProfile
    {
        public string Name { get; set; }
        public int SpeedMTs { get; set; }
        public int CL { get; set; }
        public int tRCD { get; set; }
        public int tRP { get; set; }
        public int tRAS { get; set; }
        public double Voltage { get; set; }
        public string TimingText => tRCD > 0 ? $"{CL}-{tRCD}-{tRP}-{tRAS}" : $"CL{CL}";
        public override string ToString() => $"{Name}: {SpeedMTs} MT/s  {TimingText}" + (Voltage > 0 ? $"  {Voltage:0.00}V" : "");
    }

    public class MemoryModuleVM : ObservableObject
    {
        private double? _temp;
        private string _clText = "--";
        public string Slot { get; set; }
        public string Capacity { get; set; }
        public ulong CapacityBytes { get; set; }
        public string Manufacturer { get; set; }
        public string PartNumber { get; set; }
        public string Serial { get; set; }
        public string TypeText { get; set; }
        public int ConfiguredSpeed { get; set; }
        public int RatedSpeed { get; set; }
        public string SpeedText => ConfiguredSpeed > 0 ? $"{ConfiguredSpeed} MT/s" + (RatedSpeed > 0 && RatedSpeed != ConfiguredSpeed ? $"（額定 {RatedSpeed}）" : "") : "--";
        public string ClText { get => _clText; set => Set(ref _clText, value); }
        public string ProfilesText { get; set; } = "";
        public double? Temperature { get => _temp; set { if (Set(ref _temp, value)) OnPropertyChanged(nameof(TempText)); } }
        public string TempText => _temp.HasValue ? $"{_temp.Value:0} °C" : "";
        public string ChannelKey { get; set; }
    }

    public class MemoryVM : ObservableObject
    {
        private string _clText = "偵測中…";
        private string _clSource = "";
        private string _timingText = "";
        private Level _clLevel = Level.Neutral;
        private List<MemoryModuleVM> _modules = new List<MemoryModuleVM>();
        public string TotalText { get; set; } = "--";
        public string TypeText { get; set; } = "";
        public string SpeedText { get; set; } = "--";
        public string RealClockText { get; set; } = "";
        public string ChannelText { get; set; } = "--";
        public string ChannelDetail { get; set; } = "";
        public Level ChannelLevel { get; set; } = Level.Neutral;
        public string SlotsText { get; set; } = "";
        public string UsableText { get; set; } = "";
        public string ClText { get => _clText; set => Set(ref _clText, value); }
        public string ClSource { get => _clSource; set => Set(ref _clSource, value); }
        public string TimingText { get => _timingText; set => Set(ref _timingText, value); }
        public Level ClLevel { get => _clLevel; set => Set(ref _clLevel, value); }
        public List<MemoryModuleVM> Modules { get => _modules; set => Set(ref _modules, value); }
        public void Refresh() { OnPropertyChanged(string.Empty); }
    }

    public class GpuVM : ObservableObject
    {
        private double? _temp, _hot, _load;
        public string Name { get; set; }
        public string Vendor { get; set; }
        public string DriverVersion { get; set; }
        public string DriverFriendly { get; set; }
        public string DriverDate { get; set; }
        public string Vram { get; set; }
        public string Resolution { get; set; }
        public bool IsIntegrated { get; set; }
        public string PnpId { get; set; }
        public string KindText => IsIntegrated ? "內顯" : "獨顯";
        public double? Temperature { get => _temp; set { if (Set(ref _temp, value)) { OnPropertyChanged(nameof(TempText)); OnPropertyChanged(nameof(HasTemp)); OnPropertyChanged(nameof(TempLevel)); } } }
        public string TempText => _temp.HasValue ? $"{_temp.Value:0} °C" : "--";
        public Level TempLevel => !_temp.HasValue ? Level.Neutral : _temp < 65 ? Level.Good : _temp < 82 ? Level.Warn : Level.Bad;
        public bool HasTemp => _temp.HasValue;
        public double? HotSpot { get => _hot; set { if (Set(ref _hot, value)) OnPropertyChanged(nameof(HotSpotText)); } }
        public string HotSpotText => _hot.HasValue ? $"{_hot.Value:0} °C" : "--";
        public double? Load { get => _load; set { if (Set(ref _load, value)) OnPropertyChanged(nameof(LoadText)); } }
        public string LoadText => _load.HasValue ? $"{_load.Value:0}%" : "--";
    }

    public class DiskVM : ObservableObject
    {
        private double? _temp;
        private double? _health;
        private string _healthText = "--";
        private Level _healthLevel = Level.Neutral;
        private string _written = "";
        private string _powerOn = "";
        private string _extra = "";
        public string Model { get; set; }
        public string TypeText { get; set; }
        public string Capacity { get; set; }
        public string Serial { get; set; }
        public string Firmware { get; set; }
        public string DeviceId { get; set; }
        public bool IsSsd { get; set; }
        public string SmartStatus { get; set; } = "";
        public double? Temperature { get => _temp; set { if (Set(ref _temp, value)) { OnPropertyChanged(nameof(TempText)); OnPropertyChanged(nameof(TempLevel)); } } }
        public string TempText => _temp.HasValue ? $"{_temp.Value:0} °C" : "--";
        public Level TempLevel => !_temp.HasValue ? Level.Neutral : _temp < 55 ? Level.Good : _temp < 70 ? Level.Warn : Level.Bad;
        public double? Health { get => _health; set { if (Set(ref _health, value)) { OnPropertyChanged(nameof(HealthBar)); OnPropertyChanged(nameof(HasHealth)); } } }
        public double HealthBar => _health ?? 0;
        public bool HasHealth => _health.HasValue;
        public string HealthText { get => _healthText; set => Set(ref _healthText, value); }
        public Level HealthLevel { get => _healthLevel; set => Set(ref _healthLevel, value); }
        public string Written { get => _written; set => Set(ref _written, value); }
        public string PowerOn { get => _powerOn; set => Set(ref _powerOn, value); }
        public string Extra { get => _extra; set => Set(ref _extra, value); }
    }

    public class MonitorVM
    {
        public bool IsInternal { get; set; }
        public string Title { get; set; }
        public string PanelModel { get; set; }
        public string Manufacturer { get; set; }
        public string ProductCode { get; set; }
        public string Size { get; set; }
        public string Resolution { get; set; }
        public string ManufactureDate { get; set; }
        public string Serial { get; set; }
        public string Connection { get; set; }
        public string KindText => IsInternal ? "內建面板" : "外接螢幕";
    }

    public class BatteryVM : ObservableObject
    {
        private double? _charge;
        private string _status = "";
        public string Name { get; set; }
        public string Manufacturer { get; set; }
        public string Serial { get; set; }
        public string Chemistry { get; set; }
        public double DesignCapacity { get; set; }
        public double FullCapacity { get; set; }
        public int? CycleCount { get; set; }
        public string ManufactureDate { get; set; }
        public double? WearPercent { get; set; }
        public double HealthPercent => WearPercent.HasValue ? Math.Max(0, 100 - WearPercent.Value) : 0;
        public string WearText => WearPercent.HasValue ? $"{WearPercent.Value:0.0}%" : "--";
        public string HealthText => WearPercent.HasValue ? $"{HealthPercent:0.0}%" : "--";
        public Level WearLevel => !WearPercent.HasValue ? Level.Neutral : WearPercent < 20 ? Level.Good : WearPercent < 40 ? Level.Warn : Level.Bad;
        public string DesignText => DesignCapacity > 0 ? $"{DesignCapacity:N0} mWh" : "--";
        public string FullText => FullCapacity > 0 ? $"{FullCapacity:N0} mWh" : "--";
        public string CycleText => CycleCount.HasValue && CycleCount > 0 ? $"{CycleCount} 次" : "不支援";
        public double? Charge { get => _charge; set { if (Set(ref _charge, value)) OnPropertyChanged(nameof(ChargeText)); } }
        public string ChargeText => _charge.HasValue ? $"{_charge.Value:0}%" : "--";
        public string Status { get => _status; set => Set(ref _status, value); }
        public void Refresh() => OnPropertyChanged(string.Empty);
    }

    public class SecurityItem : ObservableObject
    {
        private string _state;
        private string _detail;
        private Level _level;
        public string Title { get; set; }
        public string IconKey { get; set; }
        public string State { get => _state; set => Set(ref _state, value); }
        public string Detail { get => _detail; set => Set(ref _detail, value); }
        public Level Level { get => _level; set => Set(ref _level, value); }
    }
}
