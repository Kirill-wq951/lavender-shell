using System.Runtime.InteropServices;

namespace Lavender;

/// <summary>
/// UI Automation без обёрток: вызовы по таблицам методов COM (IUIAutomation, IUIAutomationElement), совместимо с NativeAOT.
/// Только в потоке MTA (TaskbarSession). Номера методов — по UIAutomationClient.h, считая с IUnknown.
/// Элементы, которые возвращают методы, принадлежат вызывающему: освобождать Release.
/// </summary>
public static unsafe partial class Uia
{
    const int ElementFromHandleSlot = 6, GetFocusedElementSlot = 8, CreatePropertyConditionSlot = 23;
    const int SetFocusSlot = 3, FindAllSlot = 6, GetCurrentPatternSlot = 16, CurrentNameSlot = 23, CurrentHasKeyboardFocusSlot = 26,
        CurrentAutomationIdSlot = 29, CurrentClassNameSlot = 30;
    const int ArrayLengthSlot = 3, ArrayGetElementSlot = 4, InvokeSlot = 3;
    public const int ClassNameProperty = 30012, InvokePattern = 10000, TreeScopeDescendants = 4;

    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(in Guid clsid, IntPtr outer, int ctx, in Guid iid, out IntPtr ppv);
    [LibraryImport("oleaut32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial IntPtr SysAllocString(string s);
    [LibraryImport("oleaut32.dll")] private static partial void SysFreeString(IntPtr s);

    [StructLayout(LayoutKind.Sequential)] struct VARIANT { public ushort Vt; ushort _1, _2, _3; public IntPtr P; IntPtr _4; }

    static void* Fn(IntPtr obj, int slot) => *(*(void***)obj + slot);

    public static IntPtr Create() =>
        CoCreateInstance(new Guid("FF48DBA4-60EF-4201-AA87-54103EEF594E"), IntPtr.Zero, 1,
            new Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), out var uia) == 0 ? uia : IntPtr.Zero;

    public static IntPtr ElementFromHandle(IntPtr uia, IntPtr hwnd)
    {
        IntPtr el = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Fn(uia, ElementFromHandleSlot))(uia, hwnd, &el);
        return el;
    }

    public static IntPtr ClassCondition(IntPtr uia, string className)
    {
        var v = new VARIANT { Vt = 8 /* VT_BSTR */, P = SysAllocString(className) };
        IntPtr cond = 0;
        try { ((delegate* unmanaged[Stdcall]<IntPtr, int, VARIANT, IntPtr*, int>)Fn(uia, CreatePropertyConditionSlot))(uia, ClassNameProperty, v, &cond); }
        finally { SysFreeString(v.P); }
        return cond;
    }

    /// <summary>Все потомки по условию, в порядке дерева (на панели задач — слева направо).</summary>
    public static List<IntPtr> FindAll(IntPtr element, IntPtr condition)
    {
        var list = new List<IntPtr>();
        IntPtr arr = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr*, int>)Fn(element, FindAllSlot))(element, TreeScopeDescendants, condition, &arr);
        if (arr == 0) return list;
        int n = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(arr, ArrayLengthSlot))(arr, &n);
        for (int i = 0; i < n; i++)
        {
            IntPtr el = 0;
            ((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Fn(arr, ArrayGetElementSlot))(arr, i, &el);
            if (el != 0) list.Add(el);
        }
        Marshal.Release(arr);
        return list;
    }

    static string Bstr(IntPtr el, int slot)
    {
        IntPtr b = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(el, slot))(el, &b);
        if (b == 0) return "";
        var s = Marshal.PtrToStringBSTR(b);
        SysFreeString(b);
        return s;
    }

    public static string Name(IntPtr el) => Bstr(el, CurrentNameSlot);
    public static string AutomationId(IntPtr el) => Bstr(el, CurrentAutomationIdSlot);

    public static int SetFocus(IntPtr el) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(el, SetFocusSlot))(el);

    public static bool HasFocus(IntPtr el)
    {
        int has = 0;
        return ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Fn(el, CurrentHasKeyboardFocusSlot))(el, &has) == 0 && has != 0;
    }

    /// <summary>Где сейчас фокус клавиатуры: «класс «имя»» — для лога.</summary>
    public static string Focused(IntPtr uia)
    {
        IntPtr el = 0;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Fn(uia, GetFocusedElementSlot))(uia, &el);
        if (el == 0) return "нигде";
        try { return $"{Bstr(el, CurrentClassNameSlot)} «{Name(el)}»"; }
        finally { Release(el); }
    }

    /// <summary>
    /// IUIAutomationElement3::ShowContextMenu (Windows 8.1+): контекстное меню элемента без фокуса на его окне.
    /// Номер метода: 82 метода IUIAutomationElement + 6 IUIAutomationElement2 + IUnknown = 91.
    /// </summary>
    public static int ShowContextMenu(IntPtr el)
    {
        var iid = new Guid("8471DF34-AEE0-4A01-A7DE-7DB9AF12C296");
        if (Marshal.QueryInterface(el, in iid, out var el3) != 0 || el3 == 0) return unchecked((int)0x80004002);
        try { return ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(el3, 91))(el3); }
        finally { Marshal.Release(el3); }
    }

    public static int Invoke(IntPtr el)
    {
        IntPtr pattern = 0;
        if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Fn(el, GetCurrentPatternSlot))(el, InvokePattern, &pattern) != 0 || pattern == 0)
            return unchecked((int)0x80004002); // E_NOINTERFACE
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(pattern, InvokeSlot))(pattern);
        Marshal.Release(pattern);
        return hr;
    }

    public static void Release(IntPtr p) { if (p != 0) Marshal.Release(p); }
    public static void Release(List<IntPtr> list) { foreach (var p in list) Release(p); list.Clear(); }
}
