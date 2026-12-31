using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Expression;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Muse;
using PetActivity = LolisChat.Kernel.World.PetActivity;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 梦：夜里到了 hour 点、她睡着了，用那天的事（事件簿、他聊了几句）当素材问灵感服务编一个两三句的梦（每天最多一次旁路，受预算管着）。
    /// 梦记进事件簿（那天的「她的一天」最后能看到）；第二天醒来到下午之前，实况里提她一句；晨间小报里也写着。状态 state\dream.json。
    /// </summary>
    internal sealed class DreamModule : ILolisModule
    {
        private readonly object _sync = new object();
        private LolisChatPlugin _host;
        private KernelHost _k;
        private string _path;
        private StateFile<DreamState> _state;
        private int _running;

        public string Name => "梦";

        private DreamConfig Cfg => _host.Settings.Dream.Value;

        public void Start(LolisChatPlugin host)
        {
            _host = host;
            _k = host.Kernel ?? throw new InvalidOperationException("内核没建起来，梦不启动");
            _path = _k.Layout.State("dream.json");
            _state = new StateFile<DreamState>(_path, JsonOptions.Data, m => Log.Write(Diagnosis.StateMessage("梦", m)));
            host.DreamOf = day => { lock (_sync) return _state.Value.Day == day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? _state.Value.Text : null; };
            host.State.AddOneShot(() =>
            {
                lock (_sync)
                {
                    string f = Dream.Fragment(_state.Value, _k.Clock.Now, DayTimeline.DayOf(_k.Clock.Now));
                    if (f != null) Save();
                    return f;
                }
            });
            _k.Heartbeat.EveryAsync("梦", TimeSpan.FromMinutes(2), _ => TickAsync(), TimeSpan.FromMinutes(1));
            _k.Console.RegisterAsync("做梦", "做梦：马上用今天的事编一个梦看看（花一个后台小请求；会记成今天的梦）", async _ => await DreamAsync(_k.Clock.Now, force: true).ConfigureAwait(false));
            Log.Write($"梦就绪：夜里 {Cfg.Hour} 点她睡着了就做一个，enabled={Cfg.Enabled}" + (_state.Value.Text == null ? "" : $"；上一个是 {_state.Value.Day} 的"));
        }

        private async Task TickAsync()
        {
            var now = _k.Clock.Now;
            bool due;
            // 上次的梦暂时读不到：先不做（拿空的当底子会以为今天还没梦过）
            lock (_sync) due = _state.TryReload() && Dream.Due(Cfg, _state.Value, now, _k.World.Current.Activity == PetActivity.Sleeping);
            if (due && _k.Muse.RestingFor(Matter.Write) == null) await DreamAsync(now, force: false).ConfigureAwait(false);
        }

        private async Task<string> DreamAsync(DateTime now, bool force)
        {
            if (System.Threading.Interlocked.Exchange(ref _running, 1) == 1) return "正在做";
            try
            {
                var dayDate = DayTimeline.DayOf(now);
                string day = dayDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var (from, to) = DayTimeline.Bounds(dayDate);
                var items = DayTimeline.Build(_k.Journal.Read(from, now < to ? now : to));
                int chats = _host.Said(from, to);
                string facts = Dream.Facts(items, chats);
                if (facts.Length == 0)
                {
                    lock (_sync) { _state.Replace(new DreamState { Day = day, At = now, Tried = _state.Value.Tried }); Save(); }
                    Log.Write("梦：今天没什么事可梦，不做了");
                    return "今天没什么事可梦";
                }
                // 自动做梦先记下「今天试过了」再发请求：没做成、她没出声也不再试（每天最多一次请求）。手动「做梦」不占这一次
                string tried;
                lock (_sync)
                {
                    tried = _state.Value.Tried;
                    if (!force && !Dream.TryReserve(_state.Value, day, _state.Save)) return "先不做梦";
                }
                var r = await _k.Muse.AskAsync(new MuseRequest("dream", Dream.Instruction(facts)) { Shape = MuseShape.Text, AllowMood = false, RecentChat = 0, WithState = false, MaxTokens = 400, ByUser = force, Matter = Matter.Write }).ConfigureAwait(false);
                if (!r.Ok || r.Silent || string.IsNullOrWhiteSpace(r.Text))
                {
                    Log.Write(r.Ok ? "梦：没出声" : "梦失败：" + (r.Error ?? "没做成"));
                    if (!force && r.Skipped && !r.CancelledAfterSend) lock (_sync) { _state.Value.Tried = tried; Save(); }   // 压根没发出去：今天那次还给她，过会儿再试
                    return "没做成：" + (r.Error ?? "没出声");
                }
                string text = r.Text.Trim();
                lock (_sync) { _state.Replace(new DreamState { Day = day, Text = text, At = now, Tried = _state.Value.Tried }); Save(); }
                _host.Note("life", "梦 · " + Txt.Brief(text.Replace("\n", " "), 40));
                Log.Write("梦：" + Txt.Brief(text, 60));
                return "做了个梦：" + text;
            }
            catch (Exception ex) { Log.Write("梦失败：" + ex.Message); return "出错了：" + ex.Message; }
            finally { System.Threading.Interlocked.Exchange(ref _running, 0); }
        }

        private void Save() => _state.Save();

        public void Dispose() { }
    }
}
