using System;
using System.Collections.Generic;
using System.Text;
using PCQuickInspect.Models;

namespace PCQuickInspect.Services
{
    /// <summary>產生可供維修人員一鍵複製或存檔的繁體中文檢測報告</summary>
    internal static class ReportBuilder
    {
        public static string Build(
            OsInfo os,
            BoardInfo board,
            CpuVM cpu,
            MemoryVM mem,
            List<GpuVM> gpus,
            List<DiskVM> disks,
            List<MonitorVM> monitors,
            List<BatteryVM> batteries,
            List<SecurityItem> security)
        {
            var sb = new StringBuilder();
            sb.AppendLine("============================================================");
            sb.AppendLine("       SXPC-電腦硬體狀態監控 SXPC-PC QuickInspect 檢測報告");
            sb.AppendLine($"            檢測時間：{DateTime.Now:yyyy/MM/dd HH:mm:ss}");
            sb.AppendLine("============================================================");
            sb.AppendLine();

            sb.AppendLine("【系統與主機板 / BIOS】");
            sb.AppendLine($"  電腦名稱：{os.ComputerName}  ({board.ChassisText})");
            sb.AppendLine($"  作業系統：{os.Name} {os.Version} (組建 {os.Build}) {os.Arch}");
            if (!string.IsNullOrEmpty(board.SystemModel))
                sb.AppendLine($"  整機型號：{board.SystemManufacturer} {board.SystemModel}".Trim());
            sb.AppendLine($"  主機板　：{board.BoardManufacturer} {board.BoardProduct}".Trim());
            sb.AppendLine($"  BIOS版本：{board.BiosVersion}（發佈日期：{board.BiosDate}，模式：{board.BiosMode}）");
            sb.AppendLine();

            sb.AppendLine("【安全與虛擬化設定】");
            foreach (var s in security)
                sb.AppendLine($"  {s.Title}：{s.State}（{s.Detail}）");
            sb.AppendLine();

            sb.AppendLine("【處理器 CPU】");
            sb.AppendLine($"  完整型號：{cpu.Name}");
            sb.AppendLine($"  核心規格：{cpu.CoresText}  ｜  腳位：{cpu.Socket}  ｜  基礎時脈：{cpu.BaseClock}");
            if (!string.IsNullOrWhiteSpace(cpu.Cache))
                sb.AppendLine($"  快取大小：{cpu.Cache}");
            sb.AppendLine($"  目前溫度：{(cpu.Temperature.HasValue ? $"{cpu.Temperature.Value:0} °C（{cpu.TempSource}）" : $"--（{cpu.TempSource}）")}");
            sb.AppendLine($"  即時狀態：負載 {cpu.LoadText}  ｜  時脈 {cpu.ClockText}  ｜  功耗 {cpu.PowerText}");
            sb.AppendLine();

            sb.AppendLine("【記憶體 RAM】");
            sb.AppendLine($"  總容量　：{mem.TotalText}（{mem.TypeText}，{mem.SlotsText}，{mem.UsableText}）");
            sb.AppendLine($"  運作頻率：{mem.SpeedText}（{mem.RealClockText}）");
            sb.AppendLine($"  通道模式：{mem.ChannelText}（{mem.ChannelDetail}）");
            sb.AppendLine($"  CL 延遲 ：{mem.ClText}（{mem.ClSource}）" + (string.IsNullOrEmpty(mem.TimingText) ? "" : $" [{mem.TimingText}]"));
            foreach (var m in mem.Modules)
            {
                sb.AppendLine($"    - [{m.Slot}] {m.Capacity} {m.TypeText} @ {m.SpeedText} | {m.Manufacturer} {m.PartNumber} | CL: {m.ClText}" +
                              (string.IsNullOrEmpty(m.TempText) ? "" : $" | 溫度: {m.TempText}"));
                if (!string.IsNullOrEmpty(m.ProfilesText))
                    sb.AppendLine($"      SPD 設定檔：{m.ProfilesText}");
            }
            sb.AppendLine();

            sb.AppendLine("【顯示卡 GPU】");
            foreach (var g in gpus)
            {
                sb.AppendLine($"  [{g.KindText}] {g.Name}（VRAM：{g.Vram}）");
                sb.AppendLine($"    驅動版本：{g.DriverFriendly}（完整版號：{g.DriverVersion}，日期：{g.DriverDate}）");
                sb.AppendLine($"    目前溫度：{(g.Temperature.HasValue ? $"{g.Temperature.Value:0} °C" : "--")}" +
                              (g.HotSpot.HasValue ? $"（熱點 {g.HotSpot.Value:0} °C）" : "") +
                              $"  ｜  負載：{g.LoadText}");
            }
            sb.AppendLine();

            sb.AppendLine("【儲存裝置 SSD / HDD】");
            foreach (var d in disks)
            {
                sb.AppendLine($"  [磁碟 {d.DeviceId}] {d.Model}（{d.TypeText} · {d.Capacity}）");
                sb.AppendLine($"    溫度：{d.TempText}  ｜  健康度：{d.HealthText}（SMART：{d.SmartStatus}）" +
                              (string.IsNullOrEmpty(d.Written) ? "" : $"  ｜  總寫入：{d.Written}") +
                              (string.IsNullOrEmpty(d.PowerOn) ? "" : $"  ｜  通電：{d.PowerOn}"));
            }
            sb.AppendLine();

            if (monitors.Count > 0)
            {
                sb.AppendLine("【螢幕 / 筆電面板資訊】");
                foreach (var m in monitors)
                {
                    sb.AppendLine($"  [{m.KindText}] 型號：{m.PanelModel}（代碼：{m.ProductCode}）");
                    sb.AppendLine($"    廠商：{m.Manufacturer}  ｜  尺寸：{m.Size}  ｜  解析度：{m.Resolution}");
                    sb.AppendLine($"    介面：{m.Connection}  ｜  製造日期：{m.ManufactureDate}  ｜  序號：{m.Serial}");
                }
                sb.AppendLine();
            }

            if (batteries.Count > 0)
            {
                sb.AppendLine("【筆電電池資訊】");
                foreach (var b in batteries)
                {
                    sb.AppendLine($"  型號：{b.Name}（廠商：{b.Manufacturer}，材質：{b.Chemistry}）");
                    sb.AppendLine($"    電池耗損：{b.WearText}（健康度 {b.HealthText}）  ｜  循環次數：{b.CycleText}");
                    sb.AppendLine($"    設計容量：{b.DesignText}  ｜  完整充電容量：{b.FullText}  ｜  目前電量：{b.ChargeText}（{b.Status}）");
                }
                sb.AppendLine();
            }

            return sb.ToString();
        }
    }
}
