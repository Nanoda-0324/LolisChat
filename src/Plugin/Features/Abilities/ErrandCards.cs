using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>小助手用的两张角落卡片：点一下才打开的、关掉小助手时问剩下的提醒怎么办的。都是他刚做的事的回应，安静一会儿时也弹。</summary>
    internal static class ErrandCards
    {
        public const string OpenKey = "errand-open", KeptKey = "errand-kept", RestKey = "errand-rest";

        /// <summary>每样一行：名字、类型、「打开」。游戏多一个「以后直接开」。</summary>
        /// <param name="nick">他用的简称，勾上就一起记住；没有就不提。</param>
        public static CornerCard Open(IReadOnlyList<OpenEntry> choices, Action<OpenEntry, bool> pick, Action dismissed = null, string nick = null)
        {
            var ticked = new HashSet<OpenEntry>();   // 卡片会重画（换了纸、后面又排了一张）：勾好的还勾着
            return new CornerCard
            {
                Key = OpenKey, Direct = true, Closed = dismissed,
                Head = choices.Count == 1 ? "要打开这个吗？" : "要打开哪一个？",
                Body = () =>
                {
                    var panel = new StackPanel();
                    foreach (var e in choices) panel.Children.Add(Choice(e, ticked, pick, nick, first: panel.Children.Count == 0));
                    return panel;
                },
            };
        }

        private static DockPanel Choice(OpenEntry e, HashSet<OpenEntry> ticked, Action<OpenEntry, bool> pick, string nick, bool first)
        {
            var go = ChatLook.Button("打开");
            go.VerticalAlignment = VerticalAlignment.Center;
            go.Click += (_, __) => { try { pick(e, ticked.Contains(e)); } catch (Exception ex) { Log.Write("小助手：点卡片出错 " + ex.Message); } };
            var words = new StackPanel { Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Children = { PaperCard.Body(e.Name), Kind(e) } };
            if (e.Kind == OpenKind.Game)
            {
                var always = new CheckBox { Content = nick == null ? "记住这个，以后直接打开" : $"记住「{Txt.Brief(nick, 16)}」就是它，以后直接打开", FontSize = 11, Margin = new Thickness(0, 4, 0, 0), IsChecked = ticked.Contains(e) }
                    .Follow(Control.ForegroundProperty, nameof(PanelDress.Gray));
                always.Checked += (_, __) => ticked.Add(e);
                always.Unchecked += (_, __) => ticked.Remove(e);
                words.Children.Add(always);
            }
            var row = new DockPanel { Margin = new Thickness(0, first ? 0 : 10, 0, 0) };
            DockPanel.SetDock(go, Dock.Right);
            row.Children.Add(go);
            row.Children.Add(words);
            return row;
        }

        /// <summary>这样是什么（网站、游戏……），停上去看得到打开的是哪儿。</summary>
        private static TextBlock Kind(OpenEntry e)
        {
            var kind = PaperCard.Small(e.KindText, 11);
            kind.ToolTip = e.Target;
            return kind;
        }

        /// <summary>她刚把一个网站记进收藏：叫什么、是哪个域名；不对就「不要了」，想现在看就打开。</summary>
        public static CornerCard Kept(OpenEntry e, Action open, Action undo) => new CornerCard
        {
            Key = KeptKey, Direct = true,
            Head = "已加入收藏",
            Body = () =>
            {
                var panel = new StackPanel();
                panel.Children.Add(PaperCard.Body(string.Join("、", e.Names)));
                panel.Children.Add(Kind(e));
                var drop = ChatLook.Button("取消收藏", secondary: true);
                var go = ChatLook.Button("现在打开");
                drop.Click += (_, __) => undo();
                go.Click += (_, __) => open();
                panel.Children.Add(ChatLook.ActionRow(drop, go));
                return panel;
            },
        };

        /// <summary>小助手关了，还有没到点的提醒。</summary>
        public static CornerCard Rest(IReadOnlyList<Reminder> left, DateTime now, Action cancelAll) => new CornerCard
        {
            Key = RestKey, Direct = true,
            Head = $"小助手已关闭，还有 {left.Count} 个提醒没到时间",
            Body = () =>
            {
                var panel = new StackPanel();
                foreach (var r in left) panel.Children.Add(PaperCard.Body(ReminderBook.Describe(r, now)));
                var keep = ChatLook.Button("保留，到时间提醒我");
                var drop = ChatLook.Button("全部取消", secondary: true);
                keep.Click += (_, __) => CornerCards.Close(RestKey);
                drop.Click += (_, __) => { cancelAll(); CornerCards.Close(RestKey); };
                panel.Children.Add(ChatLook.ActionRow(drop, keep));
                return panel;
            },
        };
    }
}
