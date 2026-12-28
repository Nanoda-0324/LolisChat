#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.Threading;
using LolisChat.Core;
using LolisChat.Features.Bond;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 陪伴了多久：Steam 记的 VPet 运行时长；没有 Steam（或者 Steam 里没有这一项）用 VPet 自己统计的。
    /// Steam 那个数在 userdata\(账号)\config\localconfig.vdf 里，只从里面取 VPet 这一项；路径、账号、别的内容都不写日志。
    /// 读文件放在后台，别处拿的是上次读到的。
    /// </summary>
    internal sealed class CompanyClock
    {
        private const string App = "1920960";
        private readonly IMainWindow _mw;
        private volatile CompanyTime? _now;
        private DateTime _stamp;
        private string? _file;
        private int _reading;

        public CompanyClock(IMainWindow mw) { _mw = mw; }

        /// <summary>上次读到的；还没读过、一直读不到是 null。</summary>
        public CompanyTime? Now => _now;

        /// <summary>重新看一眼（后台线程）。Steam 正写着、暂时读不到：留着上次的，不改用别的来源。</summary>
        public void Refresh()
        {
            if (Interlocked.Exchange(ref _reading, 1) != 0) return;
            try
            {
                if (SteamFile(out string account) is { } file)
                {
                    var stamp = File.GetLastWriteTimeUtc(file);
                    if (file == _file && stamp == _stamp && _now != null) return;   // Steam 没再写过
                    using var r = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                    if (double.TryParse(SteamVdf.Find(r, "Software", "Valve", "Steam", "apps", App, "Playtime"), NumberStyles.None, CultureInfo.InvariantCulture, out double minutes))
                    {
                        (_file, _stamp, _now) = (file, stamp, new CompanyTime(minutes / 60, "steam:" + account));
                        return;
                    }
                    if (file == _file) return;   // 刚才还读得到：多半是 Steam 正写到一半，下次再看
                }
                _file = null;   // 改用 VPet 自己的数；哪天又读得到 Steam 的，要重新读
                if (_mw.Dispatcher.Invoke(() => VPetStats.Get(_mw, "stat_total_time")) is long seconds and > 0) _now = new CompanyTime(seconds / 3600.0, "vpet");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("陪伴时长：Steam 的记录这会儿读不了，下次再看（" + ex.GetType().Name + "）"); }
            finally { Interlocked.Exchange(ref _reading, 0); }
        }

        /// <summary>现在登录的那个账号的配置文件；没装 Steam、没登录、没有这份文件是 null。</summary>
        private static string? SteamFile(out string account)
        {
            account = "";
            using var steam = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            using var active = steam?.OpenSubKey("ActiveProcess");
            if (steam?.GetValue("SteamPath") is not string root || active?.GetValue("ActiveUser") is not { } user || Convert.ToInt64(user, CultureInfo.InvariantCulture) == 0) return null;
            account = unchecked((uint)Convert.ToInt64(user, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
            string file = Path.Combine(root, "userdata", account, "config", "localconfig.vdf");
            return File.Exists(file) ? file : null;
        }
    }
}
