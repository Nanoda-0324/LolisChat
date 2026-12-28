using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Bond;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 心愿簿的几样东西（回忆册里用）：里程碑、小约定（能停用）、她写的小纸条、一起完成过的小委托贴纸，还有顶上那两行小字。
    /// 她写好一张纸条时弹的角落卡片（<see cref="NoteCard"/>）也用这里的纸条样子。
    /// </summary>
    internal static class QuestBookParts
    {
        /// <summary>她写好一张小纸条：右下角弹一张角落卡片（排在补看后面也行），「打开看看」打开回忆册。</summary>
        public static CornerCard NoteCard(QuestNote note, Action openBook) => new CornerCard
        {
            Key = "note:" + note.At.Ticks,
            Head = "她给你写了张小纸条",
            Look = CardLook.Note,
            Body = () =>
            {
                var words = PaperCard.Letter(note.Text);
                words.ToolTip = note.Reason;
                return words;
            },
            LinkText = "已收进回忆册 · 打开看看",
            Link = openBook,
        };

        private static readonly Brush Ink = Rgb(0x3D, 0x3D, 0x3D);
        private static readonly Brush Faint = Rgb(0x9A, 0x9A, 0x9A);

        /// <summary>顶上两行小字：一起完成过几个、连续几天、几张纸条；再几枚贴纸解锁什么（小约定和装扮里先到的那个）。</summary>
        /// <param name="look">装扮的下一件、还差几枚。</param>
        public static (string sub, string next) Lines(QuestBook book, DateTime now, (LookItem look, int left)? look = null)
        {
            var (stickers, notes, streak) = book.Snapshot(now);
            int best = book.State.BestStreak;
            string sub = $"一起完成过 {stickers.Count} 个委托" + (streak > 0 ? $" · 今日委托连续 {streak} 天" : "") + (best > 1 ? $"（最长 {best} 天）" : "") + $" · 小纸条 {notes.Count} 张";
            int nextAt = QuestBook.NextUnlockAt(stickers.Count);
            if (look is { } l && l.left <= nextAt - stickers.Count) return (sub, $"再 {l.left} 枚贴纸解锁{Looks.Title(l.look)}");
            return (sub, $"再 {nextAt - stickers.Count} 枚贴纸解锁{Unlock.Label(QuestBook.UnlockKindAt(nextAt))}");
        }

        /// <summary>样例数据（只在内存里，看排版用）：几枚贴纸、两张纸条、两个小约定（一个停用）。</summary>
        public static QuestBook Demo()
        {
            var b = new QuestBook(null);
            var t = DateTime.Now.AddDays(-3);
            var kinds = new[] { QuestKind.Pat, QuestKind.Ask, QuestKind.Water, QuestKind.Music, QuestKind.Walk, QuestKind.Chat };
            for (int i = 0; i < 12; i++)
            {
                var at = t.AddHours(i * 5);
                var q = new Quest { Kind = kinds[i % kinds.Length], Target = 1, Daily = i % 4 == 0, IssuedAt = at, Deadline = at.AddHours(1), Announced = true, Param = "joke" };
                b.Issue(q);
                if (q.Judged) b.Judge(q.Id, i % 2 == 0 ? "冷是冷了点，但我笑了。" : "喝完了才许回来！", at.AddMinutes(5), out _);
                else { if (q.Kind == QuestKind.Pat) b.Pat(at.AddMinutes(5)); else if (q.Kind == QuestKind.Music) b.Music(at.AddMinutes(5), 1); else if (q.Kind == QuestKind.Walk) b.Away(at.AddMinutes(5), 6); else b.Chat(at.AddMinutes(5)); b.SetComment(q.Id, "嘿嘿，表现不错嘛。"); }
            }
            b.UnlockDone(10, "小笨蛋", t.AddDays(1));
            b.QueueUnlock(30); b.UnlockDone(30, "今天也要乖乖的喵", t.AddDays(2));
            b.SetUnlockOff(30, true);
            while (b.PeekNote() != null) b.NoteWritten(b.PeekNote(), null, t);
            b.QueueNote("他第一次完成了「聊点特别的」这类委托（讲个笑话）");
            b.NoteWritten(b.PeekNote(), "今天你讲的那个笑话，我其实偷偷笑了好久。\n下次再讲一个更冷的，我也会接住的。\n——" + Who.Name, t.AddDays(1));
            b.QueueNote("今日委托他已经连续完成 3 天了");
            b.NoteWritten(b.PeekNote(), "连着三天都没让我失望呢。\n……才、才没有很感动。\n——" + Who.Name, t.AddDays(2));
            return b;
        }

        /// <summary>一枚里程碑：达成的淡金底、没达成的只描边。</summary>
        public static Border Badge(Milestone m) => new Border
        {
            Background = m.Reached ? Rgb(0xF6, 0xEF, 0xDC) : Brushes.Transparent,
            BorderBrush = m.Reached ? Rgb(0xE6, 0xD8, 0xB4) : Rgb(0xE2, 0xE2, 0xE2), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 6, 6), ToolTip = m.Tip,
            Child = new TextBlock { Text = (m.Reached ? "✓ " : "") + m.Name, FontSize = 11.5, Foreground = m.Reached ? Rgb(0x8A, 0x76, 0x50) : Rgb(0xAA, 0xAA, 0xAA) },
        };

        /// <summary>一条小约定：种类、内容、第几枚解锁的；右边「停用 / 启用」，点了以后 changed 重画。</summary>
        public static Border UnlockRow(QuestBook book, Unlock u, Action changed)
        {
            var row = new DockPanel();
            var toggle = new TextBlock
            {
                Text = u.Off ? "启用" : "停用", FontSize = 11.5, Foreground = Faint, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
                ToolTip = u.Off ? "她会重新用起来" : "她不会再用这个",
            };
            toggle.MouseLeftButtonUp += (_, __) =>
            {
                book.SetUnlockOff(u.At, !u.Off);
                Log.Write($"回忆册：{(u.Off ? "启用" : "停用")}{Unlock.Label(u.Kind)}「{u.Text}」");
                changed?.Invoke();
            };
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(Unlock.Label(u.Kind) + "　") { FontSize = 11.5, Foreground = Faint });
            text.Inlines.Add(new System.Windows.Documents.Run(u.Text) { FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = u.Off ? Faint : Ink });
            text.Inlines.Add(new System.Windows.Documents.Run($"　第 {u.At} 枚贴纸 · {u.When:MM-dd}" + (u.Off ? " · 已停用" : "")) { FontSize = 11, Foreground = Faint });
            row.Children.Add(text);
            return new Border
            {
                Background = SettingsTheme.Background, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 6),
                Opacity = u.Off ? 0.7 : 1, Child = row,
            };
        }

        /// <summary>回忆册里的一张纸条：日期和缘由一行小字、正文。用他选的那种纸。</summary>
        internal static Border NotePaper(QuestNote n, PaperDress paper)
        {
            var head = new TextBlock
            {
                Text = n.At.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(n.Reason) ? "" : "　" + ShortReason(n.Reason)),
                FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4), ToolTip = n.Reason,
            }.Gray();
            return PaperCard.Sheet(paper, new StackPanel { Children = { head, PaperCard.Letter(n.Text) } }, paper.Edge, new Thickness(14, 10, 14, 12), band: 4);
        }

        /// <summary>缘由太长时只留第一条。</summary>
        private static string ShortReason(string reason)
        {
            string r = reason.Split('；')[0];
            r = r.Replace("他第一次完成了", "第一次完成").Replace("今日委托他已经", "今日委托");
            int paren = r.IndexOf('（');
            return paren > 0 ? r.Substring(0, paren) : r;
        }

        /// <summary>一枚贴纸：她的评语（写全，多长就多高），底下是日期和哪件委托，角上一枚小图。没有评语的把委托写大。用他选的那种纸。</summary>
        public static Border StickerTile(Sticker s, PaperDress paper)
        {
            bool said = !string.IsNullOrEmpty(s.Comment);
            var words = new TextBlock { Text = said ? "「" + s.Comment + "」" : s.Title, FontSize = 13, LineHeight = 19, Foreground = SettingsTheme.Text, TextWrapping = TextWrapping.Wrap };
            var foot = new TextBlock
            {
                Text = s.At.ToString("MM-dd", CultureInfo.InvariantCulture) + (said ? " · " + s.Title : "") + (s.Daily ? " · 今日委托" : ""),
                FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Bottom,
            }.Gray();
            var inside = new DockPanel { Children = { foot } };
            DockPanel.SetDock(foot, Dock.Bottom);
            if (paper.Mark is { } mark)
            {
                var stamp = PaperCard.Stamp(mark, 22);
                stamp.Margin = new Thickness(6, -2, -4, 0);
                DockPanel.SetDock(stamp, Dock.Right);
                inside.Children.Add(stamp);
            }
            inside.Children.Add(words);
            var tile = PaperCard.Sheet(paper, inside, paper.Edge, new Thickness(12, 10, 12, 8), band: 4);
            tile.Width = 188;
            tile.MinHeight = 92;
            tile.Margin = new Thickness(0, 0, 8, 8);
            return tile;
        }

        private static SolidColorBrush Rgb(byte r, byte g, byte b) => SettingsTheme.Solid(r, g, b);
    }
}
