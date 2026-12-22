using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Bridge;

/// <summary>
/// Bridge's own password on a Mac: only its salted hash is kept, in the login keychain ("Creaps.Bridge"), so deleting the
/// settings file doesn't unlock Bridge. Other computers' passwords are never stored, on no system.
/// </summary>
public static class Keychain
{
    public enum Result { Ok, Missing, Refused }

    const string Service = "Creaps.Bridge", Account = "lock";
    /// <summary>Tests and the development preview keep it in their own data folder instead of the real keychain.</summary>
    static bool UseFile => !MacSys.Mac || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CREAPS_DATA_DIR"));
    static string FilePath => Path.Combine(AppConfig.Dir, "lock.txt");

    /// <summary>What the last Fill found. Refused = macOS asked and the answer was no: never treat that as "no password".</summary>
    public static Result Last { get; private set; } = Result.Missing;

    public static Result Fill(AppConfig c)
    {
        string v = null;
        if (UseFile) { try { if (File.Exists(FilePath)) v = File.ReadAllText(FilePath); } catch { } Last = v == null ? Result.Missing : Result.Ok; }
        else Last = Read(Service, Account, out v);
        var p = (v ?? "").Split(':');
        if (p.Length == 2 && p[0].Length > 0 && p[1].Length > 0) { c.PassSalt = p[0]; c.PassHash = p[1]; }
        else { c.PassSalt = c.PassHash = null; if (Last == Result.Ok) Last = Result.Missing; }
        return Last;
    }

    public static bool Save(AppConfig c)
    {
        var v = c.PassSalt + ":" + c.PassHash;
        if (!UseFile) return Write(Service, Account, v);
        try { Directory.CreateDirectory(AppConfig.Dir); File.WriteAllText(FilePath, v); return true; } catch { return false; }
    }

    // ---- Security framework
    const string Sec = "/System/Library/Frameworks/Security.framework/Security", CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    [DllImport(Sec)] static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);
    [DllImport(Sec)] static extern int SecItemAdd(IntPtr attributes, IntPtr result);
    [DllImport(Sec)] static extern int SecItemUpdate(IntPtr query, IntPtr attributes);
    [DllImport(Sec)] static extern int SecItemDelete(IntPtr query);
    [DllImport(CF)] static extern IntPtr CFDictionaryCreateMutable(IntPtr alloc, nint capacity, IntPtr keys, IntPtr values);
    [DllImport(CF)] static extern void CFDictionarySetValue(IntPtr d, IntPtr key, IntPtr value);
    [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, [MarshalAs(UnmanagedType.LPUTF8Str)] string s, uint encoding);
    [DllImport(CF)] static extern IntPtr CFDataCreate(IntPtr alloc, byte[] bytes, nint length);
    [DllImport(CF)] static extern IntPtr CFDataGetBytePtr(IntPtr data);
    [DllImport(CF)] static extern nint CFDataGetLength(IntPtr data);
    [DllImport(CF)] static extern void CFRelease(IntPtr o);

    const int Success = 0, NotFound = -25300;

    static IntPtr Address(string lib, string name) => NativeLibrary.GetExport(NativeLibrary.Load(lib), name);
    static IntPtr Constant(string name) => Marshal.ReadIntPtr(Address(name.StartsWith("kSec") ? Sec : CF, name));

    /// <summary>A dictionary of constants; strings and bytes are put in as CoreFoundation objects (the dictionary keeps them).</summary>
    static IntPtr Dict(params (string key, object value)[] items)
    {
        var d = CFDictionaryCreateMutable(IntPtr.Zero, 0, Address(CF, "kCFTypeDictionaryKeyCallBacks"), Address(CF, "kCFTypeDictionaryValueCallBacks"));
        foreach (var (key, value) in items)
        {
            if (value is string s && s.StartsWith("k")) { CFDictionarySetValue(d, Constant(key), Constant(s)); continue; }
            var o = value is byte[] b ? CFDataCreate(IntPtr.Zero, b, b.Length) : CFStringCreateWithCString(IntPtr.Zero, ((Raw)value).Text, 0x08000100);
            CFDictionarySetValue(d, Constant(key), o); CFRelease(o);
        }
        return d;
    }
    sealed record Raw(string Text);

    static IntPtr Item(string service, string account, params (string, object)[] more) => Dict(new (string, object)[]
        { ("kSecClass", "kSecClassGenericPassword"), ("kSecAttrService", new Raw(service)), ("kSecAttrAccount", new Raw(account)) }.Concat(more).ToArray());

    public static Result Read(string service, string account, out string value)
    {
        value = null;
        try
        {
            var q = Item(service, account, ("kSecReturnData", "kCFBooleanTrue"), ("kSecMatchLimit", "kSecMatchLimitOne"));
            int r = SecItemCopyMatching(q, out var data); CFRelease(q);
            if (r == NotFound) return Result.Missing;
            if (r != Success || data == IntPtr.Zero) { Log.Write("keychain read: " + r); return Result.Refused; }
            var b = new byte[(int)CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), b, 0, b.Length); CFRelease(data);
            value = Encoding.UTF8.GetString(b);
            return Result.Ok;
        }
        catch (Exception e) { Log.Write("keychain read: " + e.Message); return Result.Refused; }
    }

    public static bool Write(string service, string account, string value)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            var q = Item(service, account); var change = Dict(("kSecValueData", bytes));
            int r = SecItemUpdate(q, change); CFRelease(q); CFRelease(change);
            if (r == NotFound) { var add = Item(service, account, ("kSecAttrLabel", new Raw("Bridge")), ("kSecValueData", bytes)); r = SecItemAdd(add, IntPtr.Zero); CFRelease(add); }
            if (r != Success) Log.Write("keychain write: " + r);
            return r == Success;
        }
        catch (Exception e) { Log.Write("keychain write: " + e.Message); return false; }
    }

    public static bool Delete(string service, string account) { var q = Item(service, account); int r = SecItemDelete(q); CFRelease(q); return r == Success; }
}
