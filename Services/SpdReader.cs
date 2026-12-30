using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PCQuickInspect.Models;
using RAMSPDToolkit.I2CSMBus;
using RAMSPDToolkit.SPD;
using RAMSPDToolkit.SPD.Interop.Shared;
using RAMSPDToolkit.Windows.Driver;

namespace PCQuickInspect.Services
{
    /// <summary>單一記憶體模組從 SPD 讀出的資料</summary>
    public class SpdModule
    {
        public byte Address;
        public string PartNumber = "";
        public string Serial = "";
        public string Manufacturer = "";
        public bool IsDdr5;
        public MemoryProfile Jedec;
        public List<MemoryProfile> Profiles = new List<MemoryProfile>(); // XMP / EXPO
        public IEnumerable<MemoryProfile> All => Profiles.Concat(Jedec != null ? new[] { Jedec } : new MemoryProfile[0]);
    }

    /// <summary>透過 SMBus 讀取 SPD，解析 JEDEC / XMP 2.0 / XMP 3.0 / EXPO 時序</summary>
    internal static class SpdReader
    {
        public static string LastError = "";

        public static List<SpdModule> Read(int smbiosMemType)
        {
            var list = new List<SpdModule>();
            try
            {
                if (DriverManager.Driver == null) { LastError = "SMBus 驅動未載入（需要 PawnIO 與系統管理員權限）"; return list; }
                var buses = SMBusManager.RegisteredSMBuses;
                if (buses == null || buses.Count == 0)
                {
                    try { SMBusManager.DetectSMBuses(); } catch { }
                    buses = SMBusManager.RegisteredSMBuses;
                }
                if (buses == null || buses.Count == 0) { LastError = "找不到可用的 SMBus 控制器"; return list; }

                var types = new List<SPDMemoryType>();
                if (smbiosMemType == 34) types.Add(SPDMemoryType.SPD_DDR5_SDRAM);
                else if (smbiosMemType == 26) types.Add(SPDMemoryType.SPD_DDR4_SDRAM);
                else { types.Add(SPDMemoryType.SPD_DDR4_SDRAM); types.Add(SPDMemoryType.SPD_DDR5_SDRAM); }

                foreach (var bus in buses)
                {
                    foreach (var type in types)
                    {
                        for (byte addr = 0x50; addr <= 0x57; addr++)
                        {
                            try
                            {
                                var det = new SPDDetector(bus, addr, type);
                                if (!det.IsValid || det.Accessor == null) continue;
                                if (list.Any(x => x.Address == addr)) continue;
                                var mod = Decode(det.Accessor, addr);
                                if (mod != null) list.Add(mod);
                            }
                            catch { }
                        }
                        if (list.Count > 0) break;
                    }
                    if (list.Count > 0) break;
                }
                if (list.Count == 0) LastError = "SMBus 上未偵測到 SPD（可能為板載記憶體或 BIOS 鎖定）";
            }
            catch (Exception ex) { LastError = ex.Message; }
            return list;
        }

        private static SpdModule Decode(SPDAccessor a, byte addr)
        {
            var m = new SpdModule { Address = addr };
            try { m.PartNumber = (a.ModulePartNumber() ?? "").Trim(); } catch { }
            try { m.Serial = (a.ModuleSerialNumber() ?? "").Trim(); } catch { }
            try { m.Manufacturer = (a.GetModuleManufacturerString() ?? "").Trim(); } catch { }
            SPDMemoryType mt;
            try { mt = a.MemoryType(); } catch { mt = a is DDR5Accessor ? SPDMemoryType.SPD_DDR5_SDRAM : SPDMemoryType.SPD_DDR4_SDRAM; }
            m.IsDdr5 = mt == SPDMemoryType.SPD_DDR5_SDRAM || a is DDR5Accessor;
            Func<int, byte> B = off => a.At((ushort)off);
            if (m.IsDdr5) DecodeDdr5(B, m); else DecodeDdr4(B, m);
            return m;
        }

