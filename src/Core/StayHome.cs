#nullable enable
using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace LolisChat.Core
{
    /// <summary>
    /// 对方让转去别的地址（3xx）时跟不跟：带着密钥、带着内容（聊天、图）的请求只跟到同一家（同一个域名，或者从 http 换成 https），
    /// 别家的不跟，把那个 3xx 交回去，正文换成一句「让转去哪」：各处报接口出错时都带着正文，他就看得到。.NET 自己跟的话只会去掉 Authorization，别的密钥头和正文都会一起发过去。
    /// 什么都没带的（查天气、下载画好的图）照常跟，只是不从 https 退到 http。
    /// </summary>
    internal sealed class StayHome : DelegatingHandler
    {
        private const int Max = 5;
        /// <summary>没跟过去时那句话的开头（认错误种类的地方也找它）。</summary>
        internal const string Turned = "让转去";
        private static readonly Regex KeyHeader = new Regex("auth|key|token|secret|cookie", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public StayHome(HttpMessageHandler inner) : base(inner) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            bool ours = req.Content != null || req.Headers.Any(h => KeyHeader.IsMatch(h.Key));
            for (int n = 0; ; n++)
            {
                var res = await base.SendAsync(req, ct).ConfigureAwait(false);
                if (req.RequestUri is not Uri from || Next(from, res) is not Uri to) return res;
                if (n == Max || to.Scheme != Uri.UriSchemeHttps && to.Scheme != from.Scheme || ours && !Same(from, to))
                {
                    // 域名用 IdnHost：形近的外文字母会露出来；域名没变（换了端口、退回 http）就把头上那截写全
                    string where = from.IdnHost.Equals(to.IdnHost, StringComparison.OrdinalIgnoreCase) ? to.GetLeftPart(UriPartial.Authority) : to.IdnHost;
                    Log.Write($"网络：{from.IdnHost} {Turned} {where}，没跟过去");
                    res.Content.Dispose();
                    res.Content = new StringContent($"{Turned} {where}，没跟过去：地址可能换了，或者对方在维护");
                    return res;
                }
                if (Turns(res.StatusCode, req.Method)) { req.Method = HttpMethod.Get; req.Content = null; }
                req.RequestUri = to;
                res.Dispose();
            }
        }

        private static Uri? Next(Uri from, HttpResponseMessage res) =>
            res.StatusCode is HttpStatusCode.MultipleChoices or HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect
                && res.Headers.Location is Uri to ? new Uri(from, to) : null;

        private static bool Same(Uri a, Uri b) => a.IdnHost.Equals(b.IdnHost, StringComparison.OrdinalIgnoreCase)
            && (a.Scheme == b.Scheme && a.Port == b.Port || a.Scheme == Uri.UriSchemeHttp && a.IsDefaultPort && b.Scheme == Uri.UriSchemeHttps && b.IsDefaultPort);

        /// <summary>和浏览器、.NET 一个规矩：301、302、303 之后改用 GET、不带正文；307、308 原样再发。</summary>
        private static bool Turns(HttpStatusCode code, HttpMethod method) =>
            code == HttpStatusCode.SeeOther ? method != HttpMethod.Get && method != HttpMethod.Head
            : code is not (HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect) && method == HttpMethod.Post;
    }
}
