using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Win32;
using PCQuickInspect.Models;

namespace PCQuickInspect.Services
{
    /// <summary>解析螢幕 EDID 與螢幕清單</summary>
    internal static class MonitorCollector
    {
        private static readonly Dictionary<string, string> PnpVendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AUO"] = "友達光電 AUO", ["BOE"] = "京東方 BOE", ["CMN"] = "群創光電 Innolux", ["INX"] = "群創光電 Innolux",
            ["CMO"] = "奇美 CMO (群創)", ["LGD"] = "LG Display", ["SDC"] = "Samsung Display", ["SEC"] = "Samsung",
            ["SHP"] = "夏普 Sharp", ["IVO"] = "龍騰光電 InfoVision", ["CSO"] = "華星光電 CSOT", ["CSW"] = "華星光電 CSOT",
            ["TMA"] = "天馬 Tianma", ["TMX"] = "天馬 Tianma", ["NCP"] = "南京熊貓 Panda", ["HSD"] = "瀚宇彩晶 HannStar",
            ["CPT"] = "中華映管 CPT", ["LEN"] = "Lenovo", ["SAM"] = "Samsung", ["GSM"] = "LG Electronics", ["DEL"] = "Dell",
            ["ACR"] = "Acer", ["AUS"] = "ASUS", ["BNQ"] = "BenQ", ["PHL"] = "Philips", ["AOC"] = "AOC", ["HWP"] = "HP",
            ["HPN"] = "HP", ["MSI"] = "MSI", ["GBT"] = "Gigabyte", ["VSC"] = "ViewSonic", ["SNY"] = "Sony", ["APP"] = "Apple",
            ["HKC"] = "惠科 HKC", ["XMI"] = "小米 Xiaomi", ["IOC"] = "iiyama", ["NEC"] = "NEC", ["EIZ"] = "EIZO",
            ["MEI"] = "Panasonic", ["CHD"] = "ChangHong", ["KDB"] = "Kyocera", ["LCA"] = "Lenovo (LCA)", ["MZI"] = "Digital Projection",
            ["ENC"] = "EIZO", ["HSL"] = "Hisense", ["TCL"] = "TCL", ["SKY"] = "SKYDATA", ["SPT"] = "Sceptre", ["HUN"] = "Huawei",
        };

        private sealed class EdidInfo
        {
            public string Vendor; public string ProductCode; public string Name; public string Serial;
            public List<string> Texts = new List<string>();
            public int Week, Year; public double DiagonalInch; public int HRes, VRes; public double Refresh;
        }

        private static EdidInfo ParseEdid(byte[] e)
        {
            if (e == null || e.Length < 128) return null;
            if (!(e[0] == 0x00 && e[1] == 0xFF && e[7] == 0x00)) return null;
            var info = new EdidInfo();
            int id = (e[8] << 8) | e[9];
            info.Vendor = new string(new[] { (char)('A' + ((id >> 10) & 0x1F) - 1), (char)('A' + ((id >> 5) & 0x1F) - 1), (char)('A' + (id & 0x1F) - 1) });
            int prod = e[10] | (e[11] << 8);
            info.ProductCode = $"{info.Vendor}{prod:X4}";
            info.Week = e[16];
            info.Year = e[17] + 1990;
            double wcm = e[21], hcm = e[22];
            bool gotTiming = false;
            for (int off = 54; off <= 108; off += 18)
            {
                if (e[off] == 0 && e[off + 1] == 0)
                {
                    byte tag = e[off + 3];
                    string txt = ReadText(e, off + 5);
                    if (tag == 0xFC) info.Name = txt;
                    else if (tag == 0xFF) info.Serial = txt;
                    else if (tag == 0xFE && !string.IsNullOrWhiteSpace(txt)) info.Texts.Add(txt);
                }
                else if (!gotTiming)
                {
                    gotTiming = true;
                    int clock = (e[off] | (e[off + 1] << 8)) * 10000;
                    int hA = e[off + 2] | ((e[off + 4] & 0xF0) << 4);
                    int hB = e[off + 3] | ((e[off + 4] & 0x0F) << 8);
                    int vA = e[off + 5] | ((e[off + 7] & 0xF0) << 4);
                    int vB = e[off + 6] | ((e[off + 7] & 0x0F) << 8);
                    int wmm = e[off + 12] | ((e[off + 14] & 0xF0) << 4);
                    int hmm = e[off + 13] | ((e[off + 14] & 0x0F) << 8);
                    info.HRes = hA; info.VRes = vA;
                    if ((hA + hB) > 0 && (vA + vB) > 0) info.Refresh = clock / (double)((hA + hB) * (vA + vB));
                    if (wmm > 0 && hmm > 0 && wmm < 2000 && hmm < 2000) { wcm = wmm / 10.0; hcm = hmm / 10.0; }
                }
            }
            if (wcm > 0 && hcm > 0) info.DiagonalInch = Math.Sqrt(wcm * wcm + hcm * hcm) / 2.54;
            return info;
        }

        private static string ReadText(byte[] e, int start)
        {
            var sb = new StringBuilder();
            for (int i = start; i < start + 13 && i < e.Length; i++)
            {
                byte b = e[i];
                if (b == 0x0A || b == 0x00) break;
                if (b >= 0x20 && b < 0x7F) sb.Append((char)b);
            }
            return sb.ToString().Trim();
        }

