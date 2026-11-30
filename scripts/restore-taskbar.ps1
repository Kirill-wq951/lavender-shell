<#
.SYNOPSIS
    Вернуть системную панель задач, если оболочка и её сторож завершились, а панель осталась скрытой.
.DESCRIPTION
    Без прав администратора, ничего не записывает: оболочка прячет панель только в памяти Explorer
    (ShowWindow SW_HIDE), скрипт показывает её обратно (SW_SHOWNOACTIVATE) на всех дисплеях.
    На время работы с панелью (трей, список переходов) оболочка делает её прозрачной (WS_EX_LAYERED, альфа 0) —
    скрипт снимает и прозрачность, если оболочка упала посреди этого.
    Если Explorer не запущен — запускает его. Повторный запуск ничего не меняет.
    Без PowerShell: Ctrl+Shift+Esc → «Запустить новую задачу» → explorer.exe.
.EXAMPLE
    .\scripts\restore-taskbar.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class LavenderTaskbar {
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern long GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern long SetWindowLongPtr(IntPtr h, int i, long v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    public static List<IntPtr> Find() {
        var r = new List<IntPtr>();
        EnumWindows((h, l) => {
            var s = new StringBuilder(64); GetClassName(h, s, 64);
            var c = s.ToString();
            if (c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd") r.Add(h);
            return true; }, IntPtr.Zero);
        return r; }
    public static bool Visible(IntPtr h) { return IsWindowVisible(h); }
    public static void Show(IntPtr h) { ShowWindow(h, 4); }
    public static bool Transparent(IntPtr h) { return (GetWindowLongPtr(h, -20) & 0x80000) != 0; }
    public static void Opaque(IntPtr h) { SetLayeredWindowAttributes(h, 0, 255, 2); SetWindowLongPtr(h, -20, GetWindowLongPtr(h, -20) & ~0x80000L); }
}
'@

if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) {
    if ($PSCmdlet.ShouldProcess('explorer.exe', 'запустить')) { Start-Process explorer.exe }
    return
}

$bars = [LavenderTaskbar]::Find()
if ($bars.Count -eq 0) { Write-Warning 'окно панели задач не найдено; перезапустите Explorer из Диспетчера задач'; return }
$clear = @($bars | Where-Object { [LavenderTaskbar]::Transparent($_) })
if ($clear.Count -gt 0 -and $PSCmdlet.ShouldProcess("панель задач ($($clear.Count) шт.)", 'снять прозрачность')) {
    $clear | ForEach-Object { [LavenderTaskbar]::Opaque($_) }
    Write-Host "снята прозрачность: $($clear.Count)"
}
$hidden = @($bars | Where-Object { -not [LavenderTaskbar]::Visible($_) })
if ($hidden.Count -eq 0) { Write-Host "панель задач уже видна ($($bars.Count) шт.)"; return }
if ($PSCmdlet.ShouldProcess("панель задач ($($hidden.Count) шт.)", 'показать')) {
    $hidden | ForEach-Object { [LavenderTaskbar]::Show($_) }
    Write-Host "показано окон панели: $($hidden.Count)"
}
