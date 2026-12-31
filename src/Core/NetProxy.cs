#nullable enable
using System;
using System.Net;
using System.Net.Http;
using LolisChat.Kernel.Settings;

namespace LolisChat.Core
{
    /// <summary>网络代理（设置「连接与花费 · 网络代理」）。</summary>
    [SettingsSection("network", "连接与花费", "网络代理", Order = 4,
        Summary = "无法连接国外服务时使用，默认跟随 Windows 的设置。")]
    public sealed class NetworkConfig
    {
        [Setting("代理", Options = "system=跟随系统设置|none=不使用代理|custom=使用下方填写的地址", Level = SettingLevel.Tune)]
        public string Mode { get; set; } = "system";

        [Setting("代理地址", Hint = "比如 http://127.0.0.1:7890", Level = SettingLevel.Tune)]
        public string Address { get; set; } = "";
    }

    /// <summary>
    /// 所有出网请求共用的代理：每次请求现查设置，改了马上生效、不用重启。
    /// 跟系统 = .NET 读到的 Windows 代理设置（和以前一样）；不走 = 直连；自己填 = 那个地址。本机和局域网的地址一律直连。
    /// 各处建 HttpClient 都用 <see cref="Handler"/>，别自己 new 一个不带代理的。
    /// </summary>
    public sealed class NetProxy : IWebProxy
    {
        /// <summary>现在的设置（插件启动时接上 settings.json 的 network 节；测试里换成假的）。</summary>
        public static Func<NetworkConfig> Config { get; set; } = () => new NetworkConfig();

        public static readonly NetProxy Instance = new NetProxy();

        public ICredentials? Credentials { get; set; }

        /// <summary>这个地址该走哪个代理；null = 直连。</summary>
        public Uri? GetProxy(Uri destination)
        {
            if (IsBypassed(destination)) return null;
            var c = Config() ?? new NetworkConfig();
            if (c.Mode == "custom") return Custom(c);
            var system = HttpClient.DefaultProxy;
            return system.IsBypassed(destination) ? null : system.GetProxy(destination);
        }

        public bool IsBypassed(Uri host)
        {
            var c = Config() ?? new NetworkConfig();
            if (c.Mode == "none") return true;
            if (host.IsLoopback || IsLocalName(host.Host)) return true;
            return c.Mode == "custom" && Custom(c) == null;   // 填的地址不对：直连，别让请求全断
        }

        /// <summary>自己填的代理地址；没写 http:// 的补上；写得不对返回 null。</summary>
        public static Uri? Custom(NetworkConfig c)
        {
            string a = (c.Address ?? "").Trim();
            if (a.Length == 0) return null;
            if (!a.Contains("://")) a = "http://" + a;
            return Uri.TryCreate(a, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https" || u.Scheme == "socks5") ? u : null;
        }

        private static bool IsLocalName(string host) =>
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && (IPAddress.IsLoopback(ip) || IsPrivate(ip)));

        private static bool IsPrivate(IPAddress ip)
        {
            if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        /// <summary>新建一个走这个代理的 handler：各处建 HttpClient 都用它。对方让转去别家时，带着密钥、内容的不跟（<see cref="StayHome"/>）。</summary>
        public static HttpMessageHandler Handler() => new StayHome(Sockets());

        /// <summary>同上，一律不跟着转，由调用方自己看（读网页的每跳都要先查地址）。</summary>
        public static SocketsHttpHandler Sockets() => new SocketsHttpHandler
        {
            Proxy = Instance, UseProxy = true, AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
    }
}
