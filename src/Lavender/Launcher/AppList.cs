using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>Приложение из списка приложений Windows: имя, как в «Пуске», и AppUserModelID (запуск — shell:AppsFolder\AUMID).</summary>
public sealed record AppEntry(string Name, string AppId);

/// <summary>
/// Все приложения — папка shell:AppsFolder (то же, что «Все приложения» системного «Пуска»: ярлыки Win32 и приложения Store,
/// русские имена). Перечисление — IShellItem → BindToHandler(BHID_EnumItems) → IEnumShellItems, вызовы по таблице методов,
/// как в Native.cs. Читается в потоке пула при открытии лаунчера; свой список на диск не пишется.
/// </summary>
public static unsafe partial class AppList
{
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, IntPtr bc, in Guid iid, out IntPtr item);
    [LibraryImport("ole32.dll")] private static partial int CoInitializeEx(IntPtr reserved, uint coinit);
    [LibraryImport("ole32.dll")] private static partial void CoTaskMemFree(IntPtr p);

    static readonly Guid IID_IShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    static readonly Guid IID_IEnumShellItems = new("70629033-E363-4A28-A567-0DB78006E6D7");
    static readonly Guid BHID_EnumItems = new("94F60519-2850-4924-AA5A-D15E84868039");
    const uint SIGDN_NORMALDISPLAY = 0, SIGDN_PARENTRELATIVEPARSING = 0x80018001;

    /// <summary>Список по алфавиту; пустой — при ошибке (в лог).</summary>
    public static List<AppEntry> Read()
    {
        var list = new List<AppEntry>();
        // Поток пула: COM этого потока — MTA (S_FALSE, если уже инициализирован). Папка приложений работает и в MTA.
        CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */);
        if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, IID_IShellItem, out var folder) != 0) return list;
        IntPtr en = 0;
        try
        {
            var bind = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, Guid*, Guid*, IntPtr*, int>)(*(*(void***)folder + 3));
            var bhid = BHID_EnumItems; var iid = IID_IEnumShellItems;
            if (bind(folder, IntPtr.Zero, &bhid, &iid, &en) != 0 || en == 0) return list;
            var next = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, uint*, int>)(*(*(void***)en + 3));
            IntPtr item;
            uint got;
            while (next(en, 1, &item, &got) == 0 && got == 1)
            {
                try
                {
                    var name = DisplayName(item, SIGDN_NORMALDISPLAY);
                    var id = DisplayName(item, SIGDN_PARENTRELATIVEPARSING);
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id)) list.Add(new AppEntry(name, id));
                }
                finally { Marshal.Release(item); }
            }
        }
        finally
        {
            if (en != 0) Marshal.Release(en);
            Marshal.Release(folder);
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return list;
    }

    static string? DisplayName(IntPtr item, uint sigdn)
    {
        var get = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*(*(void***)item + 5));
        IntPtr s = 0;
        if (get(item, sigdn, &s) != 0 || s == 0) return null;
        try { return Marshal.PtrToStringUni(s); }
        finally { CoTaskMemFree(s); }
    }
}
