using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Bridge;

/// <summary>Opening files on a Mac, and making files ready for a Windows computer.</summary>
public static class MacFiles
{
    static void Run(string exe, params string[] args)
    {
        if (!MacSys.Mac) return;
        try { var psi = new ProcessStartInfo(exe) { UseShellExecute = false }; foreach (var a in args) psi.ArgumentList.Add(a); psi.Environment.Remove("TAILSCALE_BE_CLI"); /* "open" hands it on: Tailscale would start without its window */ using var p = Process.Start(psi); }
        catch (Exception e) { Log.Write("open: " + e.Message); }
    }

    public static void Open(string path) => Run("/usr/bin/open", "--", path);
    public static void Reveal(string path) => Run("/usr/bin/open", "-R", "--", path);
    public static void OpenUrl(string url) => Run("/usr/bin/open", url);
    public static void OpenApp(string bundle) => Run("/usr/bin/open", "-a", bundle);

    /// <summary>Runs a system tool and returns its output ("" if it can't run).</summary>
    public static async Task<(int exit, string output)> Tool(string exe, int timeoutMs, params string[] args)
    {
        if (!MacSys.Mac) return (-1, "");
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a); psi.Environment.Remove("TAILSCALE_BE_CLI"); /* "open" hands it on: Tailscale would start without its window */
            using var p = Process.Start(psi);
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, ""); }
            return (p.ExitCode, await o + await e);
        }
        catch { return (-1, ""); }
    }

    /// <summary>
    /// A file name Windows accepts: letters with accents as one character (a Mac may store "ş" as s + cedilla), no
    /// characters Windows forbids, no dot or space at the end, none of its reserved names.
    /// </summary>
    public static string WindowsName(string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in name.Normalize(NormalizationForm.FormC)) sb.Append(ch < 32 || "<>:\"/\\|?*".Contains(ch) ? '_' : ch);
        var s = sb.ToString().TrimEnd('.', ' ');
        if (s.Length == 0) return "_";
        var stem = s.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        bool reserved = stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9';
        return reserved ? "_" + s : s;
    }

    /// <summary>Packs a folder (with its own name inside) for Windows. Links are left out, so nothing outside the folder is sent.</summary>
    public static void Zip(string folder, string zip, CancellationToken cancel)
    {
        using var z = ZipFile.Open(zip, ZipArchiveMode.Create, Encoding.UTF8);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(DirectoryInfo dir, string inside)
        {
            bool any = false;
            foreach (var e in dir.EnumerateFileSystemInfos().OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                if (cancel.IsCancellationRequested) return;
                if (e.Name == ".DS_Store" || (e.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                any = true;
                // "a?.txt" and "a*.txt" would both become "a_.txt"; Windows also sees A.txt and a.txt as one
                string name = WindowsName(e.Name), path = inside + name;
                for (int i = 2; !used.Add(path); i++) path = inside + Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name);
                if (e is DirectoryInfo d) Add(d, path + "/"); else z.CreateEntryFromFile(e.FullName, path, CompressionLevel.Fastest);
            }
            if (!any) z.CreateEntry(inside);   // keep empty folders
        }
        var root = new DirectoryInfo(folder);
        Add(root, WindowsName(root.Name) + "/");
    }
}
