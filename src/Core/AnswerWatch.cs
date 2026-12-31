#nullable enable
using System;
using System.Collections.Generic;

namespace LolisChat.Core
{
    /// <summary>
    /// 看着模型有没有老是写不完（<see cref="ChatResult.Unfinished"/>：想光了，或者断在半句；放宽了再问还是这样才算一次）。
    /// 同一个模型一天里连着三次，就该告诉他：气泡说一回（<see cref="Struck"/>，说过了叫 <see cref="Told"/>），设置页那天一直写着（<see cref="Text"/>）。
    /// 写成一次就重新数。各客户端在各自线程上调，内部上锁，事件在锁外发。
    /// </summary>
    public sealed class AnswerWatch
    {
        public const int Strikes = 3;

        /// <summary>现在聊天用的是哪份：给他看的只说这个模型的。</summary>
        public Func<LolisConfig?>? Main { get; set; }
        /// <summary>连着三次没写完，今天还没告诉过他。</summary>
        public event Action? Struck;

        internal Func<DateTime> Clock = () => DateTime.Now;

        private sealed class Track
        {
            public DateTime Day;
            public int Row, Total;
            public bool Struck, Told;
            public string Why = "";
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Track> _tracks = new Dictionary<string, Track>();

        /// <summary>一次请求有结果了。</summary>
        public void Note(LolisConfig cfg, ChatResult r)
        {
            bool raise;
            lock (_sync)
            {
                string key = KeyOf(cfg);
                if (Today(key) is not { } t) _tracks[key] = t = new Track { Day = Clock().Date };
                if (!r.Unfinished) { t.Row = 0; return; }
                t.Row++;
                t.Total++;
                t.Why = !r.ThoughtOut ? "回答超过了长度上限，建议换一个模型"
                    : cfg.EffectiveThinkingLevel == "off" ? "字数都用在思考上，建议换一个模型" : "字数都用在思考上，建议调低「思考档位」";
                if (t.Row >= Strikes) t.Struck = true;
                raise = t.Row >= Strikes && !t.Told && ReferenceEquals(t, Shown());
            }
            if (raise) try { Struck?.Invoke(); } catch (Exception ex) { Log.Write("没写完的提示出错：" + ex.Message); }
        }

        /// <summary>给他看的一句：「模型今天 3 次没写完回答：字数都用在思考上，建议换一个模型」；今天没连着出过三次返回 null。</summary>
        public string? Text() { lock (_sync) return Shown() is { Struck: true } t ? $"模型今天 {t.Total} 次没写完回答：{t.Why}" : null; }

        /// <summary>气泡说过了：今天不再说。</summary>
        public void Told() { lock (_sync) if (Shown() is { } t) t.Told = true; }

        private Track? Shown()
        {
            try { return Main?.Invoke() is { } c ? Today(KeyOf(c)) : null; }
            catch { return null; }
        }

        private Track? Today(string key) => _tracks.TryGetValue(key, out var t) && t.Day == Clock().Date ? t : null;

        private static string KeyOf(LolisConfig c) => c.ApiBaseUrl + "\n" + c.Model;
    }
}
