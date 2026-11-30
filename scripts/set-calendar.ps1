<#
.SYNOPSIS
    Секретные адреса iCal Google Календаря — в диспетчер учётных данных Windows (не в git и не в конфиг).
.DESCRIPTION
    Без прав администратора. Запускать владельцу из обычного терминала Windows.
    Адрес: Google Календарь → Настройки → (календарь) → «Интеграция календаря» → «Секретный адрес в формате iCal».
    - Без параметров: спрашивает адрес скрытым вводом и пишет его в запись lavender-shell/calendar/<N>
      (N — следующий свободный номер, или -Slot). Адрес не выводится, не попадает в историю команд и в аргументы процессов.
    - -List: имена записей (без адресов).
    - -Remove N: удалить запись N. -RemoveAll: удалить все записи lavender-shell/calendar/*.
    Оболочка читает записи при следующем обновлении календаря (Full — 5 мин, Eco — 15 мин) или после перезапуска.
    Лог не ведётся (Start-Transcript не используется — чтобы ничего лишнего не попало на диск).
.EXAMPLE
    .\scripts\set-calendar.ps1
.EXAMPLE
    .\scripts\set-calendar.ps1 -List
.EXAMPLE
    .\scripts\set-calendar.ps1 -Remove 1
#>
[CmdletBinding(SupportsShouldProcess, DefaultParameterSetName = 'Add')]
param(
    [Parameter(ParameterSetName = 'Add')][int]$Slot,
    [Parameter(ParameterSetName = 'List')][switch]$List,
    [Parameter(ParameterSetName = 'Remove')][int]$Remove,
    [Parameter(ParameterSetName = 'RemoveAll')][switch]$RemoveAll
)

$ErrorActionPreference = 'Stop'
$Prefix = 'lavender-shell/calendar/'

Add-Type -Namespace LavenderCred -Name Api -MemberDefinition @'
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
public struct CREDENTIAL {
    public uint Flags; public uint Type; public string TargetName; public string Comment;
    public long LastWritten; public uint CredentialBlobSize; public IntPtr CredentialBlob;
    public uint Persist; public uint AttributeCount; public IntPtr Attributes; public string TargetAlias; public string UserName;
}
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredWriteW(ref CREDENTIAL c, uint flags);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredDeleteW(string target, uint type, uint flags);
[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool CredEnumerateW(string filter, uint flags, out uint count, out IntPtr creds);
[DllImport("advapi32.dll")] public static extern void CredFree(IntPtr p);

public static string[] Targets(string filter) {
    uint n; IntPtr arr;
    if (!CredEnumerateW(filter, 0, out n, out arr)) return new string[0];
    try {
        var res = new string[n];
        for (int i = 0; i < n; i++) {
            var p = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
            res[i] = ((CREDENTIAL)Marshal.PtrToStructure(p, typeof(CREDENTIAL))).TargetName;
        }
        return res;
    } finally { CredFree(arr); }
}

public static void Write(string target, IntPtr secret, int chars) {
    var c = new CREDENTIAL { Type = 1 /* GENERIC */, TargetName = target, UserName = "lavender-shell",
        Persist = 2 /* LOCAL_MACHINE: только этот компьютер */, CredentialBlob = secret, CredentialBlobSize = (uint)(chars * 2) };
    if (!CredWriteW(ref c, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
}
'@

function Get-Targets { @([LavenderCred.Api]::Targets($Prefix + '*') | Sort-Object) }

switch ($PSCmdlet.ParameterSetName) {
    'List' {
        $t = Get-Targets
        if ($t.Count -eq 0) { Write-Host 'Записей календаря нет.' }
        else { $t | ForEach-Object { Write-Host $_ } }
        return
    }
    'Remove' {
        $target = "$Prefix$Remove"
        if (-not ((Get-Targets) -contains $target)) { Write-Host "Без изменений: записи $target нет" -ForegroundColor DarkGray; return }
        if ($PSCmdlet.ShouldProcess($target, 'удалить из диспетчера учётных данных')) {
            [void][LavenderCred.Api]::CredDeleteW($target, 1, 0)
            Write-Host "OK: удалено $target" -ForegroundColor Green
        }
        return
    }
    'RemoveAll' {
        $t = Get-Targets
        if ($t.Count -eq 0) { Write-Host 'Без изменений: записей календаря нет' -ForegroundColor DarkGray; return }
        foreach ($target in $t) {
            if ($PSCmdlet.ShouldProcess($target, 'удалить из диспетчера учётных данных')) {
                [void][LavenderCred.Api]::CredDeleteW($target, 1, 0)
                Write-Host "OK: удалено $target" -ForegroundColor Green
            }
        }
        return
    }
}

# Добавление
$existing = Get-Targets
if (-not $Slot) {
    $Slot = 1
    while ($existing -contains "$Prefix$Slot") { $Slot++ }
}
$target = "$Prefix$Slot"
if ($existing -contains $target) { Write-Host "Запись $target уже есть — будет заменена." -ForegroundColor Yellow }

$secure = Read-Host -AsSecureString 'Секретный адрес iCal (ввод скрыт)'
$ptr = [Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($secure)
try {
    $len = $secure.Length
    # Проверка формы адреса без вывода самого адреса: https://calendar.google.com/calendar/ical/…/private-…/basic.ics
    $plain = [Runtime.InteropServices.Marshal]::PtrToStringUni($ptr, $len)
    $ok = $plain -match '^https://calendar\.google\.com/calendar/ical/[^/\s]+/private-[0-9a-f]+/basic\.ics$'
    $plain = $null
    if (-not $ok) {
        Write-Host 'ОШИБКА: это не похоже на секретный адрес iCal Google (https://calendar.google.com/calendar/ical/…/private-…/basic.ics). Ничего не записано.' -ForegroundColor Red
        exit 1
    }
    if ($PSCmdlet.ShouldProcess($target, 'записать адрес в диспетчер учётных данных')) {
        [LavenderCred.Api]::Write($target, $ptr, $len)
        Write-Host "OK: записано в $target (символов: $len). Оболочка подхватит при следующем обновлении календаря." -ForegroundColor Green
    }
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeGlobalAllocUnicode($ptr)
    $secure.Dispose()
}
