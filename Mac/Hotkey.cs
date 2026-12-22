using System.Runtime.InteropServices;
using Avalonia.Input;
using Avalonia.Threading;

namespace Bridge;

/// <summary>
/// The shortcut that opens the mini panel during a stream (Carbon hot keys: no special permission needed). Moonlight's own
/// shortcuts stay as they are: changing them would need the right to watch every key press.
/// </summary>
public static unsafe class Hotkey
{
    public const uint Command = 0x100, Shift = 0x200, Option = 0x800, Control = 0x1000;
    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    /// <summary>
    /// Saved as modifiers * 65536 + a number for the letter, in the settings' Hotkeys list under "panel". The number is the letter's
    /// place on a US keyboard; where it is on the user's own (Turkish F...) is looked up when the shortcut is registered.
    /// </summary>
    public const int Default = (int)((Control | Shift) << 16) | 7 /* X */;

    public static int Get(AppConfig cfg) => cfg.Hotkeys != null && cfg.Hotkeys.TryGetValue("panel", out int v) && Names.ContainsKey(v & 0xFFFF) ? v : Default;

    static readonly Dictionary<int, (string name, Key key)> Names = Keys();
    static Dictionary<int, (string, Key)> Keys()
    {
        var d = new Dictionary<int, (string, Key)>();
        int[] letters = { 0, 11, 8, 2, 14, 3, 5, 4, 34, 38, 40, 37, 46, 45, 31, 35, 12, 15, 1, 17, 32, 9, 13, 7, 16, 6 };
        for (int i = 0; i < 26; i++) d[letters[i]] = (((char)('A' + i)).ToString(), Key.A + i);
        int[] digits = { 29, 18, 19, 20, 21, 23, 22, 26, 28, 25 };
        for (int i = 0; i < 10; i++) d[digits[i]] = (i.ToString(), Key.D0 + i);
        int[] f = { 122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111 };
        for (int i = 0; i < 12; i++) d[f[i]] = ("F" + (i + 1), Key.F1 + i);
        d[49] = ("Space", Key.Space);
        return d;
    }

    /// <summary>For the menu bar icon's menu.</summary>
    public static KeyGesture Gesture(int v)
    {
        uint m = (uint)v >> 16; KeyModifiers k = 0;
        if ((m & Control) != 0) k |= KeyModifiers.Control; if ((m & Option) != 0) k |= KeyModifiers.Alt; if ((m & Shift) != 0) k |= KeyModifiers.Shift; if ((m & Command) != 0) k |= KeyModifiers.Meta;
        return Names.TryGetValue(v & 0xFFFF, out var n) ? new KeyGesture(n.key, k) : null;
    }

    public static string Format(int v)
    {
        uint m = (uint)v >> 16;
        return ((m & Control) != 0 ? "⌃" : "") + ((m & Option) != 0 ? "⌥" : "") + ((m & Shift) != 0 ? "⇧" : "") + ((m & Command) != 0 ? "⌘" : "") + (Names.TryGetValue(v & 0xFFFF, out var n) ? n.name : "?");
    }

    /// <summary>The pressed combination, 0 = not one that can be used (a letter needs ⌃, ⌥ or ⌘; F1-F12 work alone).</summary>
    public static int From(Key key, KeyModifiers mods)
    {
        var hit = Names.Where(n => n.Value.key == key).Select(n => (int?)n.Key).FirstOrDefault();
        if (hit == null) return 0;
        uint m = (mods.HasFlag(KeyModifiers.Control) ? Control : 0) | (mods.HasFlag(KeyModifiers.Alt) ? Option : 0) | (mods.HasFlag(KeyModifiers.Shift) ? Shift : 0) | (mods.HasFlag(KeyModifiers.Meta) ? Command : 0);
        bool function = key >= Key.F1 && key <= Key.F12;
        if ((m & ~Shift) == 0 && !function) return 0;
        int v = (int)(m << 16) | hit.Value;
        return Moonlight(v) ? 0 : v;
    }

    /// <summary>⌃⌥⇧ + one of the letters Moonlight listens to itself.</summary>
    static bool Moonlight(int v) => (uint)v >> 16 == (Control | Option | Shift) && "QXZMSDCVLEK".Contains(Names[v & 0xFFFF].name);

    /// <summary>Where the key is on the keyboard the user has now.</summary>
    static uint Place(int v) { var n = Names[v & 0xFFFF]; uint usual = (uint)v & 0xFFFF; return n.name.Length == 1 && char.IsLetter(n.name[0]) ? MacNative.KeyCode(char.ToLowerInvariant(n.name[0]), usual) : usual; }

    [StructLayout(LayoutKind.Sequential)] struct EventType { public uint Class, Kind; }
    [StructLayout(LayoutKind.Sequential)] struct KeyId { public uint Signature, Id; }
    [DllImport(Carbon)] static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(IntPtr target, delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> handler, nuint count, EventType* types, IntPtr data, IntPtr* handlerRef);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint code, uint mods, KeyId id, IntPtr target, uint options, IntPtr* hotKey);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(IntPtr hotKey);

    static IntPtr registered; static Action act; static bool installed;
    [UnmanagedCallersOnly] static int OnKey(IntPtr next, IntPtr ev, IntPtr data) { Dispatcher.UIThread.Post(() => act?.Invoke()); return 0; }

    public static bool Register(int v, Action action)
    {
        Clear();
#if LOCAL_TESTS
        if (Sys.TestTool != null) return true;   // never a real shortcut in a test
#endif
        if (!MacSys.Mac || Sys.Offline) return false;
        try
        {
            act = action;
            if (!installed)
            {
                var t = new EventType { Class = 0x6B657962 /* 'keyb' */, Kind = 5 /* pressed */ };
                if (InstallEventHandler(GetApplicationEventTarget(), &OnKey, 1, &t, IntPtr.Zero, null) != 0) return false;
                installed = true;
            }
            IntPtr k;
            int r = RegisterEventHotKey(Place(v), (uint)v >> 16, new KeyId { Signature = 0x42726467 /* 'Brdg' */, Id = 1 }, GetApplicationEventTarget(), 0, &k);
            if (r != 0) { Log.Write("panel shortcut: " + r); return false; }
            registered = k; return true;
        }
        catch (Exception e) { Log.Write("panel shortcut: " + e.Message); return false; }
    }

    public static void Clear() { if (registered != IntPtr.Zero) { UnregisterEventHotKey(registered); registered = IntPtr.Zero; } }
}
