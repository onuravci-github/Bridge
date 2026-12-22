using System.Runtime.InteropServices;

namespace Bridge;

/// <summary>Just enough Objective-C to ask macOS a few questions. Only used on a Mac.</summary>
static class ObjC
{
    const string Lib = "/usr/lib/libobjc.A.dylib";
    [DllImport(Lib)] static extern IntPtr objc_getClass(string name);
    [DllImport(Lib)] static extern IntPtr sel_registerName(string name);
    [DllImport(Lib)] static extern IntPtr objc_autoreleasePoolPush();
    [DllImport(Lib)] static extern void objc_autoreleasePoolPop(IntPtr pool);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr s);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr s, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern IntPtr Msg(IntPtr o, IntPtr s, IntPtr a, IntPtr b);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern byte MsgBool(IntPtr o, IntPtr s, IntPtr a);
    [DllImport(Lib, EntryPoint = "objc_msgSend")] static extern double MsgDouble(IntPtr o, IntPtr s);

    static bool loaded;
    public static IntPtr Class(string name)
    {
        if (!loaded) { loaded = true; NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _); }
        return objc_getClass(name);
    }

    public static IntPtr Selector(string name) => sel_registerName(name);
    public static IntPtr Call(IntPtr o, string sel) => o == IntPtr.Zero ? o : Msg(o, sel_registerName(sel));
    public static IntPtr Call(IntPtr o, string sel, IntPtr a) => o == IntPtr.Zero ? o : Msg(o, sel_registerName(sel), a);
    public static IntPtr Call(IntPtr o, string sel, IntPtr a, IntPtr b) => o == IntPtr.Zero ? o : Msg(o, sel_registerName(sel), a, b);
    public static bool Is(IntPtr o, string sel, IntPtr a = default) => o != IntPtr.Zero && MsgBool(o, sel_registerName(sel), a) != 0;
    public static double Num(IntPtr o, string sel) => o == IntPtr.Zero ? 0 : MsgDouble(o, sel_registerName(sel));

    public static IntPtr Str(string s)
    {
        var p = Marshal.StringToCoTaskMemUTF8(s);
        try { return Call(Class("NSString"), "stringWithUTF8String:", p); } finally { Marshal.FreeCoTaskMem(p); }
    }
    public static string Text(IntPtr ns) => ns == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Call(ns, "UTF8String"));

    /// <summary>Runs with a pool of its own, so nothing piles up when called again and again.</summary>
    public static T Pool<T>(Func<T> f)
    {
        var p = objc_autoreleasePoolPush();
        try { return f(); } finally { objc_autoreleasePoolPop(p); }
    }
}
