using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Bridge
{
    /// <summary>
    /// The monitors of this PC, and switching which one is the main one. Sunshine picks the main monitor when a stream starts
    /// and then stays with that monitor, whichever is the main one later (seen in its log and in its refresh_displays()). So
    /// the PC that watches has to open the picture again after a switch (ClipSync.SetScreen, then ScreenArrived).
    /// The original main monitor is put back when the stream ends, not in the short gap while the picture opens again.
    /// </summary>
    public static class Screens
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string dev, uint i, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string dev, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, ref DEVMODE dm, IntPtr hwnd, uint flags, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string dev, IntPtr dm, IntPtr hwnd, uint flags, IntPtr lParam);

        const int ATTACHED = 0x1, PRIMARY = 0x4;
        const int DM_POSITION = 0x20;
        const uint CDS_UPDATEREGISTRY = 0x1, CDS_SET_PRIMARY = 0x10, CDS_NORESET = 0x10000000;

        public class Monitor
        {
            public int Number;          // the number Windows shows in display settings (\\.\DISPLAY2 = 2)
            public string Device;
            public int Width, Height, X, Y;
            public bool Primary;
        }

        public static List<Monitor> List()
        {
            var list = new List<Monitor>();
            for (uint i = 0; i < 32; i++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if ((dd.StateFlags & ATTACHED) == 0) continue;
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                if (!EnumDisplaySettings(dd.DeviceName, -1, ref dm)) continue;
                var m = Regex.Match(dd.DeviceName, @"(\d+)$");
                list.Add(new Monitor
                {
                    Number = m.Success ? int.Parse(m.Groups[1].Value) : (int)i + 1,
                    Device = dd.DeviceName, Width = dm.dmPelsWidth, Height = dm.dmPelsHeight,
                    X = dm.dmPositionX, Y = dm.dmPositionY, Primary = (dd.StateFlags & PRIMARY) != 0
                });
            }
            return list.OrderBy(x => x.Number).ToList();
        }

        /// <summary>The number of the monitor in the picture sent right now, 0 = not known.</summary>
        public static int Shown(List<Monitor> all) { return At(all, Sys.HostPicture()); }

        /// <summary>The monitor at this place, counted from the top left of all monitors together; 0 = none.</summary>
        public static int At(List<Monitor> all, System.Drawing.Point? place)
        {
            if (place == null || all.Count == 0) return 0;
            int left = all.Min(x => x.X), top = all.Min(x => x.Y);
            var hit = all.FirstOrDefault(x => x.X - left == place.Value.X && x.Y - top == place.Value.Y);
            return hit == null ? 0 : hit.Number;
        }

        /// <summary>Makes the monitor the main one: it goes to (0,0) and the others keep their place around it.</summary>
        public static bool MakePrimary(string device)
        {
            var all = List();
            var target = all.FirstOrDefault(x => x.Device == device);
            if (target == null) return false;
            if (target.Primary) return true;
            int dx = target.X, dy = target.Y;
            foreach (var mon in all)
            {
                var dm = new DEVMODE { dmSize = (short)Marshal.SizeOf(typeof(DEVMODE)) };
                if (!EnumDisplaySettings(mon.Device, -1, ref dm)) continue;
                dm.dmFields = DM_POSITION;
                dm.dmPositionX = mon.X - dx;
                dm.dmPositionY = mon.Y - dy;
                uint flags = CDS_UPDATEREGISTRY | CDS_NORESET | (mon.Device == device ? CDS_SET_PRIMARY : 0);
                int r = ChangeDisplaySettingsEx(mon.Device, ref dm, IntPtr.Zero, flags, IntPtr.Zero);
                if (r != 0) Log.Write("display " + mon.Device + " change: " + r);
            }
            int apply = ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
            // Windows can say yes and still leave everything as it was: look
            bool done = false;
            for (int i = 0; apply == 0 && !done && i < 10; i++)
            {
                if (i > 0) System.Threading.Thread.Sleep(200);
                done = List().Any(x => x.Device == device && x.Primary);
            }
            Log.Write("main monitor -> " + device + " (" + apply + ")" + (done ? "" : ", but it is not the main one"));
            return done;
        }

        // ---- put the original main monitor back once nobody streams this PC any more
        static readonly object switching = new object();
        static string originalPrimary;
        static readonly StreamGap gap = new StreamGap();
        static System.Threading.Timer watch;

        /// <summary>Switch for someone streaming this PC; remembers what to restore.</summary>
        public static bool SwitchForStream(int number)
        {
            lock (switching)
            {
                var all = List();
                var target = all.FirstOrDefault(x => x.Number == number);
                if (target == null) return false;
                var cur = all.FirstOrDefault(x => x.Primary);
                if (originalPrimary == null && cur != null) originalPrimary = cur.Device;
                gap.Reset();
                bool ok = MakePrimary(target.Device);
                if (watch == null) watch = new System.Threading.Timer(_ => PutBack(), null, 5000, 5000);
                return ok;
            }
        }

        static void PutBack()
        {
            if (!System.Threading.Monitor.TryEnter(switching)) return;
            try
            {
                if (originalPrimary == null || !gap.Over(Sys.HostSessionActive(), DateTime.Now)) return;
                var back = originalPrimary;
                originalPrimary = null;
                MakePrimary(back);
                Log.Write("stream over: main monitor back to " + back);
            }
            finally { System.Threading.Monitor.Exit(switching); }
        }
    }

    /// <summary>
    /// Tells the end of a stream from the gap while it opens again (another screen, quality or sound was chosen, or the line
    /// broke): over only once nobody has been connected for a while.
    /// </summary>
    public sealed class StreamGap
    {
        public const int Seconds = 30;
        DateTime? since;

        public void Reset() { since = null; }

        public bool Over(bool connected, DateTime now)
        {
            if (connected) { since = null; return false; }
            if (since == null) since = now;
            return (now - since.Value).TotalSeconds >= Seconds;
        }
    }
}
