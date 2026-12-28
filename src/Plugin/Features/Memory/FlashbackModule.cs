using System;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Memory;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 闪回：他每说一句，本地找最像的一条记忆（常用层、档案），够像就附进这一轮实况，省掉她自己 recall 的那一整轮请求。
    /// 只在他打字的那一轮生效（UserSpoke 先于实况行），一轮最多一条；命中的记一次使用。
    /// </summary>
    internal sealed class FlashbackModule : ILolisModule
    {
        private LolisChatPlugin _host;
        private readonly object _sync = new object();
        private string _pending;

        public string Name => "闪回";

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            host.Events.UserSpoke += OnUserSpoke;
            host.State.AddOneShot(() => { lock (_sync) { var s = _pending; _pending = null; return s; } });
            host.Kernel?.Console.Register("闪回", "闪回 <一句话>：他这么说的话，会想起哪条记忆（只看，不记使用）", args =>
            {
                if (args.Length == 0) return "说一句话试试";
                var hit = Flashback.Pick(_host.Memory.Live.ToList(), string.Join(" ", args), _host.Now);
                return hit == null ? "想不起相关的" : $"#{hit.Id}（{MemoryTier.Name(hit.Tier)}）{hit.Summary}";
            });
            host.Kernel?.Console.Register("记忆", "记忆：三层各有几条", _ =>
            {
                var live = _host.Memory.Live;
                return string.Join("，", new[] { MemoryTier.Core, MemoryTier.Common, MemoryTier.Archive }.Select(t => $"{MemoryTier.Name(t)} {live.Count(e => e.Tier == t)} 条"));
            });
            Log.Write("闪回就绪：他说的话像某条记忆时，自动附进那一轮实况");
        }

        private void OnUserSpoke(string text)
        {
            try
            {
                var now = _host.Now;
                var hit = Flashback.Pick(_host.Memory.Live.ToList(), text, now);
                lock (_sync) _pending = null;
                if (hit == null) return;
                _host.Memory.MarkUsed(new[] { hit }, now);
                lock (_sync) _pending = Flashback.Fragment(hit);
                Log.Write($"闪回：#{hit.Id}（{hit.Summary}）");
            }
            catch (Exception ex) { Log.Write("闪回失败：" + ex.Message); }
        }

        public void Dispose() { try { _host.Events.UserSpoke -= OnUserSpoke; } catch { } }
    }
}
