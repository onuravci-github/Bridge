using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

namespace Bridge
{
    /// <summary>
    /// Finds a virtual speaker (Steam Streaming Speakers or any VB-Audio cable) that is already on this PC.
    /// Nothing is installed. When one exists, Sunshine streams from it and the PC's own speakers stay silent;
    /// when none exists, Sunshine records whatever plays on the active speaker.
    /// </summary>
    public static class AudioSetup
    {
        public static string Ensure(Action<string> st)
        {
            return Sys.VirtualSpeaker();
        }
        // ---------------- default playback device (Core Audio)
        public static string DefaultSpeakerId()
        {
            try
            {
                var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                IMMDevice dev;
                if (en.GetDefaultAudioEndpoint(0 /*eRender*/, 0 /*eConsole*/, out dev) != 0 || dev == null) return null;
                string id;
                dev.GetId(out id);
                return id;
            }
            catch (Exception ex) { Log.Write("default speaker: " + ex.Message); return null; }
        }

        static void SetDefaultSpeaker(string id)
        {
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigCo();
                for (int role = 0; role < 3; role++) pc.SetDefaultEndpoint(id, role);
            }
            catch (Exception ex) { Log.Write("set default speaker: " + ex.Message); }
        }

        /// <summary>
        /// Friendly names of active playback devices, read the same way Sunshine reads them
        /// (PKEY_Device_FriendlyName), e.g. "CABLE Input (VB-Audio Virtual Cable)".
        /// </summary>
        public static System.Collections.Generic.List<string> PlaybackDevices()
        {
            var list = new System.Collections.Generic.List<string>();
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(0 /*eRender*/, 1 /*DEVICE_STATE_ACTIVE*/, out col) != 0 || col == null) return list;
            int n;
            col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice dev;
                if (col.Item(i, out dev) != 0 || dev == null) continue;
                IPropertyStore store;
                if (dev.OpenPropertyStore(0 /*STGM_READ*/, out store) != 0 || store == null) continue;
                var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
                PROPVARIANT v;
                if (store.GetValue(ref key, out v) == 0)
                {
                    if (v.vt == 31 /*VT_LPWSTR*/ && v.p != IntPtr.Zero)
                    {
                        var name = Marshal.PtrToStringUni(v.p);
                        if (!string.IsNullOrEmpty(name)) list.Add(name);
                    }
                    PropVariantClear(ref v);
                }
            }
            return list;
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pvar);

        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        struct PROPVARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public IntPtr p; }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr iface);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        // Undocumented but long-stable interface used by Windows' own Sound panel to change the default device.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigCo { }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat();
            [PreserveSig] int GetDeviceFormat();
            [PreserveSig] int ResetDeviceFormat();
            [PreserveSig] int SetDeviceFormat();
            [PreserveSig] int GetProcessingPeriod();
            [PreserveSig] int SetProcessingPeriod();
            [PreserveSig] int GetShareMode();
            [PreserveSig] int SetShareMode();
            [PreserveSig] int GetPropertyValue();
            [PreserveSig] int SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
            [PreserveSig] int SetEndpointVisibility();
        }
    }
}
