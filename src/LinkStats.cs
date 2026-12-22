using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Bridge
{
    /// <summary>What the stream info shows: delay, data coming in and the way it takes. Measured in the background.</summary>
    public sealed class LinkStats : IDisposable
    {
        readonly string host;
        readonly System.Threading.Timer pinger;
        readonly NetworkInterface nic;
        long lastBytes = -1; DateTime lastAt;
        volatile int pingMs = -1;
        volatile bool relayed;
        volatile string routeText = "\u2026";

        /// <summary>Round trip in ms, -1 = not measured yet.</summary>
        public int PingMs { get { return pingMs; } }
        /// <summary>Data coming in, -1 = unknown.</summary>
        public double Mbps { get; private set; }
        public string RouteText { get { return routeText; } }
        public bool Relayed { get { return relayed; } }

        public LinkStats(string host)
        {
            this.host = host;
            Mbps = -1;
            if (Sys.Offline) { pingMs = 18; routeText = Loc.T("route.home"); return; }   // sample values for screenshots, no network
            nic = PickNic(host);
            if (nic != null) Mbps = 0;
            pinger = new System.Threading.Timer(_ => pingMs = Ping(), null, 0, 2000);
            Task.Factory.StartNew(() => routeText = Route(host));
        }

        /// <summary>Once a second: how much arrived since the last time.</summary>
        public void Tick()
        {
            if (nic == null) return;
            long b;
            try { b = nic.GetIPStatistics().BytesReceived; } catch { Mbps = -1; return; }
            var now = DateTime.Now;
            if (lastBytes >= 0) Mbps = Math.Max(0, (b - lastBytes) * 8 / 1e6 / Math.Max(0.2, (now - lastAt).TotalSeconds));
            lastBytes = b; lastAt = now;
        }

        /// <summary>Round trip, measured as a TCP connect to Sunshine's port (about one round trip).</summary>
        int Ping()
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var sw = Stopwatch.StartNew();
                    var ar = c.BeginConnect(host, Sys.StreamPort, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(1500) || !c.Connected) return 999;
                    c.EndConnect(ar);
                    return (int)sw.ElapsedMilliseconds;
                }
            }
            catch { return 999; }
        }

        /// <summary>The network card the stream arrives on: the one holding the local address used to reach the host.</summary>
        static NetworkInterface PickNic(string host)
        {
            try
            {
                string local;
                using (var u = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    u.Connect(host, 47998);
                    local = ((IPEndPoint)u.LocalEndPoint).Address.ToString();
                }
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                    foreach (var a in n.GetIPProperties().UnicastAddresses)
                        if (a.Address.ToString() == local) return n;
            }
            catch { }
            return null;
        }

        string Route(string host)
        {
            if (!Sys.IsTailscale(host)) return Loc.T("route.home");
            foreach (var p in Sys.TailscaleNodes(6000))
            {
                if (!Sys.NodeAddresses(p).Contains(host)) continue;
                var cur = p.ContainsKey("CurAddr") ? p["CurAddr"] as string : null;
                relayed = string.IsNullOrEmpty(cur);
                return relayed ? Loc.T("route.relay") : Loc.T("route.direct");
            }
            return Loc.T("route.internet");
        }

        public void Dispose() { if (pinger != null) pinger.Dispose(); }
    }
}
