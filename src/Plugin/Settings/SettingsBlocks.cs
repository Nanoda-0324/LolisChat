using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Companion;
using LolisChat.Features.Life;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;
using P = LolisChat.Kernel.Settings.SettingsPages;

namespace LolisChat.Plugin
{
    /// <summary>手搭的内容放在卡里的哪儿：主项上面、主项下面、「细调」里。</summary>
    internal enum BlockPlace { Top, Bottom, Tune }

    /// <summary>
    /// 设置页上手搭的内容：不是「一项一项设置」的那些——模型档案、人设、密钥、用量、记忆、状态小字、打开文件夹的按钮……
    /// 在 <see cref="Register"/> 里一行登记一块：放在哪页哪张卡、卡里哪个位置、怎么搭。卡名和某一节的卡相同就放进那张卡，
    /// 不同就自成一张卡（这时 order 决定它在页里排第几，和各节的 Order 比）。
    /// 每块都是现搭现用：切到那一页才搭，读的是那一刻的状态。
    ///
    /// 按页分在几个文件里：这里是登记表和小工具；SettingsBlocks.Editors.cs 大段文字和密钥；其余每个文件管一页或几页（Overview、Her、Abilities、Connection、Records、Lab），
    /// Lines 是看图接口和搜索服务，Transfer 是设置的导出、导入、恢复默认。
    /// </summary>
    internal static partial class SettingsBlocks
    {
        internal sealed class Block
        {
            public CardDecl Decl;
            public BlockPlace Where;
            public Func<SettingsView, FrameworkElement> Build;
        }

        private static readonly List<Block> All = new List<Block>();

        static SettingsBlocks() { Register(); }

        /// <summary>给排版用的：哪页哪张卡有手搭的内容。</summary>
        public static IEnumerable<CardDecl> Declarations => All.Select(b => b.Decl);

        public static IEnumerable<Block> For(string page, string card) => All.Where(b => b.Decl.Page == page && b.Decl.Card == card);

        private static void Add(string page, string card, double order, BlockPlace where, Func<SettingsView, FrameworkElement> build, string summary = null, string keywords = null, bool fold = false) =>
            All.Add(new Block { Decl = new CardDecl(page, card, order, summary, keywords, fold), Where = where, Build = build });

        /// <summary>「LolisActions」页的一类时候：卡里是总表里那一组规矩。</summary>
        private static void Rules(string group, string keywords)
        {
            string card = ActRulesPanel.CardOf(group);
            Add(P.Acts, card, 5, BlockPlace.Bottom, v => new ActRulesPanel(v, group, card).Root, keywords: keywords);
        }