        private static byte[] ReadEdidFromRegistry(string instanceName)
        {
            try
            {
                // DISPLAY\BOE0868\4&2c3ff2a3&0&UID8388688_0  →  去掉最後的 _0
                string path = instanceName;
                int us = path.LastIndexOf('_');
                if (us > 0 && path.Substring(us + 1).All(char.IsDigit)) path = path.Substring(0, us);
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + path + @"\Device Parameters"))
                    return k?.GetValue("EDID") as byte[];
            }
            catch { return null; }
        }

        private static string ConnName(long v)
        {
            if (v == 0x80000000L || v == -2147483648L) return "內建 (Internal)";
            switch (v)
            {
                case -1: return "其他";
                case 0: return "VGA";
                case 1: return "S-Video";
                case 2: return "Composite";
                case 3: return "Component";
                case 4: return "DVI";
                case 5: return "HDMI";
                case 6: return "LVDS (內建)";
                case 8: return "D-Jpn";
                case 9: return "SDI";
                case 10: return "DisplayPort";
                case 11: return "eDP (內建)";
                case 12: return "UDI";
                case 13: return "UDI (內建)";
                case 14: return "SDTV";
                case 15: return "Miracast 無線";
                case 16: return "間接有線";
                default: return $"未知 ({v})";
            }
        }

        public static List<MonitorVM> Collect()
        {
            var result = new List<MonitorVM>();
            var conn = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in Wmi.Query("SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams", @"root\wmi"))
            {
                try { conn[c.Str("InstanceName")] = Convert.ToInt64(c["VideoOutputTechnology"]); } catch { }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in Wmi.Query("SELECT * FROM WmiMonitorID", @"root\wmi"))
            {
                string inst = m.Str("InstanceName");
                if (!seen.Add(inst)) continue;
                var vm = new MonitorVM();
                string wmiName = Wmi.FromUShortArray(m["UserFriendlyName"]);
                string wmiMfg = Wmi.FromUShortArray(m["ManufacturerName"]);
                string wmiProd = Wmi.FromUShortArray(m["ProductCodeID"]);
                string wmiSerial = Wmi.FromUShortArray(m["SerialNumberID"]);
                int year = m.Get<int>("YearOfManufacture");
                int week = m.Get<int>("WeekOfManufacture");

                long tech = conn.TryGetValue(inst, out var t) ? t : -99;
                vm.IsInternal = tech == 0x80000000L || tech == -2147483648L || tech == 6 || tech == 11 || tech == 13;
                vm.Connection = tech == -99 ? "未知" : ConnName(tech);

                var edid = ParseEdid(ReadEdidFromRegistry(inst));
                string vendorCode = edid?.Vendor ?? wmiMfg;
                vm.Manufacturer = PnpVendors.TryGetValue(vendorCode ?? "", out var vn) ? $"{vn}（{vendorCode}）" : vendorCode;
                vm.ProductCode = edid?.ProductCode ?? (wmiMfg + wmiProd);

                // 面板型號：筆電面板通常寫在 EDID 0xFE 字串（第二組為料號），外接螢幕用 0xFC 名稱
                string panel = null;
                if (edid != null && edid.Texts.Count > 0)
                {
                    var candidates = edid.Texts.Where(x => x.Length >= 5 && x.Any(char.IsDigit) && x.Any(char.IsLetter)).ToList();
                    panel = candidates.LastOrDefault() ?? edid.Texts.Last();
                }
                string name = !string.IsNullOrWhiteSpace(edid?.Name) ? edid.Name : wmiName;
                vm.PanelModel = vm.IsInternal ? (panel ?? name ?? vm.ProductCode) : (name ?? panel ?? vm.ProductCode);
                if (string.IsNullOrWhiteSpace(vm.PanelModel)) vm.PanelModel = vm.ProductCode;
                vm.Title = vm.IsInternal ? "內建螢幕面板" : (string.IsNullOrWhiteSpace(name) ? "外接螢幕" : name);
                if (vm.IsInternal && edid != null && edid.Texts.Count > 1)
                    vm.Manufacturer += "  · " + string.Join(" / ", edid.Texts);

                if (edid != null)
                {
                    vm.Size = edid.DiagonalInch > 0 ? $"{edid.DiagonalInch:0.0} 吋" : "--";
                    vm.Resolution = edid.HRes > 0 ? $"{edid.HRes} × {edid.VRes}" + (edid.Refresh > 1 ? $" @ {edid.Refresh:0} Hz（原生）" : "") : "--";
                    vm.ManufactureDate = edid.Year > 1990 ? $"{edid.Year} 年" + (edid.Week > 0 && edid.Week <= 54 ? $" 第 {edid.Week} 週" : "") : "--";
                    vm.Serial = !string.IsNullOrWhiteSpace(edid.Serial) ? edid.Serial : (string.IsNullOrWhiteSpace(wmiSerial) || wmiSerial == "0" ? "--" : wmiSerial);
                }
                else
                {
                    vm.Size = "--"; vm.Resolution = "--";
                    vm.ManufactureDate = year > 0 ? $"{year} 年" + (week > 0 ? $" 第 {week} 週" : "") : "--";
                    vm.Serial = string.IsNullOrWhiteSpace(wmiSerial) ? "--" : wmiSerial;
                }
                result.Add(vm);
            }
            return result.OrderByDescending(x => x.IsInternal).ToList();
        }
    }
}
