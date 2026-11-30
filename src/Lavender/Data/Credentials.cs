using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// Секреты из диспетчера учётных данных Windows (CredEnumerateW). Пользователь добавляет их скриптом scripts/set-calendar.ps1.
/// Значение — строка UTF-16. Ни значения, ни их части в лог не пишутся.
/// </summary>
public static unsafe partial class Credentials
{
    [StructLayout(LayoutKind.Sequential)]
    struct CREDENTIALW
    {
        public uint Flags, Type;
        public IntPtr TargetName, Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist, AttributeCount;
        public IntPtr Attributes, TargetAlias, UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredEnumerateW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr creds);
    [LibraryImport("advapi32.dll")] private static partial void CredFree(IntPtr p);

    /// <summary>Все записи с именем «prefix*»: (имя цели, значение), по имени цели.</summary>
    public static List<(string Target, string Secret)> List(string prefix)
    {
        var res = new List<(string, string)>();
        if (!CredEnumerate(prefix + "*", 0, out var count, out var arr)) return res; // ERROR_NOT_FOUND — записей нет
        try
        {
            for (int i = 0; i < count; i++)
            {
                var c = (CREDENTIALW*)((IntPtr*)arr)[i];
                var target = Marshal.PtrToStringUni(c->TargetName) ?? "";
                var secret = c->CredentialBlob == IntPtr.Zero ? "" : new string((char*)c->CredentialBlob, 0, (int)c->CredentialBlobSize / 2);
                if (secret.Length > 0) res.Add((target, secret.Trim()));
            }
        }
        finally { CredFree(arr); }
        res.Sort((a, b) => string.CompareOrdinal(a.Item1, b.Item1));
        return res;
    }
}
