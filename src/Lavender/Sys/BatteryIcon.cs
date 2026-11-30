namespace Lavender;

/// <summary>Иконка Tabler для батареи по уровню заряда и источнику питания.</summary>
public static class BatteryIcon
{
    /// <summary>percent — 0…100 или 255 (неизвестно); acOnline — питание от сети.</summary>
    public static string For(int percent, bool acOnline)
    {
        if (acOnline) return "battery-charging";
        if (percent > 100) return "battery";
        return percent switch
        {
            <= 12 => "battery",
            <= 37 => "battery-1",
            <= 62 => "battery-2",
            <= 87 => "battery-3",
            _ => "battery-4",
        };
    }
}
