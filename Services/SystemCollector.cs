using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PCQuickInspect.Models;

namespace PCQuickInspect.Services
{
    internal class BoardInfo
    {
        public string SystemManufacturer { get; set; } = "";
        public string SystemModel { get; set; } = "";
        public string SystemSerial { get; set; } = "";
        public string BoardManufacturer { get; set; } = "";
        public string BoardProduct { get; set; } = "";
        public string BoardVersion { get; set; } = "";
        public string BiosVendor { get; set; } = "";
        public string BiosVersion { get; set; } = "";
        public string BiosDate { get; set; } = "";
        public string BiosMode { get; set; } = "";
        public bool IsLaptop { get; set; }
        public string ChassisText { get; set; } = "";
    }

    internal class OsInfo
    {
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Build { get; set; } = "";
        public string Arch { get; set; } = "";
        public string ComputerName { get; set; } = "";
        public string InstallDate { get; set; } = "";
    }

    internal static class SystemCollector
    {
        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        public static string Gb(double bytes, int dec = 0)
        {
            double gb = bytes / 1024.0 / 1024 / 1024;
            if (gb >= 1000) return $"{gb / 1024:0.##} TB";
            return dec == 0 ? $"{gb:0} GB" : $"{gb.ToString("0." + new string('#', dec))} GB";
        }

        public static string DiskSize(double bytes)
        {
            double gb = bytes / 1e9;
            return gb >= 1000 ? $"{gb / 1000:0.##} TB" : $"{gb:0} GB";
        }

