using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Системный монитор: ЦП (разница GetSystemTimes между вызовами), ОЗУ (GlobalMemoryStatusEx),
/// батарея (GetSystemPowerStatus + мощность из Windows.Devices.Power). Вызывается только пока островок виден.
/// </summary>
public static partial class SysInfo
{
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    static long _idle, _total;

    /// <summary>Загрузка ЦП с прошлого вызова, 0…1 (первый вызов — с запуска системы).</summary>
    public static double Cpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        long total = kernel + user; // kernel включает простой
        long dIdle = idle - _idle, dTotal = total - _total;
        _idle = idle; _total = total;
        return dTotal <= 0 ? 0 : Math.Clamp(1 - (double)dIdle / dTotal, 0, 1);
    }

    public static (double UsedGb, double TotalGb) Memory()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m)) return (0, 0);
        const double gb = 1024.0 * 1024 * 1024;
        return ((m.Total - m.Avail) / gb, m.Total / gb);
    }

    public readonly record struct Battery(bool Present, int Percent, bool Ac, bool Charging, TimeSpan? Left, double? Watts);

    public static Battery Power()
    {
        Native.GetSystemPowerStatus(out var p);
        bool present = (p.BatteryFlag & 128) == 0 && p.BatteryFlag != 255;
        int percent = p.BatteryLifePercent <= 100 ? p.BatteryLifePercent : 0;
        bool charging = (p.BatteryFlag & 8) != 0;
        TimeSpan? left = p.LifeTime > 0 ? TimeSpan.FromSeconds(p.LifeTime) : null;
        double? watts = null;
        try
        {
            var r = Windows.Devices.Power.Battery.AggregateBattery.GetReport();
            if (r.ChargeRateInMilliwatts is int rate && rate != 0)
            {
                watts = Math.Abs(rate) / 1000.0;
                // Система не знает остаток (только что сменился источник) — по мощности и остатку ёмкости.
                if (left == null && rate < 0 && r.RemainingCapacityInMilliwattHours is int cap && cap > 0)
                    left = TimeSpan.FromHours(cap / (double)-rate);
            }
        }
        catch (Exception e) { Log.Warn("монитор", "мощность батареи: " + e.GetType().Name); }
        return new Battery(present, percent, p.ACLineStatus == 1, charging, left, watts);
    }
}
