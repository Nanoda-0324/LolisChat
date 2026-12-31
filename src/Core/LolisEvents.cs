using System;
using System.Collections.Generic;

namespace LolisChat.Core
{
    /// <summary>一轮是怎么停下来的（出错的看 <see cref="TurnInfo.Failed"/>）。</summary>
    public enum TurnEnd
    {
        /// <summary>说完了。</summary>
        Done,
        /// <summary>他叫停了（只有工作台会留着做过的步骤）。</summary>
        Stopped,
        /// <summary>步数用完了，活没干完。</summary>
        OutOfSteps,
        /// <summary>最后这句到了输出上限还没写完：正文是空的（全用来想了），或者断在半句。</summary>
        Unfinished,
    }

    /// <summary>一轮对话结束的信息。</summary>
    public sealed class TurnInfo
    {
        /// <summary>null = 他打字发起的；否则是发起方的标签，如 "proactive-scheduled"。</summary>
        public string Tag { get; init; }
        public string Reply { get; init; }
        public bool Failed { get; init; }
        public TurnEnd End { get; init; }
        public DateTime At { get; init; }
        /// <summary>这一轮调了几次工具（检查"嘴上说做了、其实没调工具"用）。</summary>
        public int ToolCalls { get; init; }
        /// <summary>他这一轮说的原话，一条一句（她主动开的口是空的）。</summary>
        public IReadOnlyList<string> Said { get; init; } = Array.Empty<string>();
        /// <summary>她听出来他是什么口气（<see cref="ToneTag"/>）；没写是 null。</summary>
        public string Tone { get; init; }
        public bool IsUser => Tag == null;
    }

    /// <summary>
    /// 事件中心。模块之间不互相调用，只在这里发事件、订事件：
    ///   UserSpoke     他按了发送（进对话循环之前就发，忙的时候也发）
    ///   TurnCompleted 一轮对话结束（他发起的或主动搭话，成功或失败）
    ///   PetSaid       桌宠头顶冒了一句气泡（任何来源：她自己、别的 mod 的结算、VPet 系统提示）
    ///   Interacted    他和她一起做了点什么，但没说话（玩小游戏）：算理过她，不算聊天；参数是做了什么（日志用）
    ///   CameBack      他离开电脑一阵又回来了；参数是离开了几分钟
    /// 每个订阅者单独 try：一个模块出错不影响别的模块，也不影响发事件的人。
    /// </summary>
    public sealed class LolisEvents
    {
        public event Action<string> UserSpoke;
        public event Action<TurnInfo> TurnCompleted;
        public event Action<string> PetSaid;
        public event Action<string> Interacted;
        public event Action<double> CameBack;

        public void RaiseUserSpoke(string text) => Raise(UserSpoke, text, nameof(UserSpoke));
        public void RaiseTurnCompleted(TurnInfo turn) => Raise(TurnCompleted, turn, nameof(TurnCompleted));
        public void RaisePetSaid(string text) => Raise(PetSaid, text, nameof(PetSaid));
        public void RaiseInteracted(string what) => Raise(Interacted, what, nameof(Interacted));
        public void RaiseCameBack(double minutes) => Raise(CameBack, minutes, nameof(CameBack));

        public static void Raise<T>(Action<T> handlers, T arg, string name)
        {
            if (handlers == null) return;
            foreach (Action<T> h in handlers.GetInvocationList())
            {
                try { h(arg); }
                catch (Exception ex)
                {
                    Log.Write($"事件 {name} 的订阅者 {h.Method.DeclaringType?.Name}.{h.Method.Name} 出错：{ex.Message}");
                }
            }
        }
    }
}