        // ================= OS =================
        public static OsInfo GetOs()
        {
            var os = new OsInfo();
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string name = k?.GetValue("ProductName") as string ?? "Windows";
                    string build = k?.GetValue("CurrentBuild") as string ?? "";
                    int.TryParse(build, out int b);
                    if (b >= 22000) name = name.Replace("Windows 10", "Windows 11");
                    object ubr = k?.GetValue("UBR");
                    os.Name = name;
                    os.Version = k?.GetValue("DisplayVersion") as string ?? k?.GetValue("ReleaseId") as string ?? "";
                    os.Build = build + (ubr != null ? "." + ubr : "");
                }
            }
            catch { }
            os.Arch = Environment.Is64BitOperatingSystem ? "64 位元" : "32 位元";
            os.ComputerName = Environment.MachineName;
            var w = Wmi.Query("SELECT InstallDate FROM Win32_OperatingSystem").FirstOrDefault();
            var d = Wmi.ParseCimDate(w?.Str("InstallDate"));
            if (d.HasValue) os.InstallDate = d.Value.ToString("yyyy/MM/dd");
            return os;
        }

        // ================= CPU =================
        public static CpuVM GetCpu()
        {
            var vm = new CpuVM();
            string reg = null;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
                    reg = (k?.GetValue("ProcessorNameString") as string)?.Trim();
            }
            catch { }
            var procs = Wmi.Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed, SocketDesignation, L2CacheSize, L3CacheSize FROM Win32_Processor");
            var p = procs.FirstOrDefault();
            string name = reg ?? p?.Str("Name") ?? "未知處理器";
            vm.Name = Regex.Replace(name, @"\s{2,}", " ").Trim();
            if (p != null)
            {
                int cores = procs.Sum(x => x.Get<int>("NumberOfCores"));
                int threads = procs.Sum(x => x.Get<int>("NumberOfLogicalProcessors"));
                vm.CoresText = $"{cores} 核心 / {threads} 執行緒" + (procs.Count > 1 ? $"（{procs.Count} 顆 CPU）" : "");
                int mhz = p.Get<int>("MaxClockSpeed");
                vm.BaseClock = mhz > 0 ? $"{mhz / 1000.0:0.00} GHz" : "--";
                vm.Socket = p.Str("SocketDesignation");
                int l2 = p.Get<int>("L2CacheSize"), l3 = p.Get<int>("L3CacheSize");
                vm.Cache = (l2 > 0 ? $"L2 {(l2 >= 1024 ? $"{l2 / 1024.0:0.#} MB" : $"{l2} KB")}" : "") + (l3 > 0 ? $"  ·  L3 {l3 / 1024.0:0.#} MB" : "");
                string mfg = p.Str("Manufacturer");
                vm.Vendor = mfg.Contains("Intel") ? "Intel" : mfg.Contains("AMD") ? "AMD" : mfg;
            }
            if (string.IsNullOrEmpty(vm.Vendor))
                vm.Vendor = vm.Name.Contains("Intel") ? "Intel" : vm.Name.Contains("AMD") ? "AMD" : "";
            return vm;
        }

        // ================= Memory =================
        public static string MemTypeName(int t)
        {
            switch (t)
            {
                case 20: return "DDR"; case 21: return "DDR2"; case 24: return "DDR3"; case 26: return "DDR4";
                case 27: return "LPDDR"; case 28: return "LPDDR2"; case 29: return "LPDDR3"; case 30: return "LPDDR4";
                case 34: return "DDR5"; case 35: return "LPDDR5";
                default: return t > 0 ? $"類型 {t}" : "";
            }
        }

        private static string FormFactorName(int f)
        {
            switch (f) { case 8: return "DIMM"; case 12: return "SO-DIMM"; case 13: return "SRIMM"; case 11: return "RIMM"; case 7: return "板載"; default: return ""; }
        }

        private static string ChannelKey(string deviceLocator, string bankLabel)
        {
            string s = (deviceLocator + " | " + bankLabel).ToUpperInvariant();
            string ctrl = "";
            var mc = Regex.Match(s, @"CONTROLLER\s*(\d+)");
            if (mc.Success) ctrl = "C" + mc.Groups[1].Value;
            else
            {
                var mp = Regex.Match(s, @"\bP(\d)\s*CHANNEL");
                if (mp.Success) ctrl = "P" + mp.Groups[1].Value;
            }
            string[] patterns =
            {
                @"CHANNEL\s*([A-H])(?![A-Z])",
                @"\bCH(?:AN)?[\s_\-]*([A-H])(?![A-Z])",
                @"DIMM[\s_\-]*([A-H])\d",
                @"DDR\d?[\s_\-]+([A-H])\d",
                @"(?:^|[\s_\-])([A-H])\d(?:\b|_)",
                @"DIMM[\s_\-]*([A-H])\b",
            };
            foreach (var pat in patterns)
            {
                var m = Regex.Match(s, pat);
                if (m.Success) return ctrl + "-" + m.Groups[1].Value;
            }
            return string.IsNullOrEmpty(ctrl) ? null : ctrl;
        }

        public class MemoryRaw
        {
            public MemoryVM VM;
            public int SmbiosType;
            public int ConfiguredSpeed;
        }

        public static MemoryRaw GetMemory()
        {
            var vm = new MemoryVM();
            var raw = new MemoryRaw { VM = vm };
            var mods = Wmi.Query("SELECT * FROM Win32_PhysicalMemory");
            ulong total = 0;
            var modules = new List<MemoryModuleVM>();
            int type = 0, ff = 0;
            foreach (var m in mods)
            {
                ulong cap = m.Get<ulong>("Capacity");
                if (cap == 0) continue;
                total += cap;
                int t = m.Get<int>("SMBIOSMemoryType");
                if (t == 0 || t == 2) t = m.Get<int>("MemoryType");
                if (type == 0) type = t;
                if (ff == 0) ff = m.Get<int>("FormFactor");
                int cfg = m.Get<int>("ConfiguredClockSpeed");
                int rated = m.Get<int>("Speed");
                string loc = m.Str("DeviceLocator"), bank = m.Str("BankLabel");
                var mv = new MemoryModuleVM
                {
                    Slot = string.IsNullOrEmpty(loc) ? bank : loc,
                    CapacityBytes = cap,
                    Capacity = Gb(cap),
                    Manufacturer = CleanMfg(m.Str("Manufacturer")),
                    PartNumber = m.Str("PartNumber"),
                    Serial = m.Str("SerialNumber"),
                    ConfiguredSpeed = cfg > 0 ? cfg : rated,
                    RatedSpeed = rated,
                    TypeText = MemTypeName(t),
                    ChannelKey = ChannelKey(loc, bank),
                };
                modules.Add(mv);
            }
            raw.SmbiosType = type;
            vm.Modules = modules;
            vm.TotalText = total > 0 ? Gb(total) : "--";
            vm.TypeText = (MemTypeName(type) + " " + FormFactorName(ff)).Trim();
            int speed = modules.Count > 0 ? modules.Min(x => x.ConfiguredSpeed) : 0;
            raw.ConfiguredSpeed = speed;
            vm.SpeedText = speed > 0 ? $"{speed} MT/s" : "--";
            vm.RealClockText = speed > 0 ? $"實際時脈 {speed / 2} MHz" : "";

            try
            {
                var ms = new Native.MEMORYSTATUSEX();
                if (Native.GlobalMemoryStatusEx(ms)) vm.UsableText = $"可用 {Gb(ms.ullTotalPhys, 1)}";
            }
            catch { }

            int slots = Wmi.Query("SELECT MemoryDevices FROM Win32_PhysicalMemoryArray").Sum(x => x.Get<int>("MemoryDevices"));
            vm.SlotsText = slots > 0 ? $"已使用 {modules.Count} / {slots} 插槽" : $"已安裝 {modules.Count} 條";

            // 通道判斷
            int n = modules.Count;
            if (n == 0) { vm.ChannelText = "--"; }
            else
            {
                var keys = modules.Select(x => x.ChannelKey).ToList();
                if (keys.All(k => k != null))
                {
                    var groups = modules.GroupBy(x => x.ChannelKey).ToList();
                    int ch = groups.Count;
                    vm.ChannelText = ChannelName(ch);
                    var caps = groups.Select(g => g.Aggregate(0UL, (s, x) => s + x.CapacityBytes)).Distinct().ToList();
                    if (ch >= 2 && caps.Count > 1)
                    {
                        vm.ChannelText += "（非對稱 Flex）";
                        vm.ChannelLevel = Level.Warn;
                        vm.ChannelDetail = "各通道容量不同，部分容量以單通道運作";
                    }
                    else vm.ChannelLevel = ch >= 2 ? Level.Good : Level.Warn;
                    if (string.IsNullOrEmpty(vm.ChannelDetail))
                        vm.ChannelDetail = ch == 1 ? (n == 1 ? "僅安裝 1 條記憶體，建議成對安裝以啟用雙通道" : "記憶體裝在同一通道，建議調整插槽位置") : "依插槽通道配置判斷";
                    if (ch == 1 && type == 34 && n == 1) vm.ChannelDetail = "單條 DDR5（內含 2×32bit 子通道，仍屬單通道）";
                }
                else
                {
                    if (n == 1) { vm.ChannelText = "單通道"; vm.ChannelLevel = Level.Warn; vm.ChannelDetail = "僅安裝 1 條記憶體"; }
                    else if (n % 2 == 0) { vm.ChannelText = "雙通道（推測）"; vm.ChannelLevel = Level.Good; vm.ChannelDetail = "BIOS 未提供通道標示，依模組數量推測"; }
                    else { vm.ChannelText = "混合 / 非對稱（推測）"; vm.ChannelLevel = Level.Warn; vm.ChannelDetail = "模組數量為奇數"; }
                }
                bool soldered = ff == 7 || type == 27 || type == 28 || type == 29 || type == 30 || type == 35;
                if (soldered && vm.ChannelLevel != Level.Good) vm.ChannelDetail += "（LPDDR 板載記憶體為多通道設計）";
            }
            return raw;
        }

        private static string ChannelName(int ch) => ch == 1 ? "單通道" : ch == 2 ? "雙通道" : ch == 3 ? "三通道" : ch == 4 ? "四通道" : $"{ch} 通道";

        private static string CleanMfg(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["80AD"] = "SK hynix", ["80CE"] = "Samsung", ["802C"] = "Micron", ["859B"] = "Crucial", ["0198"] = "Kingston", ["04CB"] = "ADATA",
                ["CE00"] = "Samsung", ["AD00"] = "SK hynix", ["2C00"] = "Micron", ["9801"] = "Kingston", ["029E"] = "Corsair", ["04F1"] = "Toshiba",
                ["CB04"] = "ADATA", ["4304"] = "Ramaxel", ["0443"] = "Ramaxel", ["8551"] = "Qimonda", ["0D9B"] = "Crucial", ["9E02"] = "Corsair",
                ["F1"] = "Toshiba", ["0B"] = "Nanya", ["830B"] = "Nanya", ["0E"] = "Kingmax", ["04EF"] = "Team Group", ["EF04"] = "Team Group",
                ["0710"] = "G.Skill", ["CD04"] = "G.Skill", ["04CD"] = "G.Skill", ["8C6C"] = "Lexar"
            };
            var key = s.Replace("0x", "").Trim();
            if (key.Length >= 4 && map.TryGetValue(key.Substring(0, 4), out var v)) return v;
            return map.TryGetValue(key, out var v2) ? v2 : s;
        }

        // ================= GPU =================
        private const string DisplayClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

        public static List<GpuVM> GetGpus()
        {
            var list = new List<GpuVM>();
            foreach (var g in Wmi.Query("SELECT Name, DriverVersion, DriverDate, PNPDeviceID, AdapterRAM, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate, AdapterCompatibility FROM Win32_VideoController"))
            {
                string pnp = g.Str("PNPDeviceID");
                string name = g.Str("Name");
                if (!(pnp.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) || pnp.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase))) continue;
                if (name.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Basic Render", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                var vm = new GpuVM { Name = name, PnpId = pnp, DriverVersion = g.Str("DriverVersion") };
                var dd = Wmi.ParseCimDate(g.Str("DriverDate"));
                vm.DriverDate = dd.HasValue ? dd.Value.ToString("yyyy/MM/dd") : "--";
                string up = (name + " " + g.Str("AdapterCompatibility")).ToUpperInvariant();
                vm.Vendor = up.Contains("NVIDIA") ? "NVIDIA" : (up.Contains("AMD") || up.Contains("RADEON") || up.Contains("ATI")) ? "AMD" : up.Contains("INTEL") ? "Intel" : g.Str("AdapterCompatibility");
                int hr = g.Get<int>("CurrentHorizontalResolution"), vr = g.Get<int>("CurrentVerticalResolution"), rr = g.Get<int>("CurrentRefreshRate");
                vm.Resolution = hr > 0 ? $"{hr} × {vr}" + (rr > 1 ? $" @ {rr} Hz" : "") : "";

                long vram = 0;
                string radeonVer = null, intelVer = null;
                try
                {
                    using (var cls = Registry.LocalMachine.OpenSubKey(DisplayClass))
                    {
                        foreach (var sub in cls?.GetSubKeyNames() ?? new string[0])
                        {
                            if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                            using (var k = cls.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string match = (k.GetValue("MatchingDeviceId") as string ?? "").ToLowerInvariant();
                                string desc = k.GetValue("DriverDesc") as string ?? "";
                                if (!(match.Length > 0 && pnp.ToLowerInvariant().StartsWith(match)) && !string.Equals(desc, name, StringComparison.OrdinalIgnoreCase)) continue;
                                object q = k.GetValue("HardwareInformation.qwMemorySize");
                                if (q is long ql) vram = ql;
                                else if (q is byte[] qb && qb.Length >= 8) vram = BitConverter.ToInt64(qb, 0);
                                if (vram <= 0)
                                {
                                    object ms = k.GetValue("HardwareInformation.MemorySize");
                                    if (ms is int mi) vram = (uint)mi;
                                    else if (ms is byte[] mb && mb.Length >= 4) vram = BitConverter.ToUInt32(mb, 0);
                                }
                                radeonVer = k.GetValue("RadeonSoftwareVersion") as string;
                                intelVer = k.GetValue("DriverVersion") as string;
                                break;
                            }
                        }
                    }
                }
                catch { }
                if (vram <= 0) vram = g.Get<uint>("AdapterRAM");
                vm.Vram = vram > 0 ? (vram >= 1L << 30 ? $"{vram / (double)(1L << 30):0.#} GB" : $"{vram / (1 << 20)} MB") : "--";

                vm.DriverFriendly = FriendlyDriver(vm.Vendor, vm.DriverVersion, radeonVer);
                vm.IsIntegrated = IsIntegratedGpu(vm.Vendor, name, vram);
                list.Add(vm);
            }
            return list.OrderBy(x => x.IsIntegrated).ToList();
        }

        private static bool IsIntegratedGpu(string vendor, string name, long vram)
        {
            string n = name.ToUpperInvariant();
            if (vendor == "Intel") return !Regex.IsMatch(n, @"ARC\(TM\)\s*[AB]\d{3}|ARC\s+[AB]\d{3}|ARC PRO");
            if (vendor == "AMD") return !Regex.IsMatch(n, @"\bRX\b|RX\s?\d|PRO W|FIREPRO|VEGA 56|VEGA 64|RADEON VII|R9|R7 \d{3}|HD \d{4}");
            return false;
        }

        public static string FriendlyDriver(string vendor, string ver, string radeon)
        {
            if (string.IsNullOrEmpty(ver)) return "--";
            try
            {
                if (vendor == "NVIDIA")
                {
                    var parts = ver.Split('.');
                    if (parts.Length == 4)
                    {
                        string s = parts[2] + parts[3].PadLeft(4, '0');
                        s = s.Substring(s.Length - 5);
                        return $"NVIDIA {s.Substring(0, 3)}.{s.Substring(3)}";
                    }
                }
                if (vendor == "AMD")
                    return !string.IsNullOrEmpty(radeon) ? $"AMD Adrenalin {radeon}" : "AMD 驅動";
                if (vendor == "Intel") return $"Intel {ver}";
            }
            catch { }
            return ver;
        }

        // ================= Disks (static info) =================
        public static List<DiskVM> GetDisks()
        {
            var list = new List<DiskVM>();
            var reliab = new Dictionary<string, System.Management.ManagementBaseObject>();
            foreach (var r in Wmi.Query("SELECT * FROM MSFT_StorageReliabilityCounter", @"root\Microsoft\Windows\Storage"))
                reliab[r.Str("DeviceId")] = r;

            foreach (var d in Wmi.Query("SELECT * FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage"))
            {
                var vm = new DiskVM
                {
                    DeviceId = d.Str("DeviceId"),
                    Model = d.Str("FriendlyName"),
                    Serial = d.Str("SerialNumber"),
                    Firmware = d.Str("FirmwareVersion"),
                };
                ulong size = d.Get<ulong>("Size");
                vm.Capacity = size > 0 ? DiskSize(size) : "--";
                int media = d.Get<int>("MediaType");
                int bus = d.Get<int>("BusType");
                string busName = bus == 17 ? "NVMe" : bus == 11 ? "SATA" : bus == 7 ? "USB" : bus == 8 ? "RAID" : bus == 10 ? "SAS" : bus == 3 ? "ATA" : bus == 12 ? "SD" : bus == 13 ? "MMC" : bus == 15 ? "檔案備份" : bus == 18 ? "SCM" : bus == 19 ? "UFS" : "其他";
                vm.IsSsd = media == 4 || bus == 17 || bus == 19;
                string mediaName = media == 4 ? "SSD" : media == 3 ? "HDD" : media == 5 ? "SCM" : (bus == 17 ? "SSD" : "");
                vm.TypeText = $"{busName} {mediaName}".Trim();
                int hs = d.Get<int>("HealthStatus", -1);
                vm.SmartStatus = hs == 0 ? "良好" : hs == 1 ? "警告" : hs == 2 ? "不良" : "未知";

                if (reliab.TryGetValue(vm.DeviceId, out var r))
                {
                    int temp = r.Get<int>("Temperature");
                    if (temp > 0 && temp < 120) vm.Temperature = temp;
                    int wear = r.Get<int>("Wear", -1);
                    if (wear >= 0 && wear <= 100 && vm.IsSsd)
                    {
                        // Windows 的 Wear 為「已使用壽命 %」，0 可能代表不支援；先記錄，之後由 SMART 資料覆蓋
                        vm.Health = 100 - wear;
                    }
                    long poh = r.Get<long>("PowerOnHours");
                    if (poh > 0) vm.PowerOn = $"{poh:N0} 小時";
                }
                list.Add(vm);
            }
            // 依 DeviceId (磁碟編號) 排序
            return list.OrderBy(x => int.TryParse(x.DeviceId, out var i) ? i : 99).ToList();
        }

        public static void EvaluateDiskHealth(DiskVM d)
        {
            if (d.Health.HasValue)
            {
                double h = d.Health.Value;
                d.HealthText = $"{h:0}%";
                d.HealthLevel = h >= 80 ? Level.Good : h >= 50 ? Level.Warn : Level.Bad;
                if (d.SmartStatus == "不良") d.HealthLevel = Level.Bad;
            }
            else
            {
                d.HealthText = d.SmartStatus;
                d.HealthLevel = d.SmartStatus == "良好" ? Level.Good : d.SmartStatus == "警告" ? Level.Warn : d.SmartStatus == "不良" ? Level.Bad : Level.Neutral;
            }
        }

        // ================= Board / BIOS =================
        public static BoardInfo GetBoard()
        {
            var b = new BoardInfo();
            var cs = Wmi.Query("SELECT Manufacturer, Model, PCSystemType, SystemFamily FROM Win32_ComputerSystem").FirstOrDefault();
            if (cs != null)
            {
                b.SystemManufacturer = CleanOemPlaceholder(cs.Str("Manufacturer"));
                b.SystemModel = CleanOemPlaceholder(cs.Str("Model"));
                int pct = cs.Get<int>("PCSystemType");
                if (pct == 2) b.IsLaptop = true;
            }
            var csp = Wmi.Query("SELECT IdentifyingNumber, Version FROM Win32_ComputerSystemProduct").FirstOrDefault();
            if (csp != null)
            {
                string ver = CleanOemPlaceholder(csp.Str("Version"));
                // Lenovo 的 Model 是機型代碼，Version 才是易讀名稱
                if (b.SystemManufacturer.ToUpperInvariant().Contains("LENOVO") && !string.IsNullOrWhiteSpace(ver)) b.SystemModel = $"{ver}（{b.SystemModel}）";
            }
            var bb = Wmi.Query("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard").FirstOrDefault();
            if (bb != null) { b.BoardManufacturer = bb.Str("Manufacturer"); b.BoardProduct = bb.Str("Product"); b.BoardVersion = bb.Str("Version"); }
            var bios = Wmi.Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate, SerialNumber FROM Win32_BIOS").FirstOrDefault();
            if (bios != null)
            {
                b.BiosVendor = bios.Str("Manufacturer");
                b.BiosVersion = bios.Str("SMBIOSBIOSVersion");
                var d = Wmi.ParseCimDate(bios.Str("ReleaseDate"));
                b.BiosDate = d.HasValue ? d.Value.ToString("yyyy/MM/dd") : "--";
                b.SystemSerial = bios.Str("SerialNumber");
            }
            try
            {
                if (Native.GetFirmwareType(out var ft))
                    b.BiosMode = ft == Native.FirmwareType.Uefi ? "UEFI" : ft == Native.FirmwareType.Bios ? "Legacy (CSM)" : "未知";
            }
            catch { b.BiosMode = "未知"; }

            var enc = Wmi.Query("SELECT ChassisTypes FROM Win32_SystemEnclosure").FirstOrDefault();
            if (enc?["ChassisTypes"] is ushort[] types && types.Length > 0)
            {
                int[] laptop = { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
                if (types.Any(t => laptop.Contains(t))) b.IsLaptop = true;
                b.ChassisText = ChassisName(types[0]);
            }
            return b;
        }

        private static string CleanOemPlaceholder(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            string u = s.Trim().ToUpperInvariant();
            if (u == "SYSTEM PRODUCT NAME" || u == "SYSTEM MANUFACTURER" || u == "TO BE FILLED BY O.E.M." ||
                u == "DEFAULT STRING" || u == "NOT SPECIFIED" || u == "NONE" || u == "SKU")
                return "";
            return s.Trim();
        }

        private static string ChassisName(int t)
        {
            switch (t)
            {
                case 3: case 4: case 5: case 6: case 7: case 15: case 16: case 35: return "桌上型";
                case 8: case 9: case 10: case 14: return "筆記型電腦";
                case 11: return "手持裝置";
                case 13: return "一體機 (AIO)";
                case 17: case 23: case 28: return "伺服器";
                case 30: return "平板";
                case 31: case 32: return "二合一 / 可翻轉";
                case 36: return "迷你電腦";
                default: return "";
            }
        }

        // ================= Security =================
        public static List<SecurityItem> GetSecurity(string cpuVendor)
        {
            var items = new List<SecurityItem>();

            // --- 安全開機 ---
            var sb = new SecurityItem { Title = "安全開機 Secure Boot", IconKey = "IconShield" };
            Native.FirmwareType ft = Native.FirmwareType.Unknown;
            try { Native.GetFirmwareType(out ft); } catch { }
            int? sbVal = null;
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                {
                    var v = k?.GetValue("UEFISecureBootEnabled");
                    if (v != null) sbVal = Convert.ToInt32(v);
                }
            }
            catch { }
            if (ft == Native.FirmwareType.Bios) { sb.State = "不支援"; sb.Detail = "目前為 Legacy BIOS 開機模式"; sb.Level = Level.Bad; }
            else if (sbVal == 1) { sb.State = "已開啟"; sb.Detail = "UEFI 安全開機啟用中"; sb.Level = Level.Good; }
            else if (sbVal == 0) { sb.State = "未開啟"; sb.Detail = "UEFI 模式，但 BIOS 中未啟用 Secure Boot"; sb.Level = Level.Bad; }
            else { sb.State = "未知"; sb.Detail = "無法讀取狀態"; sb.Level = Level.Neutral; }
            items.Add(sb);

            // --- TPM ---
            var tpm = new SecurityItem { Title = "信賴平台模組 TPM", IconKey = "IconChipLock" };
            bool done = false;
            var w = Wmi.Query("SELECT * FROM Win32_Tpm", @"root\CIMV2\Security\MicrosoftTpm").FirstOrDefault();
            if (w != null)
            {
                bool enabled = w.Get<bool>("IsEnabled_InitialValue");
                bool activated = w.Get<bool>("IsActivated_InitialValue");
                string spec = w.Str("SpecVersion");
                string ver = spec.Split(',').FirstOrDefault()?.Trim() ?? "";
                string mfr = w.Str("ManufacturerIdTxt").Trim();
                string mfrName = TpmVendor(mfr, cpuVendor);
                tpm.State = enabled && activated ? "已開啟" : enabled ? "已啟用（未啟動）" : "已停用";
                tpm.Detail = $"TPM {ver}" + (string.IsNullOrEmpty(mfrName) ? "" : $" · {mfrName}") + (string.IsNullOrEmpty(w.Str("ManufacturerVersion")) ? "" : $" · 韌體 {w.Str("ManufacturerVersion")}");
                tpm.Level = enabled && activated ? (ver.StartsWith("2") ? Level.Good : Level.Warn) : Level.Bad;
                done = true;
            }
            if (!done)
            {
                try
                {
                    var info = new Native.TPM_DEVICE_INFO();
                    uint hr = Native.Tbsi_GetDeviceInfo((uint)System.Runtime.InteropServices.Marshal.SizeOf(info), ref info);
                    if (hr == 0)
                    {
                        string ver = info.tpmVersion == 2 ? "2.0" : info.tpmVersion == 1 ? "1.2" : "?";
                        tpm.State = "已開啟";
                        tpm.Detail = $"TPM {ver}" + (IsAdmin() ? "" : "（以系統管理員執行可看詳細資訊）");
                        tpm.Level = info.tpmVersion == 2 ? Level.Good : Level.Warn;
                    }
                    else
                    {
                        tpm.State = "未偵測到";
                        tpm.Detail = cpuVendor == "AMD" ? "請至 BIOS 開啟 AMD fTPM" : cpuVendor == "Intel" ? "請至 BIOS 開啟 Intel PTT" : "請至 BIOS 開啟 TPM";
                        tpm.Level = Level.Bad;
                    }
                }
                catch { tpm.State = "未知"; tpm.Detail = "無法查詢 TPM"; tpm.Level = Level.Neutral; }
            }
            items.Add(tpm);

            // --- 虛擬化 / 模擬支援 ---
            var vt = new SecurityItem { Title = "虛擬化 / 模擬支援 (" + (cpuVendor == "AMD" ? "AMD-V / SVM" : cpuVendor == "Intel" ? "Intel VT-x" : "VT") + ")", IconKey = "IconLayers" };
            var cs = Wmi.Query("SELECT HypervisorPresent FROM Win32_ComputerSystem").FirstOrDefault();
            bool hv = cs?.Get<bool>("HypervisorPresent") ?? false;
            var pr = Wmi.Query("SELECT VirtualizationFirmwareEnabled, SecondLevelAddressTranslationExtensions FROM Win32_Processor").FirstOrDefault();
            bool fw = pr?.Get<bool>("VirtualizationFirmwareEnabled") ?? false;
            bool featurePresent = false;
            try { featurePresent = Native.IsProcessorFeaturePresent(Native.PF_VIRT_FIRMWARE_ENABLED); } catch { }
            if (hv) { vt.State = "已開啟"; vt.Detail = "Hypervisor 執行中（Hyper-V / WSL2 / VBS）"; vt.Level = Level.Good; }
            else if (fw || featurePresent) { vt.State = "已開啟"; vt.Detail = "BIOS 已啟用虛擬化"; vt.Level = Level.Good; }
            else { vt.State = "未開啟"; vt.Detail = cpuVendor == "AMD" ? "請至 BIOS 開啟 SVM Mode" : "請至 BIOS 開啟 Intel Virtualization Technology"; vt.Level = Level.Bad; }
            items.Add(vt);

            // --- 記憶體完整性 / VBS ---
            var vbs = new SecurityItem { Title = "核心隔離 / 記憶體完整性", IconKey = "IconLock" };
            var dg = Wmi.Query("SELECT * FROM Win32_DeviceGuard", @"root\Microsoft\Windows\DeviceGuard").FirstOrDefault();
            if (dg != null)
            {
                int vbsStatus = dg.Get<int>("VirtualizationBasedSecurityStatus");
                bool hvci = false;
                if (dg["SecurityServicesRunning"] is uint[] run) hvci = run.Contains(2u);
                else if (dg["SecurityServicesRunning"] is int[] runi) hvci = runi.Contains(2);
                vbs.State = hvci ? "已開啟" : "未開啟";
                vbs.Detail = "VBS：" + (vbsStatus == 2 ? "執行中" : vbsStatus == 1 ? "已啟用未執行" : "未啟用") + (hvci ? " · HVCI 執行中" : "");
                vbs.Level = hvci ? Level.Good : Level.Neutral;
            }
            else { vbs.State = "未知"; vbs.Detail = "無法查詢"; vbs.Level = Level.Neutral; }
            items.Add(vbs);

            return items;
        }

        private static string TpmVendor(string id, string cpuVendor)
        {
            switch (id.ToUpperInvariant())
            {
                case "INTC": return "Intel PTT（韌體 TPM）";
                case "AMD": return "AMD fTPM（韌體 TPM）";
                case "IFX": return "Infineon";
                case "NTC": return "Nuvoton";
                case "STM": return "STMicro";
                case "MSFT": return "Microsoft Pluton";
                case "ATML": return "Atmel";
                case "NTZ": return "Nationz";
                case "QCOM": return "Qualcomm";
                default: return id;
            }
        }

        // ================= Battery =================
        public static List<BatteryVM> GetBatteries()
        {
            var list = new List<BatteryVM>();
            var stat = Wmi.Query("SELECT * FROM BatteryStaticData", @"root\wmi");
            var full = Wmi.Query("SELECT * FROM BatteryFullChargedCapacity", @"root\wmi");
            var cyc = Wmi.Query("SELECT * FROM BatteryCycleCount", @"root\wmi");
            var status = Wmi.Query("SELECT * FROM BatteryStatus", @"root\wmi");

            foreach (var s in stat)
            {
                string inst = s.Str("InstanceName");
                var vm = new BatteryVM
                {
                    Name = s.Str("DeviceName"),
                    Manufacturer = s.Str("ManufactureName"),
                    Serial = s.Str("SerialNumber"),
                    DesignCapacity = s.Get<uint>("DesignedCapacity"),
                    Chemistry = ChemName(s.Get<uint>("Chemistry")),
                };
                string md = s.Str("ManufactureDate");
                vm.ManufactureDate = ParseBatteryDate(md);
                var f = full.FirstOrDefault(x => x.Str("InstanceName") == inst);
                if (f != null) vm.FullCapacity = f.Get<uint>("FullChargedCapacity");
                var c = cyc.FirstOrDefault(x => x.Str("InstanceName") == inst);
                if (c != null) vm.CycleCount = (int)c.Get<uint>("CycleCount");
                var st = status.FirstOrDefault(x => x.Str("InstanceName") == inst);
                if (st != null)
                {
                    double rem = st.Get<uint>("RemainingCapacity");
                    if (vm.FullCapacity > 0) vm.Charge = Math.Min(100, rem / vm.FullCapacity * 100);
                    vm.Status = st.Get<bool>("Charging") ? "充電中" : st.Get<bool>("PowerOnline") ? "已接電源" : "使用電池中";
                }
                if (vm.DesignCapacity > 0 && vm.FullCapacity > 0)
                    vm.WearPercent = Math.Max(0, (1 - vm.FullCapacity / vm.DesignCapacity) * 100);
                list.Add(vm);
            }

            if (list.Count == 0)
            {
                // 後備：Win32_Battery
                foreach (var b in Wmi.Query("SELECT * FROM Win32_Battery"))
                {
                    var vm = new BatteryVM { Name = b.Str("Name"), Manufacturer = "", Serial = b.Str("DeviceID"), Chemistry = ChemFromWin32(b.Get<int>("Chemistry")) };
                    vm.Charge = b.Get<int>("EstimatedChargeRemaining");
                    vm.Status = b.Get<int>("BatteryStatus") == 2 ? "已接電源" : "使用電池中";
                    list.Add(vm);
                }
            }
            return list;
        }

        private static string ParseBatteryDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "--";
            var d = Wmi.ParseCimDate(s);
            if (d.HasValue && d.Value.Year > 1990) return d.Value.ToString("yyyy/MM/dd");
            return "--";
        }

        private static string ChemName(uint code)
        {
            if (code == 0) return "--";
            var bytes = BitConverter.GetBytes(code);
            string s = new string(bytes.Where(b => b >= 0x20 && b < 0x7F).Select(b => (char)b).ToArray()).Trim().ToUpperInvariant();
            if (s.StartsWith("LI") && s.Contains("P")) return "鋰聚合物 (Li-Po)";
            if (s.StartsWith("LI")) return "鋰離子 (Li-ion)";
            if (s.StartsWith("NIMH") || s.StartsWith("NIMH")) return "鎳氫 (NiMH)";
            if (s.StartsWith("NICD")) return "鎳鎘 (NiCd)";
            if (s.StartsWith("PB")) return "鉛酸";
            return s;
        }

        private static string ChemFromWin32(int c)
        {
            switch (c) { case 3: return "鉛酸"; case 4: return "鎳鎘 (NiCd)"; case 5: return "鎳氫 (NiMH)"; case 6: return "鋰離子 (Li-ion)"; case 8: return "鋰聚合物 (Li-Po)"; default: return "--"; }
        }
    }
}
