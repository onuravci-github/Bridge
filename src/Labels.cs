using System;

namespace Bridge
{
    /// <summary>Texts both versions build the same way.</summary>
    public static partial class Theme
    {
        /// <summary>Labels for Sys.Profiles, in the same order, worded for this screen ("2K 60 FPS").</summary>
        public static string[] QualityItems()
        {
            int w, h, hz;
            Sys.NativeMode(out w, out h, out hz);
            string res = h >= 2160 ? "4K" : h >= 1440 ? "2K" : h >= 1080 ? "1080p" : h + "p";
            return new[]
            {
                Loc.F("q.auto", res),
                Loc.F("q.hq", res),
                hz > 60 ? Loc.F("q.fps.comp", res, hz) : Loc.F("q.fps", res, hz),
                Loc.F("q.fps30", res),
                Loc.T("q.smooth"),
            };
        }

        /// <summary>Short labels for the panel button, same order as Sys.Profiles.</summary>
        public static string[] QualityShort()
        {
            int w, h, hz;
            Sys.NativeMode(out w, out h, out hz);
            string res = h >= 2160 ? "4K" : h >= 1440 ? "2K" : h >= 1080 ? "1080p" : h + "p";
            return new[] { res + " 60", res + " 60 HQ", res + " " + hz, res + " 30 HQ", "1080p" };
        }
    }
}
