using System;
using System.Collections.Generic;

namespace Bridge
{
    /// <summary>
    /// What Bridge remembers about the speed of each computer's line while it runs, and what follows from it: how fast a
    /// stream starts, and what happens after it ended. Shared by both versions; it touches no window and no network.
    /// </summary>
    public class StreamPolicy
    {
        readonly Dictionary<Computer, Tuple<DateTime, int>> speeds = new Dictionary<Computer, Tuple<DateTime, int>>();  // last measured line speed
        readonly Dictionary<Computer, DateTime> lastDrop = new Dictionary<Computer, DateTime>();
        /// <summary>Minutes until a slow stream's line is measured again.</summary>
        public int ProbeMinutes = 3;
        int autoRetries;     // reconnects in a row after the line dropped

        /// <summary>A measurement still good enough to use, or -1: a good one counts for 10 minutes, one too low for this picture only for one.</summary>
        public int CachedSpeed(Computer c, int wantedKbps)
        {
            Tuple<DateTime, int> known;
            return speeds.TryGetValue(c, out known) && (DateTime.Now - known.Item1).TotalMinutes < (known.Item2 * 0.7 >= wantedKbps ? 10 : 1) ? known.Item2 : -1;
        }

        public void Measured(Computer c, int kbps) { speeds[c] = Tuple.Create(DateTime.Now, kbps); }

        /// <summary>
        /// The user chose a quality by hand: forget the limit from a drop and measure again.
        /// </summary>
        public void ClearCap(Computer c)
        {
            c.KbpsCap = 0; c.KbpsCapAt = null;
            speeds.Remove(c);
        }

        /// <summary>
        /// The speed limit a stream starts with, 0 = none. The measured speed decides (about 70% of it, room for everything else
        /// on the line). A limit from a recent drop still counts for a while; without a measurement (an older Kopru there) longer.
        /// </summary>
        public static int StartCap(Computer c, int speedKbps)
        {
            int cap = speedKbps > 0 ? Math.Max(3000, (int)(speedKbps * 0.7)) : 0;
            int dropCap = c.FreshCap(speedKbps > 0);
            if (dropCap > 0) cap = cap > 0 ? Math.Min(cap, dropCap) : dropCap;
            if (cap > 0) Log.Write("speed limit " + cap + " kbps (measured " + speedKbps + ", after-drop " + dropCap + ")");
            return cap;
        }

        /// <summary>
        /// A stream that broke off ("Connection terminated: -1") is reopened by itself, at the same speed: usually the network
        /// was only gone for a moment. Only when it breaks off again within 10 minutes the speed is lowered for a while.
        /// After a long trouble-free session the limit is eased step by step. The caller saves the settings.
        /// Returns true when it should be reopened now.
        /// </summary>
        public bool Ended(Computer c, bool dropped, int usedKbps, double minutes)
        {
            if (dropped)
            {
                DateTime prev;
                c.KbpsCap = Sys.CapAfterDrop(usedKbps, lastDrop.TryGetValue(c, out prev) ? prev : (DateTime?)null, DateTime.Now);
                c.KbpsCapAt = c.KbpsCap > 0 ? DateTime.Now.ToString("o") : null;
                lastDrop[c] = DateTime.Now;
                if (c.KbpsCap > 0) ProbeMinutes = Math.Min(60, Math.Max(3, ProbeMinutes) * 2);   // full speed didn't hold: wait longer before the next try
                speeds.Remove(c);   // measure again before reconnecting
                Log.Write("stream dropped after " + minutes.ToString("0.0") + " min at " + usedKbps + " kbps; limit now " + (c.KbpsCap > 0 ? c.KbpsCap.ToString() : "none"));
                if (minutes > 3) autoRetries = 0;
                if (autoRetries >= 3) return false;
                autoRetries++;
                return true;
            }
            autoRetries = 0;
            if (c.KbpsCap > 0 && minutes >= 5)
            {
                c.KbpsCap = (int)(c.KbpsCap * 1.25);
                if (c.KbpsCap >= 150000) c.KbpsCap = 0;
                c.KbpsCapAt = DateTime.Now.ToString("o");
                Log.Write("good session (" + minutes.ToString("0") + " min); limit raised to " + c.KbpsCap);
            }
            return false;
        }
    }
}
