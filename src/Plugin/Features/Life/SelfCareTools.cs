using System.Threading;
using System.Threading.Tasks;
using LolisChat.Core;
using LolisChat.Features.Life;
using VPet_Simulator.Core;

namespace LolisChat.Plugin
{
    /// <summary>第二层：她自己开始一件活。</summary>
    internal sealed class StartActivityTool : ITool
    {
        private readonly SelfCareModule _m;
        public StartActivityTool(SelfCareModule m) { _m = m; }

        public string Name => "start_activity";
        public bool AlwaysInChat => true;
        public string Description => "你自己去做一件工作/学习/玩耍（桌宠本体的活动，干完有结算）。不给 name 就列出现在能做的；给 name 就开始。玩耍随你；工作、学习要他让你去、或者你问了他答应了才开。正在干别的要先 stop_activity。";
        public string ParametersSchema =>
@"{""type"":""object"",""properties"":{""kind"":{""type"":""string"",""enum"":[""work"",""study"",""play""],""description"":""类别，可省""},""name"":{""type"":""string"",""description"":""活动名，可以只写一部分""}}}";

        public async Task<string> ExecuteAsync(System.Text.Json.JsonElement args, CancellationToken ct)
        {
            string name = ToolRegistry.Str(args, "name");
            ActKind? kind = SelfCareLogic.TryParseKind(ToolRegistry.Str(args, "kind"), out var k) ? k : (ActKind?)null;
            return await _m.MW.Dispatcher.InvokeAsync(() =>
            {
                var main = _m.MW.Main;
                switch (main.State)
                {
                    case Main.WorkingState.Work: return "你正在干活（" + _m.CurrentDescription() + "），要换先 stop_activity。";
                    case Main.WorkingState.Sleep:
                        if (_m.HeSpoke) _m.Host.Asleep?.Hint();
                        return "你睡着了，没去。他只是叫你去做事的话，迷迷糊糊说一句等你醒了再去，别自己起来；他明说要你醒过来，再 control_pet wakeup。";
                    case Main.WorkingState.Travel: return "你在旅行的路上，一开活旅行就停了。没开。真要干活，让他先在旅行界面里点暂停或者回家。";
                }
                var opts = _m.Options();
                int level = _m.MW.Core.Save.Level;
                if (string.IsNullOrWhiteSpace(name))
                    return $"现在能做的（{level} 级）：\n" + SelfCareLogic.ListText(opts, level, kind);

                var o = SelfCareLogic.Find(opts, name, kind);
                if (o == null) return $"没找到「{name}」。现在能做的：\n" + SelfCareLogic.ListText(opts, level, kind);
                if (o.LevelLimit > level) return $"「{o.Name}」要 {o.LevelLimit} 级，你现在 {level} 级，做不了。";
                // 他开口的这一轮算他点了头；她自己找话说的那种，工作和学习要有套餐
                if (!_m.StartOption(o, _m.HeSpoke ? ActSource.Agreed : ActSource.Model, out string how))
                    return how.Length > 0 ? $"「{o.Name}」没开：{how}，你不能自己说去就去。想去就问他一句，他答应了再开。" : $"「{o.Name}」没开起来：VPet 不让（多半是太饿、太渴或心情太差）。";
                Log.Write($"自理：她用工具开了{SelfCareLogic.KindName(o.Kind)}「{o.Name}」{how}");
                return $"开始了：{o.Name}（{SelfCareLogic.KindName(o.Kind)}，{o.Minutes} 分钟{(how.Length > 0 ? "，" + how : "")}）。";
            }).Task.ConfigureAwait(false);
        }
    }

    /// <summary>第二层：她自己停下手上的活。</summary>
    internal sealed class StopActivityTool : ITool
    {
        private readonly SelfCareModule _m;
        public StopActivityTool(SelfCareModule m) { _m = m; }

        public string Name => "stop_activity";
        public bool AlwaysInChat => true;
        public string Description => "停下你手上正在做的工作/学习/玩耍（提前停只按已干的时间结算）。";
        public string ParametersSchema => @"{""type"":""object"",""properties"":{}}";

        public async Task<string> ExecuteAsync(System.Text.Json.JsonElement args, CancellationToken ct)
        {
            return await _m.MW.Dispatcher.InvokeAsync(() =>
            {
                string what = _m.CurrentDescription();
                if (!_m.StopCurrent()) return "你现在没在干活。";
                Log.Write("自理：她用工具停了手上的活");
                return "停了（" + what + "）。";
            }).Task.ConfigureAwait(false);
        }
    }
}
