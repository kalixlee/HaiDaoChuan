using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HaiDaoChuan.Transport
{
    public sealed class LanAddress
    {
        public IPAddress Address { get; }
        public IPAddress Broadcast { get; }
        public bool HasGateway { get; }
        private readonly byte[] _mask;

        internal LanAddress(UnicastIPAddressInformation item, bool gateway)
        {
            Address = item.Address;
            HasGateway = gateway;
#if NET
            var prefix = item.PrefixLength;
            _mask = Enumerable.Range(0, 4).Select(i =>
                (byte)(255 << Math.Clamp(8 * (i + 1) - prefix, 0, 8))).ToArray();
#else
            _mask = item.IPv4Mask.GetAddressBytes();
#endif
            var bytes = Address.GetAddressBytes();
            for (var i = 0; i < bytes.Length; i++) bytes[i] |= (byte)~_mask[i];
            Broadcast = new IPAddress(bytes);
        }

        internal bool Contains(IPAddress address)
        {
            var a = Address.GetAddressBytes();
            var b = address.GetAddressBytes();
            if (_mask.All(x => x == 0)) return false;
            for (var i = 0; i < a.Length; i++)
                if ((a[i] & _mask[i]) != (b[i] & _mask[i])) return false;
            return true;
        }
    }

    public static class Lan
    {
        public static string DeviceName { get; private set; } =
#if NET
            OperatingSystem.IsAndroid() ? "Android" :
#endif
            NormalizeName(Environment.MachineName);

        public static void SetDeviceName(string value) => DeviceName = NormalizeName(value);

        private static string NormalizeName(string value)
        {
            var name = new string((value ?? "").Take(63).Select(c =>
                char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' ? c : '-').ToArray()).Trim('-');
            return name.Length == 0 ? "HaiDaoChuan" : name;
        }

        public static LanAddress[] Interfaces()
        {
            var list = new List<LanAddress>();
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                try
                {
                    var info = adapter.GetIPProperties();
                    var gateway = false;
#if NET
                    if (!OperatingSystem.IsAndroid() && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
#endif
                        gateway = info.GatewayAddresses.Any(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
                    foreach (var item in info.UnicastAddresses)
                    {
                        if (item.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(item.Address)
                            && !item.Address.Equals(IPAddress.Any)
#if NET
                            && item.PrefixLength > 0)
#else
                            && item.IPv4Mask != null)
#endif
                            list.Add(new LanAddress(item, gateway));
                    }
                }
                catch (NetworkInformationException) { /* 网卡可能正被移除。 */ }
            }
            return list.OrderByDescending(x => x.HasGateway).ToArray();
        }

        public static bool Allows(IPAddress ip, LanAddress[] adapters)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = ip.GetAddressBytes();
            if (b[0] == 0 || b[0] >= 224 || adapters.Any(n => n.Broadcast.Equals(ip) && !n.Address.Equals(ip)))
                return false;
            return IPAddress.IsLoopback(ip) || b[0] == 10 || b[0] == 192 && b[1] == 168 ||
                   b[0] == 172 && b[1] >= 16 && b[1] <= 31 ||
                   b[0] == 169 && b[1] == 254 || adapters.Any(n => n.Contains(ip));
        }
    }

    public sealed class Discovery : IDisposable
    {
        private readonly UdpClient _udp = new UdpClient(AddressFamily.InterNetwork);
        private readonly string _fingerprint;
        private readonly string _name;
        private readonly int _port;
        private volatile LanAddress[] _interfaces = Array.Empty<LanAddress>();
        private volatile bool _stopped;
        private readonly object _sendLock = new object();
        public event Action<Peer, bool> Found;

        public Discovery(string fingerprint, string name, int port = Protocol.Port)
        {
            _fingerprint = fingerprint;
            _name = name;
            _port = port;
        }

        public void Start(LanAddress[] interfaces)
        {
            _interfaces = interfaces;
            _udp.ExclusiveAddressUse = true;
            _udp.EnableBroadcast = true;
            _udp.Client.Bind(new IPEndPoint(IPAddress.Any, _port));
            Task.Run(ReceiveLoop);
            Announce(interfaces, true);
        }

        public void Announce(LanAddress[] interfaces, bool query = false)
        {
            _interfaces = interfaces;
            Broadcast(query ? "QUERY" : "HERE");
        }

        private void Broadcast(string kind)
        {
            foreach (var ip in _interfaces.Where(n => !n.Broadcast.Equals(n.Address))
                         .Select(n => n.Broadcast).Distinct())
                Send(kind, ip);
        }

        private void Send(string kind, IPAddress address)
        {
            var data = Protocol.Utf8.GetBytes($"LNC1|{kind}|{_name}|{_fingerprint}");
            try
            {
                lock (_sendLock) _udp.Send(data, data.Length, new IPEndPoint(address, _port));
            }
            catch (SocketException) { /* 个别网卡不支持广播，其他网卡仍可用。 */ }
            catch (ObjectDisposedException) { }
        }

        private void ReceiveLoop()
        {
            while (!_stopped)
            {
                try
                {
                    IPEndPoint source = null;
                    var data = _udp.Receive(ref source);
                    if (source.Port != _port || data.Length > 384 || !Lan.Allows(source.Address, _interfaces))
                        continue;
                    var fields = Protocol.Utf8.GetString(data).Split('|');
                    if (fields.Length != 4 || fields[0] != "LNC1" || !Protocol.IsName(fields[2]) ||
                        !Protocol.IsHash(fields[3]) || fields[3] == _fingerprint) continue;
                    if (fields[1] == "QUERY") Send("HERE", source.Address);
                    else if (fields[1] != "HERE" && fields[1] != "BYE") continue;
                    // 只使用实际来源地址，不接受报文指定的其他目标。
                    Found?.Invoke(new Peer { Name = fields[2], Address = source.Address.ToString(),
                        Fingerprint = fields[3] }, fields[1] != "BYE");
                }
                catch (DecoderFallbackException) { }
                catch (ObjectDisposedException) { break; }
                catch (SocketException) { if (!_stopped) Thread.Sleep(100); }
            }
        }

        public void Dispose()
        {
            if (_stopped) return;
            _stopped = true;
            Broadcast("BYE");
            _udp.Close();
        }
    }
}
