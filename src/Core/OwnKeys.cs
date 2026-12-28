#nullable enable
using System;
using System.IO;
using LolisChat.Kernel;

namespace LolisChat.Core
{
    /// <summary>
    /// 单独填的密钥（绘画、看图、搜索）是给哪家的：和密钥写在同一个文件里、一起加密（第二行「for = https://域名」），以后只发给这一家。
    /// 对话换了接口、搜索换了服务商，存着的密钥不会跟着发到别家去；换数据目录、搬家、备份恢复，两样也总是在一起。
    /// 早先的版本存的没写：装上这一版第一次启动时按那时的设置补上（<see cref="Settle"/>），就这一次；没补上的不猜，请他重填。
    /// </summary>
    public static class OwnKeys
    {
        private const string Tag = "for =";
        /// <summary>存的时候地址还空着：之后填的第一个地址就是它的。</summary>
        private const string Open = "*";
        private static readonly object Gate = new object();

        /// <summary>只记开始填密钥时的地址，不保留输入。清空重填才换一家。</summary>
        internal sealed class Draft
        {
            private string? _home;

            internal bool Matches(string? address)
            {
                if (_home == null && string.IsNullOrWhiteSpace(address)) return true;
                string home = Home(address);
                _home ??= home;
                return PrivacyGuard.SameHost(_home, home);
            }
        }

        /// <summary>存一把密钥（加密），记下是给 address 那家的；地址还没定（空的）就等他填了再记。</summary>
        public static void Save(string keyFile, string key, string? address)
        {
            string home = Home(address);
            lock (Gate) Write(keyFile, key, home.Length > 0 ? home : Open);
        }

        /// <summary>
        /// 早先的版本存的、没写是给谁的：按现在的地址写上（老版本本来就会往这儿发）。只在装上这一版的第一次启动做，做过没做成都记在 once 里：
        /// 以后再启动时地址可能已经换过，补上去就给错了人。没地址、sure 是假（设置这会儿读不全，地址不一定是真的）、写不进去的，都留着不认，请他重填。
        /// </summary>
        public static void Settle(string once, params (string keyFile, string? address, bool sure)[] keys)
        {
            lock (Gate)
            {
                if (File.Exists(once)) return;
                foreach (var (file, address, sure) in keys)
                {
                    string name = Path.GetFileName(file), home = sure ? Home(address) : "";
                    try
                    {
                        var (key, whose) = Read(file);
                        if (key.Length == 0 || whose.Length > 0) continue;
                        if (home.Length > 0) Write(file, key, home);
                        Log.Write($"密钥：{name} " + (home.Length > 0 ? "记成给 " + PrivacyGuard.HostPort(home) + " 的" : (sure ? "现在没设地址" : "设置这会儿读不全") + "，说不清是给哪家的，要重填"));
                    }
                    catch (Exception ex) { Log.Write($"密钥：{name} 没记上是给哪家的，要重填（{ex.Message}）"); }
                }
                if (!AtomicFile.TryWrite(once, DateTime.Now.ToString("s", System.Globalization.CultureInfo.InvariantCulture) + "\n", keepBackup: false, out string? error)) Log.Write("密钥：没记下已经认过一遍（" + error + "）");
            }
        }

        /// <summary>要发给 address 时用的密钥。没存过、存着的是给别家的都返回空；是给别家的、说不清给谁的，other 有字（那家的域名）。</summary>
        public static string For(string keyFile, string? address, out string? other)
        {
            string home = Home(address);
            other = null;
            lock (Gate)
            {
                try
                {
                    var (key, whose) = Read(keyFile);
                    if (key.Length == 0 || home.Length == 0) return "";
                    if (whose == Open) Write(keyFile, key, whose = home);   // 记不下来就先不给（抛到下面）：下次地址可能就不是这个了
                    if (whose.Length > 0 && PrivacyGuard.SameHost(whose, home)) return key;
                    other = whose.Length == 0 ? "别家" : PrivacyGuard.HostPort(whose);
                }
                catch (Exception ex) { Log.Write($"密钥：{Path.GetFileName(keyFile)} 读不出来、或者没记下是给哪家的，先不用（{ex.Message}）"); }
                return "";
            }
        }

        private static void Write(string keyFile, string key, string whose) => Secret.WriteFile(keyFile, key.Trim() + "\n" + Tag + " " + whose);

        private static (string key, string whose) Read(string keyFile)
        {
            string key = "", whose = "";
            foreach (string raw in (Secret.ReadFile(keyFile) ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith(Tag, StringComparison.Ordinal)) whose = line.Substring(Tag.Length).Trim();
                else if (key.Length == 0) key = line;
            }
            return (key, whose);
        }

        /// <summary>网址的域名那一截（https://api.example.com）；认不出来是空的。</summary>
        private static string Home(string? address)
        {
            string a = (address ?? "").Trim();
            if (a.Length > 0 && !a.Contains("://")) a = "https://" + a;
            return Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Host.Length > 0 ? $"{u.Scheme}://{u.Authority}".ToLowerInvariant() : "";
        }
    }
}
