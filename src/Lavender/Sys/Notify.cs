using System.Runtime.InteropServices;
using System.Security;

namespace Lavender;

/// <summary>
/// Звук и системное уведомление помодоро.
/// Звук — PlaySound (winmm), асинхронно, файл рядом с exe (Assets\Sounds). Уведомление — ToastNotificationManager
/// от имени Lavender.Shell: отправитель зарегистрирован ключом HKCU\Software\Classes\AppUserModelId\Lavender.Shell
/// (ставит scripts/apply-shell.ps1). Без ключа Windows уведомление не покажет — остаётся звук, в лог — предупреждение.
/// </summary>
public static partial class Notify
{
    public const string AppId = "Lavender.Shell";

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string? sound, IntPtr module, uint flags);
    const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_FILENAME = 0x20000;

    public static void Sound(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Sounds", name + ".wav");
        if (!File.Exists(path)) { Log.Warn("звук", "нет файла " + name); return; }
        PlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
    }

    public static void Toast(string title, string text)
    {
        try
        {
            var xml = new Windows.Data.Xml.Dom.XmlDocument();
            xml.LoadXml("<toast><visual><binding template=\"ToastGeneric\">" +
                $"<text>{SecurityElement.Escape(title)}</text><text>{SecurityElement.Escape(text)}</text>" +
                "</binding></visual><audio silent=\"true\"/></toast>");
            Windows.UI.Notifications.ToastNotificationManager.CreateToastNotifier(AppId)
                .Show(new Windows.UI.Notifications.ToastNotification(xml));
        }
        catch (Exception e) { Log.Warn("уведомление", $"не показано ({e.GetType().Name} 0x{e.HResult:X8}) — нет регистрации {AppId}?"); }
    }
}
