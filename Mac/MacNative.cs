using System.IO;
using System.Runtime.InteropServices;
using Avalonia.Threading;

namespace Bridge;

/// <summary>System calls around the app itself: helper programs and the keyboard layout (the same as in Tidy).</summary>
public static unsafe class MacNative
{
    static class C
    {
        public const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon", CoreServices = "/System/Library/Frameworks/CoreServices.framework/CoreServices",
            CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        [DllImport("libc")] public static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
        [DllImport("libc")] public static extern IntPtr* _NSGetEnviron();
        // posix_spawnattr_t is one pointer on macOS (spawn.h); these return the error number instead of setting errno
        [DllImport("libc")] public static extern int posix_spawnattr_init(IntPtr* attr);
        [DllImport("libc")] public static extern int posix_spawnattr_setflags(IntPtr* attr, short flags);
        [DllImport("libc")] public static extern int posix_spawnattr_destroy(IntPtr* attr);
        [DllImport("libc")] public static extern int posix_spawn(int* pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr fileActions, IntPtr* attr, IntPtr* argv, IntPtr envp);
        [DllImport(Carbon)] public static extern IntPtr TISCopyCurrentKeyboardLayoutInputSource();
        [DllImport(Carbon)] public static extern IntPtr TISCopyCurrentASCIICapableKeyboardLayoutInputSource();
        [DllImport(Carbon)] public static extern IntPtr TISGetInputSourceProperty(IntPtr source, IntPtr key);
        [DllImport(Carbon)] public static extern byte LMGetKbdType();
        [DllImport(CoreServices)] public static extern int UCKeyTranslate(IntPtr layout, ushort code, ushort action, uint modifiers, uint keyboard, uint options, uint* deadKeys, nuint max, nuint* length, char* text);
        [DllImport(CoreFoundation)] public static extern IntPtr CFDataGetBytePtr(IntPtr data);
        [DllImport(CoreFoundation)] public static extern void CFRelease(IntPtr obj);
        [DllImport(CoreFoundation)] public static extern IntPtr CFNotificationCenterGetDistributedCenter();
        [DllImport(CoreFoundation)] public static extern void CFNotificationCenterAddObserver(IntPtr center, IntPtr observer, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void> callback, IntPtr name, IntPtr obj, nint suspension);

        /// <summary>The value of an exported CFStringRef constant.</summary>
        public static IntPtr Constant(string library, string name) => *(IntPtr*)NativeLibrary.GetExport(NativeLibrary.Load(library), name);
    }

    // ---------- programs ----------

    public static bool CanWrite(string path) => OperatingSystem.IsMacOS() && C.access(path, 2 /* W_OK */) == 0;

    /// <summary>
    /// Starts a program in a session of its own. launchd ends everything left in Bridge's process group when Bridge quits, and
    /// Process.Start can't leave that group; here the new session exists before the first line of the program runs.
    /// </summary>
    public static void SpawnDetached(string exe, params string[] args)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        const short SetSid = 0x0400;   // POSIX_SPAWN_SETSID
        var texts = args.Prepend(exe).Select(Marshal.StringToCoTaskMemUTF8).ToArray();
        try
        {
            var argv = stackalloc IntPtr[texts.Length + 1];
            for (int i = 0; i < texts.Length; i++) argv[i] = texts[i];
            argv[texts.Length] = IntPtr.Zero;
            IntPtr attr; int pid, error = C.posix_spawnattr_init(&attr);
            if (error == 0)
            {
                error = C.posix_spawnattr_setflags(&attr, SetSid);
                if (error == 0) error = C.posix_spawn(&pid, exe, IntPtr.Zero, &attr, argv, *C._NSGetEnviron());
                C.posix_spawnattr_destroy(&attr);
            }
            if (error != 0) throw new IOException($"{exe} could not be started (error {error})");
        }
        finally { foreach (var t in texts) Marshal.FreeCoTaskMem(t); }
    }

    [DllImport("libc")] static extern uint getuid();
    public static uint UserId => OperatingSystem.IsMacOS() ? getuid() : 501;

    // ---------- keyboard layout (main thread only, says TextInputSources.h) ----------

    /// <summary>
    /// The key that types this letter. Shortcuts are registered by key position, and S sits elsewhere on Turkish F or Dvorak.
    /// With a layout that has no such letter (Russian…) the user's last Latin layout decides.
    /// </summary>
    public static uint KeyCode(char letter, uint usual)
    {
        if (!OperatingSystem.IsMacOS()) return usual;
        try
        {
            var key = C.Constant(C.Carbon, "kTISPropertyUnicodeKeyLayoutData"); uint keyboard = C.LMGetKbdType();
            var text = stackalloc char[4];
            for (int pass = 0; pass < 2; pass++)
            {
                var source = pass == 0 ? C.TISCopyCurrentKeyboardLayoutInputSource() : C.TISCopyCurrentASCIICapableKeyboardLayoutInputSource();
                if (source == IntPtr.Zero) continue;
                try
                {
                    var data = C.TISGetInputSourceProperty(source, key);   // owned by the source; missing for a few old layouts
                    if (data == IntPtr.Zero) continue;
                    var layout = C.CFDataGetBytePtr(data);
                    for (ushort code = 0; code < 128; code++)
                    {
                        uint dead = 0; nuint length = 0;
                        if (C.UCKeyTranslate(layout, code, 0 /* key down */, 0, keyboard, 1 /* no dead keys */, &dead, 4, &length, text) == 0 && length == 1 && text[0] == letter) return code;
                    }
                }
                finally { C.CFRelease(source); }
            }
        }
        catch (Exception e) { Log.Write("macOS: " + e.Message); }
        return usual;
    }

    static Action _layoutChanged;
    [UnmanagedCallersOnly] static void OnLayout(IntPtr center, IntPtr observer, IntPtr name, IntPtr obj, IntPtr info) => Dispatcher.UIThread.Post(() => _layoutChanged?.Invoke());

    /// <summary>Calls back whenever the user switches to another keyboard layout.</summary>
    public static void WatchKeyboardLayout(Action changed)
    {
        if (!OperatingSystem.IsMacOS()) return;
        bool first = _layoutChanged == null; _layoutChanged = changed;
        if (!first) return;
        try { C.CFNotificationCenterAddObserver(C.CFNotificationCenterGetDistributedCenter(), IntPtr.Zero, &OnLayout, C.Constant(C.Carbon, "kTISNotifySelectedKeyboardInputSourceChanged"), IntPtr.Zero, 4 /* deliver immediately */); }
        catch (Exception e) { Log.Write("macOS: " + e.Message); }
    }
}
