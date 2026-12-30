using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using PCQuickInspect.Models;

namespace PCQuickInspect.Services
{
    /// <summary>封裝 LibreHardwareMonitorLib 進行即時溫度、負載、SSD 健康度、SPD 時序與電池感測器讀取</summary>
    internal sealed class HardwareMonitorService : IDisposable
    {
        private Computer _computer;
        private readonly object _sync = new object();
        private bool _opened;
        private bool _spdLoaded;

        public bool IsPawnIoInstalled
        {
            get
            {
                try { return PawnIo.IsInstalled; }
                catch { return false; }
            }
        }

        public string InitError { get; private set; } = "";

        public void Open()
        {
            lock (_sync)
            {
                if (_opened) return;
                try
                {
                    _computer = new Computer
                    {
                        IsCpuEnabled = true,
                        IsGpuEnabled = true,
                        IsMemoryEnabled = true,
                        IsStorageEnabled = true,
                        IsBatteryEnabled = true,
                        IsMotherboardEnabled = false,
                        IsControllerEnabled = false,
                        IsNetworkEnabled = false,
                        IsPsuEnabled = false,
                    };
                    _computer.Open();
                    _opened = true;
                }
                catch (Exception ex)
                {
                    InitError = ex.Message;
                }
            }
        }

        public void UpdateSensors(
            CpuVM cpu,
            SystemCollector.MemoryRaw memRaw,
            List<GpuVM> gpus,
            List<DiskVM> disks,
            List<BatteryVM> batteries)
        {
            lock (_sync)
            {
                if (_opened && _computer != null)
                {
                    foreach (var hw in _computer.Hardware)
                    {
                        try
                        {
                            hw.Update();
                            foreach (var sub in hw.SubHardware)
                            {
                                try { sub.Update(); } catch { }
                            }
                        }
                        catch { }
                    }

                    UpdateCpu(cpu);
                    UpdateGpus(gpus);
                    UpdateDisks(disks);
                    UpdateMemory(memRaw);
                    UpdateBatteries(batteries);
                }
                else
                {
                    // 無 LHM 時仍補齊記憶體推測 CL 與磁碟健康文字
                    FallbackMemoryCl(memRaw);
                    if (disks != null) foreach (var d in disks) SystemCollector.EvaluateDiskHealth(d);
                }

                // 若 CPU 溫度未由 PawnIO 讀到，嘗試 ACPI 熱感測器備援
                if (cpu != null && !cpu.Temperature.HasValue)
                {
                    var acpi = ReadAcpiCpuTemp();
                    if (acpi.HasValue)
                    {
                        cpu.Temperature = acpi.Value;
                        cpu.TempSource = "ACPI 熱感測器（備援）";
                    }
                    else if (string.IsNullOrEmpty(cpu.TempSource))
                    {
                        cpu.TempSource = !SystemCollector.IsAdmin()
                            ? "需以系統管理員執行"
                            : !IsPawnIoInstalled
                                ? "需安裝 PawnIO 驅動"
                                : "此平台未回報感測器";
                    }
                }
            }
        }

        private IEnumerable<ISensor> AllSensors(IHardware hw)
        {
            foreach (var s in hw.Sensors) yield return s;
            foreach (var sub in hw.SubHardware)
                foreach (var s in sub.Sensors) yield return s;
        }

        private void UpdateCpu(CpuVM cpu)
        {
            if (cpu == null) return;
            var hw = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
            if (hw == null) return;

            var sensors = AllSensors(hw).ToList();

            // 溫度：依優先序選取封裝 / Tctl/Tdie / 平均核心
            var temps = sensors
                .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 1 && s.Value.Value < 130)
                .ToList();

            ISensor chosenTemp =
                temps.FirstOrDefault(s => s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase)) ??
                temps.FirstOrDefault(s => s.Name.IndexOf("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) >= 0) ??
                temps.FirstOrDefault(s => s.Name.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0) ??
                temps.FirstOrDefault(s => s.Name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0) ??
                temps.FirstOrDefault(s => s.Name.IndexOf("Core Average", StringComparison.OrdinalIgnoreCase) >= 0) ??
                temps.FirstOrDefault(s => s.Name.IndexOf("Core Max", StringComparison.OrdinalIgnoreCase) >= 0) ??
                temps.FirstOrDefault();

            if (chosenTemp?.Value != null)
            {
                cpu.Temperature = chosenTemp.Value.Value;
                cpu.TempSource = TranslateSensorName(chosenTemp.Name);
            }

            var totalLoad = sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue)
                         ?? sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Value.HasValue);
            if (totalLoad?.Value != null) cpu.Load = totalLoad.Value.Value;

