#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>小铺这会儿的样子：几颗、今天怎么来的、架上有什么、还有没有没到的节日、他有哪些、图鉴。</summary>
    internal sealed record ShopFace(int Balance, int Today, string From, IReadOnlyList<ShopRow> Goods, bool Ahead, IReadOnlyList<LookRow> Looks, IReadOnlyList<GuideRow> Guide);

    /// <summary>
    /// 主面板的「小铺」一栏，分三块：「商店」是星糖有几颗、架上能换的、过去了的节日专属；「已拥有」是装扮（换样子都在这）；「图鉴」是全部样子，写着怎么来的、怎么得。
    /// 点「100 颗」先问一句「确定换？」，四秒不点变回去。还没到的节日只写「还没到」，不写是什么。
    /// 「星糖和小铺」关着时没有这一栏，装扮在回忆册里。
    /// </summary>
    internal sealed class ShopView : Grid, IPanelTab
    {
        /// <summary>三块的编号（从 1 起，和上面那排格子对应）。</summary>
        public const int Store = 1, Mine = 2, Guide = 3;

        private static readonly TimeSpan Think = TimeSpan.FromSeconds(4);

        private readonly LolisChatPlugin _host;
        private readonly ShopFace? _sample;
        private readonly StackPanel _content = new StackPanel { Margin = new Thickness(26, 20, 28, 40), MaxWidth = 900 };
        private readonly ScrollViewer _scroll;
        private int _page = Store;

        public ShopView(LolisChatPlugin host, PanelSample? sample = null)
        {
            _host = host;
            _sample = sample?.Shop;
            Background = Brushes.Transparent;   // 底由主面板刷（皮肤）
            TextElement.SetFontFamily(this, SettingsTheme.Font);
            Children.Add(_scroll = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            if (_sample != null) return;
            if (host.Stars is { } stars) stars.Changed += Redraw;
            if (host.Looks is { } looks) looks.Changed += Redraw;
        }

        /// <summary>整页内容（渲染预览用）。</summary>
        public FrameworkElement PageContent => _content;

        public void Shown() => Render();

        /// <summary>翻到哪一块，从头看起。</summary>
        public void Turn(int page)
        {
            _page = page;
            Render();
            _scroll.ScrollToTop();
        }

        public void Detach()
        {
            if (_host.Stars is { } stars) stars.Changed -= Redraw;
            if (_host.Looks is { } looks) looks.Changed -= Redraw;
        }

        private void Redraw() => Dispatcher.BeginInvoke(new Action(() => { if (IsVisible) Render(); }));

        private ShopFace? Face()
        {
            if (_sample != null) return _sample;
            if (_host.Stars is not { } stars || _host.Looks is not { } looks) return null;
            var (today, from) = stars.Today;
            var (goods, ahead) = stars.Goods();
            return new ShopFace(stars.Balance, today, from, goods, ahead > 0, looks.Rows(), stars.Guide());
        }

        private void Render()
        {
            _content.Children.Clear();
            if (Face() is not { } face) { _content.Children.Add(SettingsTheme.Small("小铺没有启动，请查看日志了解原因。")); return; }
            var mine = face.Looks.Where(r => r.Unlocked).ToList();
            var title = SettingsTheme.Title("小铺");
            title.Margin = new Thickness(2, 0, 14, 0);
            title.VerticalAlignment = VerticalAlignment.Center;
            var tabs = SettingsTheme.Segments(new[] { "商店", $"已拥有 {mine.Count}", $"图鉴 {face.Guide.Count(g => g.Have)}/{face.Guide.Count}" }, _page, Turn);
            var purse = Purse(face.Balance);
            DockPanel.SetDock(purse, Dock.Right);
            _content.Children.Add(new DockPanel { Margin = new Thickness(0, 0, 0, 14), LastChildFill = false, Children = { title, tabs, purse } });
            string? lost = _sample == null ? _host.Packs?.Trouble : null;
            if (lost != null)
            {
                var line = SettingsTheme.Small(lost, SettingsTheme.Bad);
                line.Margin = new Thickness(4, 0, 0, 12);
                _content.Children.Add(line);
            }
            switch (_page)
            {
                case Mine: AddMine(mine); break;
                case Guide: AddGuide(face); break;
                default: AddStore(face, lost == null); break;
            }
        }

        // ---------------- 商店 ----------------

        private void AddStore(ShopFace face, bool whole)
        {
            var today = SettingsTheme.Small((face.Today == 0 ? "今天还没有获得星糖。" : $"今天 +{face.Today}：{face.From}。")
                + $"今日委托 {Stars.Daily} 颗，小委托 {Stars.Small} 颗（每天最多 {Stars.SmallPerDay} 个），心愿 {Stars.Wish(0)}～{Stars.Wish(1)} 颗，里程碑 {Stars.Milestone} 颗，今日委托每连续七天再加 {Stars.Week} 颗。");
            today.Margin = new Thickness(2, 0, 0, 16);
            _content.Children.Add(today);
            Group("可兑换", "只改变外观。皮肤、气泡、特效可以先试用十秒再决定。", face.Goods.Where(g => !g.Festive).ToList(), false, whole ? "已全部兑换。" : null);
            Group("节日专属", "从节日当天起一周内，开着 VPet 就会免费送给你，之后用星糖兑换。", face.Goods.Where(g => g.Festive).ToList(), face.Ahead, null);
        }

        /// <summary>右上角：有几颗。</summary>
        private static FrameworkElement Purse(int balance)
        {
            FrameworkElement candy = Wardrobe.Pat("candy") is { } sweets ? Wardrobe.Icon(sweets.Sign, 20) : new TextBlock { Text = "✦", FontSize = 16, Foreground = SettingsTheme.PaleGold };
            candy.VerticalAlignment = VerticalAlignment.Center;
            var many = new TextBlock { Text = Num.Format($"{balance}"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = SettingsTheme.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 2, 0) };
            var name = SettingsTheme.Small("星糖");
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(5, 0, 0, 0);
            return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { candy, name, many } };
        }

        private void Group(string title, string note, IReadOnlyList<ShopRow> goods, bool ahead, string? empty)
        {
            if (goods.Count == 0 && !ahead && empty == null) return;
            var body = LooksCard.Sections(goods, g => g.Look.Kind, Goods);
            if (ahead) body.Children.Add(Secret());
            if (body.Children.Count == 0) body.Children.Add(SettingsTheme.Small(empty!));
            Put(title, note, body);
        }

        /// <summary>一段：标题、一句话、下面的格子，直接摆在页面上。</summary>
        private void Put(string title, string note, StackPanel body)
        {
            var name = SettingsTheme.Body(title);
            name.FontWeight = FontWeights.SemiBold;
            var say = SettingsTheme.Small(note);
            say.Margin = new Thickness(0, 2, 0, 10);
            body.Margin = new Thickness(0, 0, 0, 8);
            _content.Children.Add(new StackPanel { Margin = new Thickness(2, 0, 0, 0), Children = { name, say, body } });
        }

        private static Shelf Secret() => new Shelf { Children = { LookTile.Blank("还没到", "到节日当天自动获得") } };

        /// <summary>架上的一格：最下面是「试用」和几颗。</summary>
        private Border Goods(ShopRow g)
        {
            FrameworkElement? test = null;
            if (LooksCard.CanTry(g.Look.Kind))
            {
                var b = SettingsTheme.GoLink("试用", 11.5);
                b.Click += (_, _) => { if (_sample == null) _host.Looks.Try(g.Look); };
                test = b;
            }
            return LookTile.Build(g.Look.Kind, g.Look, test, Price(g));
        }

        /// <summary>换得起的是按钮；换不起的只写一行字（做成点不了的按钮，VPet 的样式会把字淡到看不清）。</summary>
        private FrameworkElement Price(ShopRow g)
        {
            string price = $"{g.Look.Price} 颗";
            if (g.Can != BuyResult.Ok)
            {
                return LookTile.Note(g.Can == BuyResult.Short ? $"{price}，还差 {g.Short}" : price);
            }
            var b = LookTile.Key(price, () => { });
            bool asked = false;
            var back = new DispatcherTimer { Interval = Think };
            back.Tick += (_, _) => { back.Stop(); asked = false; b.IsEnabled = true; b.Content = price; };
            b.Click += (_, _) =>
            {
                if (!asked) { asked = true; b.Content = "确定兑换？"; back.Start(); return; }
                back.Stop();
                if (_sample != null) return;
                b.IsEnabled = false;
                if (_host.Stars.Buy(g.Look.Id) == BuyResult.Ok) return;   // 整页会重画
                b.Content = "兑换失败，请稍后再试";
                back.Start();
            };
            return b;
        }

        // ---------------- 已拥有、图鉴 ----------------

        private void AddMine(IReadOnlyList<LookRow> mine)
        {
            var body = LooksCard.Wearing(mine, (kind, id) => { if (_sample == null) _host.Looks.Wear(kind, id); }, kind => kind == LookKind.Panel ? PanelSwitches() : null);
            if (mine.Count == 0) body.Children.Add(SettingsTheme.Small("还没有装扮。可以攒贴纸解锁，或者用星糖兑换。"));
            Put("装扮", "点一下换上，选「原来的」可以随时换回。", body);
        }

        /// <summary>主面板皮肤底下那两个开关（和设置「表现 → 皮肤」是同两项）。</summary>
        private UIElement? PanelSwitches()
        {
            if (_host.Kernel?.Settings.Section<LooksConfig>() is not { } cfg) return null;
            var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            void Add(string text, string tip, bool on, Action<LooksConfig, bool> set)
            {
                var name = SettingsTheme.Body(text);
                name.VerticalAlignment = VerticalAlignment.Center;
                name.Margin = new Thickness(8, 0, 24, 0);
                var key = SettingsTheme.Switch(on);
                key.IsEnabled = _sample == null;
                key.Click += (_, _) => cfg.Update(c => set(c, key.IsChecked == true));
                AutomationProperties.SetName(key, text);
                row.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, ToolTip = tip, Background = Brushes.Transparent, Children = { key, name } });
            }
            Add("VPet 界面跟着皮肤", "VPet 的设置、商店、工作等窗口使用同一套颜色，不用皮肤时是 VPet 原来的主题", cfg.Value.SyncVPet, (c, on) => c.SyncVPet = on);
            Add("动态皮肤", "花瓣会飘落、小猫会走动。全屏游戏或面板最小化时自动停止", cfg.Value.Falling, (c, on) => c.Falling = on);
            return row;
        }

        private void AddGuide(ShopFace face)
        {
            var body = LooksCard.Sections(face.Guide, g => g.Look.Kind, Entry);
            if (face.Ahead) body.Children.Add(Secret());
            Put("图鉴", "全部装扮和获取方式。还没到的节日不计入总数。", body);
        }

        private Border Entry(GuideRow g)
        {
            var how = LookTile.Note(g.How);
            if (g.Have) how.Follow(TextBlock.ForegroundProperty, nameof(PanelDress.Ink));
            var tile = LookTile.Build(g.Look.Kind, g.Look, how, null, dim: !g.Have);
            if (g.Look.Pack.Length > 0 && _host.Packs?.Seen.FirstOrDefault(p => p.Pack?.Id == g.Look.Pack)?.Pack is { } pack) tile.ToolTip = $"来自内容包「{pack.Name}」";
            return tile;
        }
    }
}
