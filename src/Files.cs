using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Bridge
{
    /// <summary>
    /// Files go through Tailscale's own file sending (Taildrop): encrypted, only between the user's own devices,
    /// and Tailscale puts them in the other PC's Downloads folder by itself.
    /// </summary>
    public static class Files
    {
#if !MAC
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out string path);
#endif

        /// <summary>The user's Downloads folder, where Tailscale puts received files.</summary>
        public static string Downloads()
        {
#if !MAC
            try
            {
                string p;
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0 && !string.IsNullOrEmpty(p)) return p;
            }
            catch { }
#endif
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        /// <summary>The other PC's Tailscale address, found by its address or its computer name. Null when it isn't on the user's Tailscale.</summary>
        public static string TailscaleAddress(Computer c)
        {
            if (Sys.FindTailscale() == null) return null;
            if (Sys.IsTailscale(c.Address)) return c.Address;
            foreach (var p in Sys.TailscaleNodes(6000))
            {
                var v4 = Sys.NodeAddresses(p).FirstOrDefault(Sys.IsTailscale);
                if (v4 == null) continue;
                var host = p.ContainsKey("HostName") ? p["HostName"] as string : null;
                var dns = p.ContainsKey("DNSName") ? p["DNSName"] as string : null;
                var shortDns = string.IsNullOrEmpty(dns) ? null : dns.Split('.')[0];
                if (string.Equals(host, c.Name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(shortDns, c.Name, StringComparison.OrdinalIgnoreCase))
                    return v4;
            }
            return null;
        }

        /// <summary>
        /// Sends files and folders (a folder goes as one .zip). Each file is fed to Tailscale through a pipe, so the bytes
        /// written are the bytes sent: that drives the progress bar. Returns null on success, "" when cancelled, else a message.
        /// </summary>
        public static string Send(Computer c, string[] paths, Action<string, long, long> progress, CancellationToken cancel)
        {
            var ts = Sys.FindTailscale();
            if (ts == null) return Loc.T("files.nots");
            var ip = TailscaleAddress(c);
            if (ip == null) return Loc.F("files.notonts", c.Name);

            var temp = new List<string>();
            try
            {
                var send = new List<string>();
                foreach (var p in paths)
                {
                    if (cancel.IsCancellationRequested) return "";
                    if (Directory.Exists(p))
                    {
                        progress(Loc.F("files.zipping", new DirectoryInfo(p).Name), 0, 0);
                        var dir = Path.Combine(Path.GetTempPath(), "Bridge-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                        Directory.CreateDirectory(dir);
                        var zip = Path.Combine(dir, new DirectoryInfo(p).Name + ".zip");
#if MAC
                        MacFiles.Zip(p, zip, cancel);   // names Windows can read, no .DS_Store, links not followed
                        if (cancel.IsCancellationRequested) { temp.Add(dir); return ""; }
#else
                        ZipFile.CreateFromDirectory(p, zip, CompressionLevel.Fastest, true);
#endif
                        temp.Add(dir);
                        send.Add(zip);
                    }
                    else if (File.Exists(p)) send.Add(p);
                }
                if (send.Count == 0) return Loc.T("files.nothing");

                long total = send.Sum(x => new FileInfo(x).Length), done = 0;
                Log.Write("send " + send.Count + " file(s), " + total + " bytes to " + c.Name + " (" + ip + ")");
                foreach (var file in send)
                {
                    var name = Path.GetFileName(file);
#if MAC
                    name = MacFiles.WindowsName(name);
#endif
                    var psi = new ProcessStartInfo(ts, "file cp --name " + Sys.Quote(name) + " - " + ip + ":")
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                        StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8
                    };
                    using (var proc = Process.Start(psi))
                    {
                        var err = proc.StandardError.ReadToEndAsync();
                        proc.StandardOutput.ReadToEndAsync();
                        try
                        {
                            using (var src = File.OpenRead(file))
                            {
                                var dst = proc.StandardInput.BaseStream;
                                var buf = new byte[64 * 1024];
                                int n;
                                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                                {
                                    if (cancel.IsCancellationRequested) { try { proc.Kill(); } catch { } return ""; }
                                    dst.Write(buf, 0, n);
                                    done += n;
                                    progress(name, done, total);
                                }
                                dst.Flush();
                            }
                        }
                        catch (IOException) { /* Tailscale closed the pipe: the exit code and message below say why */ }
                        try { proc.StandardInput.Close(); } catch { }
                        while (!proc.WaitForExit(200))
                            if (cancel.IsCancellationRequested) { try { proc.Kill(); } catch { } return ""; }
                        if (proc.ExitCode != 0)
                        {
                            var e = (err.Wait(1000) ? err.Result : "").Trim();
                            Log.Write("file cp exit " + proc.ExitCode + ": " + e);
                            return Explain(c, e);
                        }
                    }
                }
                return null;
            }
            catch (Exception ex) { Log.Write("send: " + ex); return Loc.F("files.failed.detail", ex.Message); }
            finally
            {
                foreach (var d in temp) try { Directory.Delete(d, true); } catch { }
            }
        }

        static string Explain(Computer c, string e)
        {
            if (e.Contains("not enabled") || e.Contains("Send Files") || e.Contains("Taildrop"))
                return Loc.T("files.taildropoff");
            if (e.Contains("offline") || e.Contains("no route") || e.Contains("timeout"))
                return Loc.F("files.offline", c.Name);
            return Loc.F("files.failed.detail", e.Length > 300 ? e.Substring(0, 300) : e);
        }
    }
}
