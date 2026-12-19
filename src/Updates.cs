using System;
using System.Text.RegularExpressions;
using Creaps.Updates;

namespace Bridge
{
    /// <summary>
    /// Bridge's side of the Creaps updates (UpdateCheck.cs is the shared, unchanged part): find out whether this is an
    /// installed copy, decide what to show for a check, and build the "Bridge x.y.z is ready" notification.
    /// Installing is done by the Creaps Installer (CreapsSetup.exe --update), never by Bridge.
    /// </summary>
    public static class Updater
    {
        /// <summary>This installed copy, or null for a dev build (no CreapsSetup.exe next to the exe): no update UI at all.</summary>
        public static InstalledApp App;

        public enum Outcome { Nothing, Notify, UpToDate, Failed }

        public static void Init(string folder)
        {
            App = UpdateCheck.FindInstalled(folder);
            // Tests: a local fake GitHub (plain HTTP is accepted only from localhost, see UpdateCheck.BelongsToRepo).
            var api = Environment.GetEnvironmentVariable("CREAPS_GITHUB_API");
            if (api != null && (api.StartsWith("http://localhost:", StringComparison.Ordinal) || api.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)))
            {
                UpdateCheck.ApiBase = api;
                UpdateCheck.DownloadBase = api;
            }
        }

        /// <summary>What to show after a check. Automatic checks stay silent unless there is something new and not skipped.</summary>
        public static Outcome Decide(UpdateInfo info, bool manual, string skippedVersion)
        {
            if (info.Status == UpdateStatus.Available)
                return !manual && skippedVersion != null && UpdateCheck.CompareVersions(info.Version, skippedVersion) == 0 ? Outcome.Nothing : Outcome.Notify;
            if (!manual) return Outcome.Nothing;
            return info.Status == UpdateStatus.UpToDate ? Outcome.UpToDate : Outcome.Failed;
        }

        public static DateTime LastCheck(AppConfig cfg)
        {
            DateTime d;
            return cfg.LastUpdateCheck != null && DateTime.TryParse(cfg.LastUpdateCheck, null, System.Globalization.DateTimeStyles.RoundtripKind, out d)
                ? d.ToUniversalTime() : DateTime.MinValue;
        }

        /// <summary>"Bridge 0.0.2 is ready" with what's new and Update / Later / Skip this version. Waits while a stream is on screen.</summary>
        public static Note Notice(UpdateInfo info, Action update, Action skip)
        {
            var n = new Note { Kind = NoteKind.Update, Important = true, Seconds = 25 };
            n.Title = Loc.F("upd.ready", "Bridge", info.Version);
            n.Text = Summary(info.Notes(Loc.Lang));
            n.Click = update;
            n.Buttons.Add(new NoteButton(Loc.T("upd.update"), true, update));
            n.Buttons.Add(new NoteButton(Loc.T("upd.later"), false, null));
            n.Buttons.Add(new NoteButton(Loc.T("upd.skip"), false, skip));
            return n;
        }

        /// <summary>Release notes (Markdown) as one short plain paragraph for the notification.</summary>
        public static string Summary(string notes)
        {
            if (string.IsNullOrWhiteSpace(notes)) return Loc.T("upd.nonotes");
            var lines = notes.Replace("\r\n", "\n").Split('\n');
            var sb = new System.Text.StringBuilder();
            foreach (var raw in lines)
            {
                var l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("#")) continue;
                l = Regex.Replace(l, @"^([-*+]|\d+\.)\s+", "");
                l = Regex.Replace(l, @"\[([^\]]+)\]\([^)]*\)", "$1");
                l = l.Replace("**", "").Replace("`", "");
                if (sb.Length > 0) sb.Append(sb[sb.Length - 1] == '.' || sb[sb.Length - 1] == ':' ? " " : ". ");
                sb.Append(l);
                if (sb.Length > 240) break;
            }
            var s = sb.ToString();
            return s.Length > 240 ? s.Substring(0, 237).TrimEnd() + "..." : (s.Length == 0 ? Loc.T("upd.nonotes") : s);
        }
    }
}
