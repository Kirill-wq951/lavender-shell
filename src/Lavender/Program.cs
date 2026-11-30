using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Lavender;

public static class Program
{
    [STAThread]
    public static int Main(string[] argv)
    {
        _ = Startup.ProcessStartTick;
        var args = Args.Parse(argv);
        // Без окон «программа завершена»; флаги WER — по замеру (scripts/measure-crash.ps1).
        Native.SetErrorMode(0x8003); // SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX
        if (args.WerFlags != 0) Native.WerSetFlags(args.WerFlags);

        if (args.WaitPid > 0)
        {
            try { using var old = Process.GetProcessById(args.WaitPid); old.WaitForExit(10_000); }
            catch (ArgumentException) { /* уже завершился */ }
        }
        using var single = new Mutex(true, @"Local\lavender-shell", out bool first);
        if (!first) { Log.Info("ядро", "оболочка уже запущена — выход"); Log.Flush(); return 1; }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => App.Crash(e.ExceptionObject); // guard: последний обработчик
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { SystemTaskbar.Show(); Log.Flush(); }; // guard: только возврат панели

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(args);
        });
        Log.Flush();
        // Ненулевой код — задача Планировщика перезапустит оболочку (RestartCount в apply-autostart-shell.ps1).
        return App.StartFailed ? 3 : 0;
    }
}

/// <summary>
/// Приложение без App.xaml. Метаданные типов XAML (IXamlMetadataProvider) обычно генерирует компилятор разметки; без них
/// TextBox (лаунчер, фаза 7) при входе в дерево падает E_FAIL без текста ошибки. Поставщик — встроенный в WinUI, создаётся
/// при первом запросе. Словарь XamlControlsResources не подключается: оболочке хватает своих шаблонов (Ui.PlainTextBox).
/// </summary>
public sealed partial class App : Application, Microsoft.UI.Xaml.Markup.IXamlMetadataProvider
{
    readonly Args _args;
    Shell? _shell;
    Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider? _meta;
    Microsoft.UI.Xaml.XamlTypeInfo.XamlControlsXamlMetaDataProvider Meta => _meta ??= new();
    public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(Type type) => Meta.GetXamlType(type);
    public Microsoft.UI.Xaml.Markup.IXamlType GetXamlType(string fullName) => Meta.GetXamlType(fullName);
    public Microsoft.UI.Xaml.Markup.XmlnsDefinition[] GetXmlnsDefinitions() => Meta.GetXmlnsDefinitions();

    public App(Args args)
    {
        _args = args;
        // e.Message — текст ошибки XAML: у исключений из разметки и раскладки стек пустой, а COMException — только «E_FAIL».
        UnhandledException += (_, e) => Crash($"{e.Message} | {e.Exception}"); // guard: последний обработчик
    }

    protected override void OnLaunched(LaunchActivatedEventArgs e)
    {
        try
        {
            _shell = new Shell(_args);
            _shell.Start();
        }
        catch (Exception ex)
        {
            StartFailed = true;
            Crash(ex);
            Exit();
        }
    }

    /// <summary>Старт ядра не удался — код выхода 3.</summary>
    public static bool StartFailed { get; private set; }

    /// <summary>Последняя защита в самом ядре: лог и возврат панели. Дальше — сторож.</summary>
    public static void Crash(object ex)
    {
        Log.Error("ядро", "падение: " + ex);
        SystemTaskbar.Show();
        Log.Flush();
    }
}