        private static void Register()
        {
            // 概览
            Add(P.Overview, "她现在", 1, BlockPlace.Top, HerNow, "", "状态 心气 心情 好感");
            Add(P.Overview, "今天", 2, BlockPlace.Top, Today, "", "花费 预算 线路 作品");
            Add(P.Overview, "快捷", 3, BlockPlace.Top, Quick, "", "作品 文件夹 目录 资源管理器 开关 安静 安静一会儿 预算 省钱 新手引导");
            Add(P.Overview, "搭配的模组", 8, BlockPlace.Top, PartnerMods, "安装这些模组后，她会多一些能力。", "mod 搭配 适配 兼容 创意工坊 应援 天气 比心 疯狂摸摸摸 跨屏");
            Add(P.Overview, "导出与重置", 8.5, BlockPlace.Top, SettingsTransferBlock, "", "导出 导入 重置 恢复默认 迁移 备份 设置 换电脑");
            // 她
            Add(P.Her, "人设", 1, BlockPlace.Top, Persona, "她是谁、怎么说话。改完点「保存」。", "persona 性格 人设 核心记忆 回复长短");
            Add(P.Her, "人设", 1, BlockPlace.Tune, v => TextFile(v, "proactive_prompt.txt", "主动搭话的提示词", 10, false,
                "[proactive] / [scheduled] / [activity] / [monologue] 四节，# 开头是注释；下次开口时生效。[monologue] 是自言自语，{mood} 按心气填").Root, keywords: "主动搭话 提示词 prompt");
            Add(P.Her, "打分与发言本", 2, BlockPlace.Top, Notebook, keywords: "打分 /5 蒸馏本 发言本");
            // 陪伴
            Add(P.Companion, "主动搭话", 1, BlockPlace.Bottom, DriveNow, keywords: "找你说话");
            Add(P.Companion, "心气", 1, BlockPlace.Bottom, MoraleNow);
            Add(P.Companion, "作息", 3, BlockPlace.Bottom, QuietLink, keywords: "安静时段 夜间");
            Add(P.Companion, "专心计时", 4, BlockPlace.Top, FocusNow, keywords: "番茄钟 专心 计时 倒计时 pomodoro");
            // 她的生活
            Add(P.Life, "自己找事做", 1, BlockPlace.Bottom, v => Note(v.Host.WorkPassStatus?.Invoke() ?? "（自理没启动）"), keywords: "日程表 套餐 工作 学习");
            Add(P.Life, "小计划", 1.5, BlockPlace.Bottom, v => Note(v.Host.PlanStatus?.Invoke() ?? "今天还没有定（早上她醒着、过了设定的时间才会定）", SettingsTheme.Faint));
            Add(P.Life, "学画画", 2, BlockPlace.Bottom, PaintFolders);
            Add(P.Life, "学画画", 2, BlockPlace.Tune, PaintPrompt, keywords: "提示词 风格 参考图 paint_prompt");
            Add(P.Life, "研究", 3, BlockPlace.Bottom, v => Works(v, () => LolisChatPlugin.Notes(v.Host.Settings.Outputs.Value), "打开笔记文件夹", "篇笔记等文件"), keywords: "笔记 游记 回顾 文件夹");
            Add(P.Life, "小书架", 5, BlockPlace.Bottom, v => Buttons(("打开书架", () => OpenFolder(BookshelfDir(v.Host)))));
            // 我们之间
            Add(P.Us, "好感度", 0, BlockPlace.Top, PetStats, "VPet 里的好感度，喂她、送礼物会增加。", "好感 等级");
            Add(P.Us, "小委托", 1, BlockPlace.Bottom, v => Note(v.Host.QuestStatus?.Invoke() ?? "（小委托模块没启动）"));
            Add(P.Us, "心愿簿", 1, BlockPlace.Bottom, v => Buttons(("打开回忆册", () => MainPanel.Open(v.Host, MainPanel.Album))));
            // 表现；动作（从概览「搭配的模组」、VPet 的 mod 设置进）
            Add(P.Look, "她身边", 1, BlockPlace.Bottom, ActsLink);
            Add(P.Look, "发表情", 1.05, BlockPlace.Bottom, MyPicsNow, keywords: "自己的图 自定义 表情包 GIF 文件夹 添加");
            Add(P.Look, "桌面表情", 1.06, BlockPlace.Bottom, DeskPicTry, keywords: "预览 看看");
            Add(P.Acts, "她的动作", 1, BlockPlace.Top, ActsNow, keywords: "动作 LolisActions 动作包 低落");
            Rules(ActBook.Touch, "触发 规则 预设 摸头 摸身体 礼物 喂她");
            Rules(ActBook.Idle, "触发 规则 预设 频率 睡觉前 揉眼睛 打哈欠");
            Rules(ActBook.Heard, "触发 规则 预设 打招呼 晚安");
            Rules(ActBook.Cue, "触发 规则 预设 间隔 回来");
            Add(P.Acts, "说话时", 8, BlockPlace.Bottom, v => new ActPlacesPanel(v, ActPlacesPanel.Talk).Root, keywords: "标签 挑动作");
            Add(P.Acts, "姿势", 9, BlockPlace.Bottom, v => new ActPlacesPanel(v, ActPlacesPanel.Pose).Root, keywords: "猜拳 掷骰子 伸手 被哄好");
            Add(P.Acts, "动作库", 10, BlockPlace.Top, v => new ActLibrary(v).Root, "点击名称，她会做一遍，右键查看用途。", "试做 调试 预览 每个动作 关掉", fold: true);
            // 能力与安全
            Add(P.Abilities, "看图与联网", 2, BlockPlace.Bottom, VisionSearchIndex, keywords: "看图 联网 搜索 接口");
            Add(P.Abilities, "工作台", 2.5, BlockPlace.Bottom, Mcp, keywords: "MCP mcp.json");
            Add(P.Abilities, "隐私防护", 1, BlockPlace.Bottom, PrivacyNow);
            Add(P.Abilities, "小助手", 2.2, BlockPlace.Bottom, ErrandNow, keywords: "提醒 闹钟 收藏 打开");
            Add(P.Abilities, "斜杠指令", 4, BlockPlace.Bottom, Slash);
            Add(P.Abilities, "天气", 1.5, BlockPlace.Top, WeatherCity, keywords: "天气 城市 下雨 温度 open-meteo");
            // 连接与花费
            Add(P.Connection, "对话线路", 1, BlockPlace.Top, Models, keywords: "模型 档案 密钥 key 接口 地址 备用线路");
            Add(P.Connection, "绘画接口", 2, BlockPlace.Bottom, PaintLine, keywords: "绘画密钥 连通测试 试画 抓取模型 拉取模型");
            Add(P.Connection, "看图接口", 2.2, BlockPlace.Bottom, VisionLine, keywords: "看图 视觉 vision 密钥 连通测试");
            Add(P.Connection, "搜索服务", 2.4, BlockPlace.Bottom, SearchLine, keywords: "联网 搜索 tavily 博查 bocha brave searxng bing 密钥");
            Add(P.Connection, "预算", 3, BlockPlace.Bottom, BudgetToday);
            Add(P.Connection, HoursEditor.Card, 3.5, BlockPlace.Bottom, v => new HoursEditor(v).Root, keywords: "时段 几点 DeepSeek 高峰 低谷 自理 间隔 频率 常态 档案 安静时段 安静模式");
            Add(P.Connection, "用量", 9, BlockPlace.Top, v => RecordPanels.Usage(v.Host), "", "用量 账单 token 花费 费用 钱 缓存");
            // 记忆与记录
            Add(P.Records, "记忆", 0.5, BlockPlace.Top, Memory, "她记住的事，可以搜、改、删。", "记忆 核心 常用 档案 remember recall");
            Add(P.Records, "知识库", 0.8, BlockPlace.Bottom, KnowledgeShelfBlock);
            Add(P.Records, "日记", 2, BlockPlace.Top, v => RecordPanels.Diary(v.Host), "第二天她会补写前一天的日记，没聊过就不写。", "日记 diary");
            Add(P.Records, "导出与备份", 3, BlockPlace.Top, Backups, "", "备份 导出 数据目录 文件夹");
            // 实验室
            Add(P.Lab, "全部参数", 1, BlockPlace.Top, AllParams, "改过的可以单项还原。", "参数 默认值 当前值");
            Add(P.Lab, "一天模拟器", 0.5, BlockPlace.Top, DaySimulator.Block, "按你现在的设置和她现在的心气，用模拟的时间跑完一整天：她几点主动搭话、自言自语、发布委托，大约产生多少费用。陪伴和小委托使用真实规则，不请求模型，不产生费用。", "模拟 一天 模拟器 话太多 话太少 调参数");
            Add(P.Lab, "调试命令", 2, BlockPlace.Top, DebugCommands, "和 debug.cmd 一样的命令，直接在这里跑。输入「帮助」看有哪些。", "调试 debug 命令");
            Add(P.Lab, "开口日志", 3, BlockPlace.Top, SpeakLog, "开口欲达到门槛、主动搭话的记录（最近 12 条）。", "开口 日志 speak");
            Add(P.Lab, "预览", 4, BlockPlace.Top, Previews, "把各个窗口（聊天记录、工作台、心愿簿、设置页）生成图片，用来查看排版。", "渲染 预览 截图");
            RegisterAbout();
        }

