#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using LolisChat.Core;
using LolisChat.Features.Play;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 她身边那张玩的小卡片：叫他玩（来 / 不了）、一局里的出手和比分、玩完了再来一局。穿主面板的皮肤。只管画和点了哪个，规矩在 <see cref="PlayModule"/>。
    /// 窗口、位置、什么时候露面在 <see cref="SideCard"/>。只在界面线程上用。
    /// </summary>
    internal sealed class PlayCard : SideCard
    {
        private const double FaceSize = 44;

        private readonly DispatcherTimer _roll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        private const string Ink = nameof(PanelDress.Accent);
        private const string Quiet = nameof(PanelDress.Dot);
        private Action<int> _onRoll = _ => { };
        private int _rolled;

        public PlayCard(LolisChatPlugin host) : base(host, "LolisChat 小游戏")
        {
            _roll.Tick += (_, __) => _onRoll(++_rolled);
        }

        /// <summary>他出手了：第几样。</summary>
        public Action<int> Move { get; init; } = _ => { };
        public Action Again { get; init; } = () => { };
        public Action Yes { get; init; } = () => { };

        // ---------------- 几种样子 ----------------

        /// <summary>她来叫他玩。</summary>
        public void Ask(Game g)
        {
            var text = SettingsTheme.Body($"{Who.Name} 想和你玩一局{g.Name}");
            text.Margin = new Thickness(0, 4, 0, 10);
            Paint(g, text, Buttons(("来", Yes, true), ("不了", Quit, false)));
        }

        /// <summary>等他出手（开局、上一回合亮完了）。last：上一回合，没有是 null。</summary>
        public void Turn(Match m, Round? last)
        {
            string say = last == null ? (m.Game.Throw != null ? "点一下掷骰子" : "选一个出")
                : last.Winner == Side.Tie ? "平了，再来一次" : last.Winner == Side.His ? "这回合你赢" : $"这回合 {Who.Name} 赢";
            Paint(m.Game, Board(m, last?.His, last?.Hers, say), Moves(m.Game, true));
        }

        /// <summary>他出了手，还没亮：她那边转着；靠运气的游戏两边都转。</summary>
        public void Suspense(Match m, int move)
        {
            bool luck = m.Game.Throw != null;
            var board = Board(m, luck ? 0 : move, 0, "", out var his, out var hers, hideLast: true);
            Paint(m.Game, board, Moves(m.Game, false));
            int n = m.Game.Faces.Count;
            _onRoll = i =>
            {
                hers.Child = PlayFace.Draw(m.Game.Faces[i % n], FaceSize * 0.68, Quiet);
                if (luck) his.Child = PlayFace.Draw(m.Game.Faces[(i * 5 + 2) % n], FaceSize * 0.68, Quiet);
            };
            _onRoll(_rolled);
            _roll.Start();
        }

        /// <summary>分出胜负了。</summary>
        public void Result(Match m, Round last)
        {
            string score = m.Game.Wins > 1 ? $" {m.HisWins}:{m.HerWins}" : "";
            var board = Board(m, last.His, last.Hers, (m.HisWins > m.HerWins ? "你赢了" : "你输了") + score, out _, out _, strong: true);
            Paint(m.Game, board, Buttons(("再来一局", Again, true), ("收起", Quit, false)));
        }

        // ---------------- 画 ----------------

        private void Paint(Game g, UIElement middle, UIElement buttons)
        {
            _roll.Stop();
            Paint(g.Title, g.Rule, middle, buttons);
        }

        public override void Close()
        {
            _roll.Stop();
            base.Close();
        }

        private static FrameworkElement Board(Match m, int? his, int? hers, string say) => Board(m, his, hers, say, out _, out _);

        /// <summary>两边各出了什么、比分、一句话。他在左、她在右（卡片平常在她左边，挨着她的那边是她的），比分也就从左往右念。</summary>
        private static FrameworkElement Board(Match m, int? his, int? hers, string say, out Border hisBox, out Border hersBox, bool hideLast = false, bool strong = false)
        {
            var won = strong || !hideLast && m.Rounds.Count > 0 && his != null ? m.Rounds[^1].Winner : Side.Tie;
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            hisBox = Face(m.Game, his, won == Side.His);
            hersBox = Face(m.Game, hers, won == Side.Hers);
            void Add(UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }
            Add(Sided("你", hisBox), 0);
            Add(Sided(Who.Name, hersBox), 2);
            // 亮之前比分还是上一回合的
            int a = m.HisWins, b = m.HerWins;
            if (hideLast && m.Rounds.Count > 0) { if (m.Rounds[^1].Winner == Side.His) a--; else if (m.Rounds[^1].Winner == Side.Hers) b--; }
            Add(new TextBlock
            {
                Text = m.Game.Wins > 1 ? $"{a} : {b}" : "比", FontSize = m.Game.Wins > 1 ? 18 : 13, FontWeight = m.Game.Wins > 1 ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = m.Game.Wins > 1 ? SettingsTheme.Text : SettingsTheme.Faint, Margin = new Thickness(6, 0, 6, 18), VerticalAlignment = VerticalAlignment.Center,
            }, 1);
            var line = strong ? SettingsTheme.Body(say) : SettingsTheme.Small(say.Length == 0 ? " " : say);
            if (strong) line.FontWeight = FontWeights.SemiBold;
            line.HorizontalAlignment = HorizontalAlignment.Center;
            line.TextAlignment = TextAlignment.Center;
            line.Margin = new Thickness(0, 2, 0, 8);
            line.MinHeight = 19;
            return new StackPanel { Children = { g, line } };
        }

        private static StackPanel Sided(string who, Border box)
        {
            var name = SettingsTheme.Small(who);
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.MaxWidth = 72;
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.Margin = new Thickness(0, 2, 0, 0);
            return new StackPanel { Children = { box, name } };
        }

        private static Border Face(Game g, int? which, bool won)
        {
            var box = new Border
            {
                Width = FaceSize, Height = FaceSize, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Center,
                Background = Brushes.White, BorderThickness = new Thickness(1),
                Child = which is int i ? PlayFace.Draw(g.Faces[i], FaceSize * 0.68, Ink)
                    : new TextBlock { Text = "·", FontSize = 20, Foreground = SettingsTheme.Faint, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            }.Follow(Border.BorderBrushProperty, won ? nameof(PanelDress.Accent) : nameof(PanelDress.Edge));
            return won ? box.Follow(Border.BackgroundProperty, nameof(PanelDress.Soft)) : box;
        }

        /// <summary>出手的那排按钮：有得挑就一样一个，靠运气的只有一个。</summary>
        private UIElement Moves(Game g, bool enabled)
        {
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(-3, 0, -3, 0) };
            if (g.Throw is string luck) row.Children.Add(Button(luck, () => Move(0), true, enabled));
            else
                for (int i = 0; i < g.Faces.Count; i++)
                {
                    int n = i;
                    var face = g.Faces[i];
                    var name = SettingsTheme.Small(face.Name, SettingsTheme.Text);
                    name.HorizontalAlignment = HorizontalAlignment.Center;
                    row.Children.Add(Button(new StackPanel { Children = { PlayFace.Draw(face, 26, Ink), name } }, () => Move(n), false, enabled));
                }
            return row;
        }
    }
}