            var clocks = sensors
                .Where(s => s.SensorType == SensorType.Clock && s.Value.HasValue && s.Value.Value > 300
                            && s.Name.IndexOf("Bus", StringComparison.OrdinalIgnoreCase) < 0)
                .Select(s => (double)s.Value.Value)
                .ToList();
            if (clocks.Count > 0) cpu.Clock = clocks.Max();

            var power = sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue && s.Value.Value > 0.1f)
                     ?? sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && s.Value.HasValue && s.Value.Value > 0.1f);
            if (power?.Value != null) cpu.Power = power.Value.Value;
        }

        private void UpdateGpus(List<GpuVM> gpus)
        {
            if (gpus == null || gpus.Count == 0) return;
            var gpuHws = _computer.Hardware
                .Where(h => h.HardwareType == HardwareType.GpuNvidia || h.HardwareType == HardwareType.GpuAmd || h.HardwareType == HardwareType.GpuIntel)
                .ToList();
            if (gpuHws.Count == 0) return;

            var used = new HashSet<IHardware>();
            foreach (var g in gpus)
            {
                var hw = MatchGpu(g, gpuHws, used);
                if (hw == null) continue;
                used.Add(hw);

                var sensors = AllSensors(hw).ToList();
                var temps = sensors
                    .Where(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 1 && s.Value.Value < 130)
                    .ToList();

                var coreTemp = temps.FirstOrDefault(s => s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                            ?? temps.FirstOrDefault(s => s.Name.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) < 0
                                                      && s.Name.IndexOf("Memory", StringComparison.OrdinalIgnoreCase) < 0)
                            ?? temps.FirstOrDefault();
                if (coreTemp?.Value != null) g.Temperature = coreTemp.Value.Value;

                var hotTemp = temps.FirstOrDefault(s => s.Name.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0);
                if (hotTemp?.Value != null) g.HotSpot = hotTemp.Value.Value;

                var load = sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) && s.Value.HasValue)
                        ?? sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name.IndexOf("D3D 3D", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue)
                        ?? sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Value.HasValue);
                if (load?.Value != null) g.Load = load.Value.Value;
            }
        }

        private static IHardware MatchGpu(GpuVM g, List<IHardware> hws, HashSet<IHardware> used)
        {
            var avail = hws.Where(h => !used.Contains(h)).ToList();
            string gNorm = Normalize(g.Name);
            var exact = avail.FirstOrDefault(h => Normalize(h.Name) == gNorm);
            if (exact != null) return exact;
            var contains = avail.FirstOrDefault(h =>
            {
                string hn = Normalize(h.Name);
                return hn.Contains(gNorm) || gNorm.Contains(hn);
            });
            if (contains != null) return contains;
            // 同廠牌唯一配對
            return avail.FirstOrDefault(h =>
                (g.Vendor == "NVIDIA" && h.HardwareType == HardwareType.GpuNvidia) ||
                (g.Vendor == "AMD" && h.HardwareType == HardwareType.GpuAmd) ||
                (g.Vendor == "Intel" && h.HardwareType == HardwareType.GpuIntel));
        }

        private void UpdateDisks(List<DiskVM> disks)
        {
            if (disks == null || disks.Count == 0) return;
            var storageHws = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Storage).ToList();
            var used = new HashSet<IHardware>();

            foreach (var d in disks)
            {
                var hw = MatchDisk(d, storageHws, used);
                if (hw != null)
                {
                    used.Add(hw);
                    var sensors = AllSensors(hw).ToList();

                    // 溫度
                    var temp = sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 1 && s.Value.Value < 120 && s.Name.Equals("Temperature", StringComparison.OrdinalIgnoreCase))
                            ?? sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 1 && s.Value.Value < 120);
                    if (temp?.Value != null) d.Temperature = temp.Value.Value;

                    // 健康度 (Remaining Life / Percentage Used / Available Spare)
                    var levels = sensors.Where(s => s.SensorType == SensorType.Level && s.Value.HasValue).ToList();
                    var remLife = levels.FirstOrDefault(s => s.Name.IndexOf("Remaining Life", StringComparison.OrdinalIgnoreCase) >= 0)
                               ?? levels.FirstOrDefault(s => s.Name.IndexOf("Life", StringComparison.OrdinalIgnoreCase) >= 0 && s.Name.IndexOf("Used", StringComparison.OrdinalIgnoreCase) < 0);
                    var pctUsed = levels.FirstOrDefault(s => s.Name.IndexOf("Percentage Used", StringComparison.OrdinalIgnoreCase) >= 0)
                               ?? levels.FirstOrDefault(s => s.Name.IndexOf("Wear", StringComparison.OrdinalIgnoreCase) >= 0);
                    var spare = levels.FirstOrDefault(s => s.Name.IndexOf("Available Spare", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (remLife?.Value != null && remLife.Value.Value >= 0 && remLife.Value.Value <= 100)
                        d.Health = remLife.Value.Value;
                    else if (pctUsed?.Value != null && pctUsed.Value.Value >= 0 && pctUsed.Value.Value <= 100)
                        d.Health = Math.Max(0, 100 - pctUsed.Value.Value);
                    else if (spare?.Value != null && !d.Health.HasValue && d.IsSsd)
                        d.Health = Math.Min(100, Math.Max(0, spare.Value.Value));

                    // 累計寫入量
                    var written = sensors.FirstOrDefault(s => s.SensorType == SensorType.Data && s.Value.HasValue && s.Value.Value > 0 &&
                                    (s.Name.IndexOf("Written", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     s.Name.IndexOf("Host Writes", StringComparison.OrdinalIgnoreCase) >= 0));
                    if (written?.Value != null)
                    {
                        double gb = written.Value.Value;
                        d.Written = gb >= 1024 ? $"{gb / 1024.0:0.##} TB" : $"{gb:0.#} GB";
                    }

                    // 備用空間補充
                    if (spare?.Value != null && string.IsNullOrEmpty(d.Extra))
                        d.Extra = $"備用區塊 {spare.Value.Value:0}%";
                }
                SystemCollector.EvaluateDiskHealth(d);
            }
        }

        private static IHardware MatchDisk(DiskVM d, List<IHardware> hws, HashSet<IHardware> used)
        {
            var avail = hws.Where(h => !used.Contains(h)).ToList();
            string dn = Normalize(d.Model);
            var exact = avail.FirstOrDefault(h => Normalize(h.Name) == dn);
            if (exact != null) return exact;
            var contains = avail.FirstOrDefault(h =>
            {
                string hn = Normalize(h.Name);
                return hn.Length >= 4 && dn.Length >= 4 && (hn.Contains(dn) || dn.Contains(hn));
            });
            if (contains != null) return contains;
            // 用 Identifier 末段數字比對 DeviceId (如 /nvme/0 或 /hdd/1)
            if (!string.IsNullOrEmpty(d.DeviceId))
            {
                var byId = avail.FirstOrDefault(h => h.Identifier.ToString().EndsWith("/" + d.DeviceId));
                if (byId != null) return byId;
            }
            return null;
        }

        private void UpdateMemory(SystemCollector.MemoryRaw memRaw)
        {
            if (memRaw?.VM == null) return;
            var memVm = memRaw.VM;

            // 1. 讀取 DIMM 溫度感測器（LHM DimmMemory）
            var memHws = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Memory).ToList();
            var dimmTemps = new List<(string name, double temp)>();
            var lhmTimings = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (var hw in memHws)
            {
                foreach (var s in AllSensors(hw))
                {
                    if (s.SensorType == SensorType.Temperature && s.Value.HasValue && s.Value.Value > 5 && s.Value.Value < 110)
                        dimmTemps.Add((hw.Name + " " + s.Name, s.Value.Value));
                    else if (s.SensorType == SensorType.Timing && s.Value.HasValue && s.Value.Value > 0)
                        lhmTimings[s.Name] = s.Value.Value;
                }
            }
            for (int i = 0; i < Math.Min(dimmTemps.Count, memVm.Modules.Count); i++)
                memVm.Modules[i].Temperature = dimmTemps[i].temp;

            // 2. 一次性透過 SMBus 讀取 SPD（JEDEC / XMP / EXPO）
            if (!_spdLoaded)
            {
                _spdLoaded = true;
                var spds = (SystemCollector.IsAdmin() && IsPawnIoInstalled)
                    ? SpdReader.Read(memRaw.SmbiosType)
                    : new List<SpdModule>();
                if (!SystemCollector.IsAdmin())
                    SpdReader.LastError = "需以系統管理員執行並安裝 PawnIO";
                else if (!IsPawnIoInstalled)
                    SpdReader.LastError = "需安裝 PawnIO 驅動以讀取 SMBus SPD";

                if (spds.Count > 0)
                {
                    ApplySpdToMemory(memRaw, spds);
                }
                else if (lhmTimings.Count > 0 && TryApplyLhmTimings(memRaw, lhmTimings))
                {
                    // 已從 LHM Timing 感測器取得
                }
                else
                {
                    FallbackMemoryCl(memRaw);
                }
            }
        }

        private static void ApplySpdToMemory(SystemCollector.MemoryRaw memRaw, List<SpdModule> spds)
        {
            var vm = memRaw.VM;
            // 將 SPD 模組配對到各條記憶體
            for (int i = 0; i < vm.Modules.Count; i++)
            {
                var mod = vm.Modules[i];
                var spd = spds.FirstOrDefault(s => !string.IsNullOrEmpty(s.PartNumber) &&
                                                   !string.IsNullOrEmpty(mod.PartNumber) &&
                                                   s.PartNumber.Equals(mod.PartNumber, StringComparison.OrdinalIgnoreCase))
                       ?? (i < spds.Count ? spds[i] : spds[0]);
                if (spd == null) continue;

                var cur = SpdReader.DetermineCurrent(spd, mod.ConfiguredSpeed > 0 ? mod.ConfiguredSpeed : memRaw.ConfiguredSpeed);
                if (!string.IsNullOrEmpty(cur.clText)) mod.ClText = cur.clText;
                if (spd.Profiles.Count > 0)
                    mod.ProfilesText = string.Join(" ｜ ", spd.Profiles.Select(p => p.ToString()));
                else if (spd.Jedec != null)
                    mod.ProfilesText = spd.Jedec.ToString();
            }

            // 總覽顯示：以第一條有 XMP/EXPO 的模組為主，否則取第一條
            var primary = spds.FirstOrDefault(s => s.Profiles.Count > 0) ?? spds[0];
            var res = SpdReader.DetermineCurrent(primary, memRaw.ConfiguredSpeed);
            if (!string.IsNullOrEmpty(res.clText))
            {
                vm.ClText = res.clText;
                vm.ClSource = res.source;
                vm.TimingText = res.timing;
                vm.ClLevel = res.level;
            }
            else
            {
                FallbackMemoryCl(memRaw);
            }
        }

        private static bool TryApplyLhmTimings(SystemCollector.MemoryRaw memRaw, Dictionary<string, double> timings)
        {
            var kv = timings.FirstOrDefault(x => x.Key.IndexOf("tAA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 x.Key.IndexOf("CAS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 x.Key.Equals("tCL", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(kv.Key) || memRaw.ConfiguredSpeed <= 0) return false;

            // LHM DDR4/DDR5 Timing 感測器單位為 ns
            double taaNs = kv.Value;
            int tckPs = (int)Math.Round(2000000.0 / memRaw.ConfiguredSpeed);
            int cl = taaNs > 50 ? (int)Math.Round(taaNs) : SpdReader.ToClocks((int)Math.Round(taaNs * 1000.0), tckPs);
            if (cl < 5 || cl > 80) return false;

            memRaw.VM.ClText = $"CL{cl}";
            memRaw.VM.ClSource = "SPD 感測器讀取（JEDEC）";
            memRaw.VM.ClLevel = Level.Good;
            foreach (var m in memRaw.VM.Modules) m.ClText = $"CL{cl}";
            return true;
        }

        private static void FallbackMemoryCl(SystemCollector.MemoryRaw memRaw)
        {
            if (memRaw?.VM == null) return;
            var vm = memRaw.VM;
            if (!string.IsNullOrEmpty(vm.ClText) && vm.ClText != "偵測中…") return;

            // 1. 先從料號解析 CL（超頻記憶體常把 CL 寫在料號裡，如 F4-3200C16D / KF560C30）
            int? pnCl = null;
            foreach (var m in vm.Modules)
            {
                var c = SpdReader.ClFromPartNumber(m.PartNumber);
                if (c.HasValue)
                {
                    m.ClText = $"CL{c.Value}（料號）";
                    if (!pnCl.HasValue) pnCl = c.Value;
                }
            }
            if (pnCl.HasValue)
            {
                vm.ClText = $"CL{pnCl.Value}";
                vm.ClSource = "依記憶體料號推測" + (string.IsNullOrEmpty(SpdReader.LastError) ? "" : $"（{SpdReader.LastError}）");
                vm.TimingText = "料號額定 CL";
                vm.ClLevel = Level.Info;
                return;
            }

            // 2. 依目前頻率推測 JEDEC 標準 CL
            int? jedecCl = SpdReader.TypicalJedecCl(memRaw.SmbiosType, memRaw.ConfiguredSpeed);
            if (jedecCl.HasValue)
            {
                vm.ClText = $"約 CL{jedecCl.Value}";
                vm.ClSource = "JEDEC 標準推測" + (string.IsNullOrEmpty(SpdReader.LastError) ? "" : $"（{SpdReader.LastError}）");
                vm.TimingText = "JEDEC 標準推測";
                vm.ClLevel = Level.Neutral;
                foreach (var m in vm.Modules) if (m.ClText == "--") m.ClText = $"約 CL{jedecCl.Value}";
            }
            else
            {
                vm.ClText = "無法讀取";
                vm.ClSource = string.IsNullOrEmpty(SpdReader.LastError) ? "SMBus 未開放讀取" : SpdReader.LastError;
                vm.ClLevel = Level.Warn;
            }
        }

        private void UpdateBatteries(List<BatteryVM> batteries)
        {
            if (batteries == null) return;
            var batHws = _computer.Hardware.Where(h => h.HardwareType == HardwareType.Battery).ToList();
            if (batHws.Count == 0) return;

            // 若 WMI 沒抓到電池但 LHM 有抓到，直接新增
            if (batteries.Count == 0)
            {
                foreach (var hw in batHws)
                {
                    batteries.Add(new BatteryVM { Name = hw.Name, Manufacturer = "", Serial = "--", Chemistry = "--" });
                }
            }

            for (int i = 0; i < Math.Min(batteries.Count, batHws.Count); i++)
            {
                var vm = batteries[i];
                var sensors = AllSensors(batHws[i]).ToList();
                var deg = sensors.FirstOrDefault(s => s.SensorType == SensorType.Level && s.Name.IndexOf("Degradation", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue);
                if (deg?.Value != null && !vm.WearPercent.HasValue)
                    vm.WearPercent = Math.Max(0, Math.Min(100, deg.Value.Value));

                var chg = sensors.FirstOrDefault(s => s.SensorType == SensorType.Level && s.Name.IndexOf("Charge Level", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue);
                if (chg?.Value != null) vm.Charge = chg.Value.Value;

                var des = sensors.FirstOrDefault(s => s.SensorType == SensorType.Energy && s.Name.IndexOf("Designed", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue);
                if (des?.Value != null && vm.DesignCapacity <= 0) vm.DesignCapacity = des.Value.Value;

                var full = sensors.FirstOrDefault(s => s.SensorType == SensorType.Energy && s.Name.IndexOf("Full", StringComparison.OrdinalIgnoreCase) >= 0 && s.Value.HasValue);
                if (full?.Value != null && vm.FullCapacity <= 0) vm.FullCapacity = full.Value.Value;

                if (!vm.WearPercent.HasValue && vm.DesignCapacity > 0 && vm.FullCapacity > 0)
                    vm.WearPercent = Math.Max(0, (1 - vm.FullCapacity / vm.DesignCapacity) * 100);

                vm.Refresh();
            }
        }

        private static double? ReadAcpiCpuTemp()
        {
            try
            {
                var list = Wmi.Query("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature", @"root\wmi");
                foreach (var o in list)
                {
                    uint raw = o.Get<uint>("CurrentTemperature");
                    if (raw > 2732)
                    {
                        double c = (raw - 2732) / 10.0;
                        if (c > 10 && c < 120) return c;
                    }
                }
            }
            catch { }
            return null;
        }

        private static string TranslateSensorName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            if (name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase)) return "CPU 封裝溫度";
            if (name.IndexOf("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) >= 0) return "核心封裝 (Tctl/Tdie)";
            if (name.IndexOf("Core Average", StringComparison.OrdinalIgnoreCase) >= 0) return "核心平均溫度";
            if (name.IndexOf("Core Max", StringComparison.OrdinalIgnoreCase) >= 0) return "核心最高溫度";
            return name;
        }

        private static string Normalize(string s)
            => Regex.Replace((s ?? "").ToUpperInvariant(), @"[^A-Z0-9]", "");

        public void Dispose()
        {
            lock (_sync)
            {
                try { _computer?.Close(); } catch { }
                _computer = null;
                _opened = false;
            }
        }
    }
}