        // ---------------- DDR4 ----------------
        private static void DecodeDdr4(Func<int, byte> B, SpdModule m)
        {
            int tck = B(18) * 125 + (sbyte)B(125);
            int taa = B(24) * 125 + (sbyte)B(123);
            int trcd = B(25) * 125 + (sbyte)B(122);
            int trp = B(26) * 125 + (sbyte)B(121);
            int tras = (((B(27) & 0x0F) << 8) | B(28)) * 125;
            m.Jedec = Make("JEDEC", tck, taa, trcd, trp, tras, 1.2);

            // XMP 2.0：0x180 = 0x0C 0x4A
            if (B(384) == 0x0C && B(385) == 0x4A)
            {
                byte enabled = B(386);
                for (int i = 0; i < 2; i++)
                {
                    if ((enabled & (1 << i)) == 0) continue;
                    int p = 393 + i * 47;
                    int pck = B(p + 3) * 125 + (sbyte)B(p + 38);
                    int paa = B(p + 8) * 125 + (sbyte)B(p + 37);
                    int prcd = B(p + 9) * 125 + (sbyte)B(p + 36);
                    int prp = B(p + 10) * 125 + (sbyte)B(p + 35);
                    int pras = (((B(p + 11) & 0x0F) << 8) | B(p + 12)) * 125;
                    byte vb = B(p);
                    double v = ((vb >> 7) & 1) + (vb & 0x7F) / 100.0;
                    var prof = Make($"XMP {i + 1}", pck, paa, prcd, prp, pras, v);
                    if (prof != null) m.Profiles.Add(prof);
                }
            }
        }

        // ---------------- DDR5 ----------------
        private static int U16(Func<int, byte> B, int off) => B(off) | (B(off + 1) << 8);

        private static void DecodeDdr5(Func<int, byte> B, SpdModule m)
        {
            m.Jedec = Make("JEDEC", U16(B, 20), U16(B, 30), U16(B, 32), U16(B, 34), U16(B, 36), 1.1);

            bool hasExpo = B(0x340) == 'E' && B(0x341) == 'X' && B(0x342) == 'P' && B(0x343) == 'O';

            // XMP 3.0：0x280 = 0x0C 0x4A
            if (B(0x280) == 0x0C && B(0x281) == 0x4A)
            {
                byte enabled = B(0x283);
                for (int i = 0; i < 3; i++)
                {
                    if ((enabled & (1 << i)) == 0) continue;
                    int p = 0x2C0 + i * 0x40;
                    if (hasExpo && p >= 0x340) continue;
                    byte vb = B(p + 1);
                    double v = ((vb >> 5) & 0x07) + (vb & 0x1F) * 0.05;
                    var prof = Make($"XMP {i + 1}", U16(B, p + 5), U16(B, p + 13), U16(B, p + 15), U16(B, p + 17), U16(B, p + 19), v);
                    if (prof != null) m.Profiles.Add(prof);
                }
            }

            // AMD EXPO
            if (hasExpo)
            {
                byte enabled = B(0x345);
                for (int i = 0; i < 2; i++)
                {
                    if (enabled != 0 && (enabled & (1 << i)) == 0) continue;
                    int p = 0x34A + i * 0x28;
                    var prof = Make($"EXPO {i + 1}", U16(B, p + 4), U16(B, p + 6), U16(B, p + 8), U16(B, p + 10), U16(B, p + 12), 0);
                    if (prof == null)
                    {
                        // 後備：在區塊內搜尋合理的 tCK/tAA 組合
                        for (int o = 0x344 + i * 0x28; o < 0x344 + i * 0x28 + 0x20; o += 2)
                        {
                            prof = Make($"EXPO {i + 1}", U16(B, o), U16(B, o + 2), U16(B, o + 4), U16(B, o + 6), U16(B, o + 8), 0);
                            if (prof != null) break;
                        }
                    }
                    if (prof != null) m.Profiles.Add(prof);
                }
            }
        }

        /// <summary>依 JEDEC 捨入規則換算時脈數</summary>
        public static int ToClocks(int tps, int tckps)
        {
            if (tps <= 0 || tckps <= 0) return 0;
            return (int)Math.Floor((tps * 1000.0 / tckps + 974) / 1000.0);
        }

        private static readonly int[] StdSpeeds = {
            1066,1333,1600,1866,2133,2400,2666,2800,2933,3000,3200,3333,3466,3600,3733,3800,3866,4000,4133,4266,4400,4500,4600,4700,4800,
            5000,5200,5400,5600,5800,6000,6200,6400,6600,6800,7000,7200,7400,7600,7800,8000,8200,8400,8600,8800,9000,9600 };

        public static int SnapSpeed(double mts)
        {
            foreach (var s in StdSpeeds) if (Math.Abs(s - mts) / s < 0.012) return s;
            return (int)Math.Round(mts);
        }

        private static MemoryProfile Make(string name, int tck, int taa, int trcd, int trp, int tras, double v)
        {
            if (tck < 200 || tck > 2600 || taa < 5000 || taa > 30000) return null;
            int cl = ToClocks(taa, tck);
            if (cl < 5 || cl > 80) return null;
            return new MemoryProfile
            {
                Name = name,
                SpeedMTs = SnapSpeed(2000000.0 / tck),
                CL = cl,
                tRCD = ToClocks(trcd, tck),
                tRP = ToClocks(trp, tck),
                tRAS = ToClocks(tras, tck),
                Voltage = v >= 0.9 && v <= 2.0 ? v : 0,
            };
        }