        // ---------------- 小工具 ----------------

        private static string Data(string file) => LolisChatPlugin.DataFile(file);

        /// <summary>用系统默认程序打开数据目录里的一个文件（编辑区底下「直接改 settings.json」这类）。</summary>
        public static void OpenDataFile(string file) => OpenFile(Data(file));

        /// <summary>灰色小字（状态、说明）。</summary>
        private static FrameworkElement Note(string text, Brush color = null) => SettingsTheme.Small(text, color ?? SettingsTheme.SubText);

        private static FrameworkElement Buttons(params (string label, Action act)[] items)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 6, 0, 2) };
            foreach (var (label, act) in items)
            {
                var b = SettingsTheme.Button(label);
                b.Margin = new Thickness(0, 0, 8, 4);
                b.Click += (_, __) => { try { act(); } catch (Exception ex) { Log.Write($"设置页：「{label}」出错 {ex.Message}"); } };
                row.Children.Add(b);
            }
            return row;
        }

        public static void OpenFolder(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true })?.Dispose();
        }

        private static void OpenFile(string path)
        {
            if (!File.Exists(path)) { OpenFolder(Path.GetDirectoryName(path)); return; }
            Process.Start(new ProcessStartInfo("notepad.exe", "\"" + path + "\"") { UseShellExecute = true })?.Dispose();
        }

        private static string Dir(string configured, string fallback)
        {
            string d = string.IsNullOrWhiteSpace(configured) ? fallback : Environment.ExpandEnvironmentVariables(configured.Trim());
            return d;
        }


        private static string BookshelfDir(LolisChatPlugin h) => Dir(h.Settings.Bookshelf.Value.Dir, Path.Combine(LolisChatPlugin.WorkspaceDir(), "书架"));

        /// <summary>一行「名字：值」的小表（概览用）。</summary>
        private static FrameworkElement Pairs(params (string name, string value)[] rows)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < rows.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var n = SettingsTheme.Small(rows[i].name);
                n.Margin = new Thickness(0, 4, 8, 4);
                var v = SettingsTheme.Body(rows[i].value);
                v.Margin = new Thickness(0, 3, 0, 3);
                Grid.SetRow(n, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                g.Children.Add(n);
                g.Children.Add(v);
            }
            return g;
        }
    }
}
