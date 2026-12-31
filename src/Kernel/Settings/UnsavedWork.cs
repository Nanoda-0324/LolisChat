#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace LolisChat.Kernel.Settings
{
    /// <summary>
    /// 界面上改了还没存的东西：各编辑框登记自己（<see cref="Add"/>），要离开时统一过 <see cref="Leave"/>。
    /// 都存着就直接走；有没存的就停下来问——存了再走（<see cref="Save"/>）、不要了（<see cref="Discard"/>）、留在这里（<see cref="Stay"/>）。
    /// 纯逻辑，不管长什么样：界面看 <see cref="Changed"/> 把那一条画出来、收起来。只在界面线程上用。
    /// </summary>
    public sealed class UnsavedWork
    {
        /// <summary>登记的一处编辑。</summary>
        public sealed class Item
        {
            internal Item(string name, Func<bool> dirty, Func<string?> save, Func<bool>? quiet) { Name = name; Dirty = dirty; Save = save; _quiet = quiet; }

            /// <summary>问的时候怎么称呼它：「人设」。</summary>
            public string Name { get; }
            internal Func<bool> Dirty { get; }
            internal Func<string?> Save { get; }
            private readonly Func<bool>? _quiet;
            internal bool Quiet { get { try { return _quiet?.Invoke() == true; } catch { return false; } } }

            internal bool IsDirty { get { try { return Dirty(); } catch { return false; } } }

            /// <summary>存一下。null = 存上了；否则是没存成的原因。</summary>
            internal string? TrySave()
            {
                try { return Save(); }
                catch (Exception ex) { return ex.Message; }
            }
        }

        private sealed record Ask(Item? Only, Action Go, Action? Stay);

        private readonly List<Item> _items = new List<Item>();
        private Ask? _ask;

        /// <summary>开始问了、问的内容变了、问完了。</summary>
        public event Action? Changed;

        /// <summary>正等着他选。</summary>
        public bool Asking => _ask != null;

        /// <summary>问的那句：「人设」「记忆」改了还没存。</summary>
        public string Question => _ask == null ? "" : string.Concat(Dirty(_ask.Only).Select(i => "「" + i.Name + "」").Distinct()) + "有修改还没有保存。";

        /// <summary>刚才没存成的原因；没有就是 null。</summary>
        public string? Trouble { get; private set; }

        /// <summary>
        /// 登记一处编辑。
        /// </summary>
        /// <param name="dirty">现在有没有没存的。</param>
        /// <param name="save">存一下；存上了返回 null，没存成返回原因。</param>
        /// <param name="quiet">返回 true = 离开时先悄悄替他存，存不成才问；false 或不给 = 总是问。</param>
        public Item Add(string name, Func<bool> dirty, Func<string?> save, Func<bool>? quiet = null)
        {
            var item = new Item(name, dirty, save, quiet);
            _items.Add(item);
            return item;
        }

        /// <summary>这一处还在页上（没有随着换页拆掉）。</summary>
        public bool Has(Item item) => _items.Contains(item);

        /// <summary>这一页拆掉了：登记的、正在问的都作废。</summary>
        public void Clear()
        {
            _items.Clear();
            End(Asking);
        }

        /// <summary>
        /// 要离开：没有没存的就马上做 go；有就停下来问，他选了「存」或「不要了」再做。
        /// </summary>
        /// <param name="go">离开这件事本身（换页、换一条）。</param>
        /// <param name="stay">他选了留下：把界面拨回来（搜索框里刚打的字退掉）。</param>
        /// <param name="only">只看这一处（在同一页里换一条记忆）；不给就看整页。</param>
        public void Leave(Action go, Action? stay = null, Item? only = null)
        {
            if (!MustAsk(go, stay, only)) go();
        }

        /// <summary>同 <see cref="Leave"/>，但没有没存的时候只返回 false、不替你做 go（关窗口用：正在关，不能再关一次）。</summary>
        public bool MustAsk(Action go, Action? stay = null, Item? only = null)
        {
            // 那一处已经不在这页上了（等她写草稿时换了页）：没什么可问的
            // 上一次还没答的作废；先放下，存的时候编辑框会叫 Recheck，不能当成他自己存的
            bool was = Asking;
            _ask = null;
            string? trouble = null;
            foreach (var i in Dirty(only).Where(i => i.Quiet)) trouble = i.TrySave() ?? trouble;
            if (Dirty(only).Count == 0) { End(was); return false; }
            _ask = new Ask(only, go, stay);
            Trouble = trouble;
            Changed?.Invoke();
            return true;
        }

        /// <summary>现在没存的（按现在看，不是开始问的那时候：问着的时候他还能接着改别的框）。</summary>
        private List<Item> Dirty(Item? only) => _items.Where(i => (only == null || i == only) && i.IsDirty).ToList();

        /// <summary>他选了「保存」：都存上才走；有一处没存成就停在这里，说明原因。</summary>
        public void Save()
        {
            var ask = _ask;
            if (ask == null) return;
            _ask = null;   // 存的时候编辑框会叫 Recheck，不能当成他自己存的
            foreach (var i in Dirty(ask.Only))
            {
                if (i.TrySave() is not string why) continue;
                _ask = ask;
                Trouble = why;
                Changed?.Invoke();
                return;
            }
            End(true);
            ask.Go();
        }

        /// <summary>他选了「不要了」：没存的不管，直接走。</summary>
        public void Discard()
        {
            var ask = _ask;
            End(Asking);
            ask?.Go();
        }

        /// <summary>他选了「留在这里」。</summary>
        public void Stay()
        {
            var ask = _ask;
            End(Asking);
            ask?.Stay?.Invoke();
        }

        /// <summary>他没理那一条，自己点了编辑框的「保存」或「还原」：没有没存的了就把那一条收起来，留在原地。</summary>
        public void Recheck()
        {
            if (_ask == null) return;
            if (Dirty(_ask.Only).Count > 0) Changed?.Invoke();
            else Stay();
        }

        private void End(bool tell)
        {
            _ask = null;
            Trouble = null;
            if (tell) Changed?.Invoke();
        }
    }
}
