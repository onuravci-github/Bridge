using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Creaps.Updates;

namespace Bridge;

/// <summary>
/// Updates from the same GitHub releases as the Windows version. A release that has no Mac file yet is simply not offered.
/// The new version is checked with SHA-256, swapped in after Bridge has closed, and opened again.
/// </summary>
public static class MacUpdate
{
    const string Repo = "onuravci-github/Bridge";
    public static string Arch => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
    public const string Page = "https://github.com/" + Repo + "/releases/latest";
    /// <summary>Self-test: show the update controls.</summary>
    public static bool Pretend;
    /// <summary>Only an app in Applications can be replaced; anywhere else there is no update check.</summary>
    public static bool CanUpdate => Pretend || LoginItem.Bundle != null;
    /// <summary>A standard user can't replace an app an administrator installed: said before anything is downloaded.</summary>
    public static bool MayReplace => LoginItem.Bundle is { } b && MacNative.CanWrite(b) && MacNative.CanWrite(Path.GetDirectoryName(b));

    /// <summary>What a release offers this Mac. body = GitHub's answer for releases/latest.</summary>
    public static UpdateInfo Read(string body, string arch, string current)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var info = new UpdateInfo { Version = (S(r, "tag_name") ?? "").TrimStart('v'), Title = S(r, "name"), Status = UpdateStatus.UpToDate };
        info.SetupName = $"Bridge-{info.Version}-Mac-{arch}.zip";
        foreach (var a in r.GetProperty("assets").EnumerateArray())
        {
            if (S(a, "name") == info.SetupName) info.SetupUrl = S(a, "browser_download_url");
            if (S(a, "name") == info.SetupName + ".sha256") info.ShaUrl = S(a, "browser_download_url");
        }
        var notes = (S(r, "body") ?? "").Replace("\r\n", "\n");
        int tr = notes.IndexOf("## Türkçe", StringComparison.Ordinal);
        info.NotesEnglish = (tr < 0 ? notes : notes[..tr]).Trim(); info.NotesTurkish = tr < 0 ? null : notes[(tr + 9)..].Trim();
        if (info.SetupUrl != null && info.ShaUrl != null && UpdateCheck.BelongsToRepo(info.SetupUrl, Repo) && UpdateCheck.BelongsToRepo(info.ShaUrl, Repo) && UpdateCheck.CompareVersions(info.Version, current) > 0)
            info.Status = UpdateStatus.Available;
        info.Message = "Release " + info.Version;
        return info;
    }

    static HttpClient Http(int seconds)
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(seconds) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Creaps-Bridge/" + Sys.Version);
        return h;
    }

    public static async Task<UpdateInfo> Check()
    {
        try { using var http = Http(30); return Read(await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"), Arch, Sys.Version); }
        catch (Exception e) { return new UpdateInfo { Status = UpdateStatus.Failed, Message = e.Message }; }
    }

    // $1 Bridge's process, $2 the installed app, $3 the new app, $4 the download folder, $5 the log. Paths are arguments, never part of
    // this text. The copy is made next to the old version first, so the change itself is two renames; if anything fails, the old
    // version stays or comes back. (The same as in Tidy.)
    public const string Swap = """
        (: >"$5") 2>/dev/null && exec >"$5" 2>&1
        n=0
        while kill -0 "$1" 2>/dev/null; do
          n=$((n+1)); if [ $n -gt 300 ]; then echo "Bridge did not close"; rm -rf "$4"; exit 1; fi
          sleep 0.2
        done
        rm -rf "$2.new" "$2.old"
        if [ -e "$2.new" ] || [ -e "$2.old" ]; then echo "files of an earlier update are in the way"
        elif ${COPY:-/usr/bin/ditto} "$3" "$2.new" && mv "$2" "$2.old"; then
          if mv "$2.new" "$2"; then rm -rf "$2.old"; else mv "$2.old" "$2"; fi
        fi
        rm -rf "$2.new" "$4"
        ${OPEN:-/usr/bin/open} "$2" || { sleep 2; ${OPEN:-/usr/bin/open} "$2"; }
        """;

    /// <summary>
    /// Downloads, checks and unpacks the new version, then leaves the rest to a small script and quits Bridge.
    /// Returns what went wrong; nothing was changed then.
    /// </summary>
    public static async Task<string> Install(UpdateInfo info, AppConfig cfg, Action quit)
    {
        var bundle = LoginItem.Bundle;
        if (bundle == null) return "not in Applications";
        var dir = Directory.CreateTempSubdirectory("bridge-update-").FullName;
        try
        {
            var fresh = await Task.Run(() => Download(info, dir));
            cfg.Updating = info.Version; cfg.Save();
            MacNative.SpawnDetached("/bin/sh", "-c", Swap.Replace("\r", ""), "bridge-update", Environment.ProcessId.ToString(), bundle, fresh, dir, Path.Combine(AppConfig.Dir, "update.log"));
        }
        catch (Exception e)
        {
            Log.Write("update: " + e);
            cfg.Updating = null; cfg.Save(); try { Directory.Delete(dir, true); } catch { }
            return string.IsNullOrWhiteSpace(e.Message) ? e.GetType().Name : e.Message;
        }
        quit();
        return null;
    }

    static async Task<string> Download(UpdateInfo info, string dir)
    {
        using var http = Http(30);
        var zip = Path.Combine(dir, info.SetupName);
        // HttpClient's own limit ends when the headers arrive. This one starts again with every piece: slow is fine, silent is not
        var quiet = TimeSpan.FromSeconds(60);
        using var stalled = new CancellationTokenSource(quiet);
        await using (var from = await http.GetStreamAsync(info.SetupUrl, stalled.Token))
        await using (var to = File.Create(zip))
        {
            var buffer = new byte[1 << 16]; int n;
            while ((n = await from.ReadAsync(buffer, stalled.Token)) > 0) { await to.WriteAsync(buffer.AsMemory(0, n)); stalled.CancelAfter(quiet); }
        }
        var want = UpdateCheck.ExpectedHash(await http.GetStringAsync(info.ShaUrl), info.SetupName);
        if (want == null || !string.Equals(want, UpdateCheck.HexSha256(zip), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 mismatch");
        var (exit, output) = await MacFiles.Tool("/usr/bin/ditto", 120_000, "-x", "-k", zip, dir);
        var fresh = Path.Combine(dir, "Bridge.app");
        if (exit != 0 || !File.Exists(Path.Combine(fresh, "Contents/MacOS/Bridge"))) throw new InvalidDataException("Bad update package: " + output);
        return fresh;
    }
}
