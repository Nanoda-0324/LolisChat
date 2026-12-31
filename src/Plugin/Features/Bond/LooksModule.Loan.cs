#nullable enable
using System.Collections.Generic;
using System.Linq;
using LolisChat.Core;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    // 借来试穿：/调试 装扮 全开。小铺「已拥有」里什么都能点着换，换的都不存（换回原来的也一样）、不扣星糖、不报解锁，收回或者重启 VPet 就回到全开之前那身。
    // 这中间真到手的（花星糖换的、到手那张卡上点了换上的）照常存。
    internal sealed partial class LooksModule
    {
        private volatile bool _lent;
        /// <summary>全开着的时候换上的，一种一件；null 是原来的。拿着 _sync 看。</summary>
        private readonly Dictionary<LookKind, string?> _loan = new Dictionary<LookKind, string?>();

        /// <summary>这件借得到：全开着、节日的已经到过。别拿着锁调。</summary>
        private bool Lends(LookItem look) => _lent && !Hidden(look);

        /// <summary>还没到日子的，什么都不能露；星糖没起来、问不到日子的也当没到。别拿着锁调。</summary>
        private bool Hidden(LookItem look) => look.Days.Length > 0 && (_host.Stars is not { } stars || stars.Secret(look));

        /// <summary>现在身上穿的：他自己选的，盖上借来的。拿着 _sync 调。</summary>
        private LookState Now()
        {
            var s = _state.Value.Outfit();
            foreach (var (kind, id) in _loan) s.Put(kind, id);
            return s;
        }

        /// <summary>全开着：换上，不存。</summary>
        private bool Borrow(LookKind kind, string? id)
        {
            var look = Looks.Find(id);
            if (id != null && (look == null || look.Kind != kind || !Lends(look))) return false;
            lock (_sync) _loan[kind] = id;
            Log.Write($"装扮：试穿{(look == null ? "原来的" + Looks.Label(kind) : Looks.Title(look))}，不存");
            return true;
        }

        private string Lend(bool on)
        {
            _lent = on;
            if (!on) lock (_sync) _loan.Clear();
            Log.Write("装扮：试穿" + (on ? "全开" : "收回了"));
            Refresh();
            return on ? $"已全部解锁：主面板「小铺 · 已拥有」里 {Rows().Count(r => r.Unlocked)} 件都能换。只是临时试用，不会保存，输入「装扮 收回」或重启 VPet 后恢复" : "已收回，恢复为你之前的选择";
        }
    }
}