        // ------------- 判斷目前實際使用的設定檔 -------------
        public static (string clText, string source, string timing, Level level) DetermineCurrent(SpdModule m, int configuredMTs)
        {
            if (m == null || configuredMTs <= 0) return (null, null, null, Level.Neutral);
            foreach (var p in m.Profiles)
            {
                if (Math.Abs(p.SpeedMTs - configuredMTs) / (double)configuredMTs < 0.015)
                    return ($"CL{p.CL}", $"{p.Name} 已啟用（超頻設定檔）", $"{p.TimingText} @ {p.SpeedMTs} MT/s" + (p.Voltage > 0 ? $" · {p.Voltage:0.00}V" : ""), Level.Info);
            }
            var j = m.Jedec;
            if (j != null)
            {
                if (Math.Abs(j.SpeedMTs - configuredMTs) / (double)configuredMTs < 0.015)
                    return ($"CL{j.CL}", "JEDEC 標準（未開啟 XMP/EXPO）", $"{j.TimingText} @ {j.SpeedMTs} MT/s", Level.Good);
                if (configuredMTs < j.SpeedMTs)
                {
                    // 降頻運作：用 JEDEC 時間參數換算
                    int tck = (int)Math.Round(2000000.0 / configuredMTs);
                    var p = m.Profiles.FirstOrDefault();
                    return ($"約 CL{RecalcCl(m, tck)}", "JEDEC（低於額定頻率運作）", $"額定 {j.TimingText} @ {j.SpeedMTs} MT/s", Level.Warn);
                }
            }
            var best = m.Profiles.OrderBy(p => Math.Abs(p.SpeedMTs - configuredMTs)).FirstOrDefault();
            if (best != null)
                return ("手動超頻", $"與 SPD 設定檔不符，可能為手動調整（{best.Name}: {best.TimingText} @ {best.SpeedMTs}）", "", Level.Warn);
            return ("手動超頻", "高於 JEDEC 額定頻率，且無 XMP/EXPO 設定檔", "", Level.Warn);
        }

        private static int RecalcCl(SpdModule m, int tck)
        {
            // 使用 JEDEC 的 tAA 推算
            var j = m.Jedec;
            if (j == null) return 0;
            int jtck = (int)Math.Round(2000000.0 / j.SpeedMTs);
            int taa = j.CL * jtck; // 近似 tAA
            return ToClocks(taa, tck);
        }

        // ------------- 料號推測 CL（無法讀取 SPD 時的後備方案） -------------
        public static int? ClFromPartNumber(string pn)
        {
            if (string.IsNullOrWhiteSpace(pn)) return null;
            pn = pn.ToUpperInvariant().Trim();
            // F4-3200C16D-16GVK / CMK16GX4M2B3200C16 / KF432C16BB / BL2K8G32C16U4B / TF3D48G3200HC16F / KF560C36BBE
            var m = Regex.Match(pn, @"(?<!\d)(\d{2,4})H?CL?(\d{2})(?!\d)");
            if (m.Success)
            {
                int cl = int.Parse(m.Groups[2].Value);
                if (cl >= 9 && cl <= 60) return cl;
            }
            m = Regex.Match(pn, @"[-_]CL?(\d{2})(?!\d)");
            if (m.Success)
            {
                int cl = int.Parse(m.Groups[1].Value);
                if (cl >= 9 && cl <= 60) return cl;
            }
            return null;
        }

        /// <summary>JEDEC 常見標準 CL（僅供推測）</summary>
        public static int? TypicalJedecCl(int smbiosType, int mts)
        {
            var ddr4 = new Dictionary<int, int> { [1600] = 11, [1866] = 13, [2133] = 15, [2400] = 17, [2666] = 19, [2933] = 21, [3200] = 22 };
            var ddr5 = new Dictionary<int, int> { [4000] = 32, [4400] = 36, [4800] = 40, [5200] = 42, [5600] = 46, [6000] = 50, [6400] = 52 };
            var ddr3 = new Dictionary<int, int> { [1066] = 7, [1333] = 9, [1600] = 11, [1866] = 13 };
            int s = SnapSpeed(mts);
            if ((smbiosType == 26) && ddr4.TryGetValue(s, out var a)) return a;
            if ((smbiosType == 34) && ddr5.TryGetValue(s, out var b)) return b;
            if ((smbiosType == 24) && ddr3.TryGetValue(s, out var c)) return c;
            return null;
        }
    }
}
