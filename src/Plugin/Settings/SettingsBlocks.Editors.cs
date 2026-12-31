using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Life;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：大段文字和密钥的编辑框（人设、提示词、核心记忆；绘画、搜索的密钥）。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        // ---------------- 大段文字（人设、提示词）：改完点保存 ----------------

        private sealed class TextFileBox
        {
            public FrameworkElement Root;

            /// <summary>把框里的字换成另一份（她新写的、旧版本）；框里有没存的先问，put 在真放进去以后做，kept 在他选了留着时做。</summary>
            public Action<string, Action, Action> Replace;

            /// <summary>这个框还在页上（没有随着换页拆掉）。</summary>
            public Func<bool> Alive;
        }

        /// <summary>
        /// 一份文本文件的编辑框：改了「保存」才写（写之前把旧的留一份，最多留 20 份）；「还原」回到文件里的；下面「旧版本」能对比、放回框里（<see cref="VersionPanel"/>）。
        /// rebuild = 写完让下一轮重建 system（人设、核心记忆）。allowEmpty = 清空等于删掉这个文件。
        /// </summary>
        private static TextFileBox TextFile(SettingsView v, string file, string label, int rows, bool rebuild, string hint, bool allowEmpty = true)
        {
            string path = Data(file);
            // 读不出来（被别的程序占着）是 null：这时不让改、不让存，不然一存就把原来那份盖掉了
            string Read() { try { return File.Exists(path) ? AtomicFile.Read(path).Replace("\r\n", "\n") : ""; } catch (Exception ex) { Log.Write($"设置页：{file} 这会儿读不出来 {ex.Message}"); return null; } }
            string saved = Read();
            var box = SettingsTheme.MultiLine(saved ?? "", rows);
            box.FontSize = SettingsTheme.BodySize - 0.5;
            var save = SettingsTheme.Button("保存", primary: true);
            var revert = SettingsTheme.LinkButton("还原");
            revert.Margin = new Thickness(4, 0, 0, 0);
            revert.VerticalAlignment = VerticalAlignment.Center;
            var state = SettingsTheme.Small("", SettingsTheme.Faint);
            state.Margin = new Thickness(12, 0, 0, 0);
            state.VerticalAlignment = VerticalAlignment.Center;
            UnsavedWork.Item item = null;
            void Replace(string text, Action put, Action kept) => v.Unsaved.Leave(() => { box.Text = text; put?.Invoke(); }, kept, item);
            var versions = new VersionPanel(v, file, box, Replace);
            bool Dirty() => saved != null && box.Text.Replace("\r\n", "\n") != saved;
            void Sync()
            {
                bool dirty = Dirty();
                save.IsEnabled = dirty;
                box.IsReadOnly = saved == null;
                revert.Content = saved == null ? "重新读取" : "还原";
                revert.Visibility = dirty || saved == null ? Visibility.Visible : Visibility.Collapsed;
                state.Text = saved == null ? "文件被其他程序占用，暂时无法修改" : dirty ? "已修改，还没有保存" : "";
                v.Unsaved.Recheck();
            }
            box.TextChanged += (_, __) => Sync();
            revert.Click += (_, __) => { saved ??= Read(); box.Text = saved ?? ""; Sync(); };
            string Save()
            {
                string text = box.Text.Replace("\r\n", "\n"), why = null;
                if (!allowEmpty && text.Trim().Length == 0) { v.Toast($"「{label}」不能为空", undo: false, error: true); return "不能为空"; }
                try
                {
                    VersionPanel.Store.Keep(path, file);
                    if (text.Trim().Length == 0) { if (File.Exists(path)) File.Delete(path); }
                    else AtomicFile.Write(path, text);
                    saved = text;
                    versions.Refresh();
                    if (rebuild) v.Host.RebuildSystemPrompt();
                    Log.Write($"设置页：保存了 {file}（{text.Length} 字）");
                    v.Toast($"已保存「{label}」" + (rebuild ? "，下一轮生效" : ""), undo: false);
                }
                catch (Exception ex) { why = ex.Message; v.Toast($"「{label}」未能保存：{why}", undo: false, error: true); }
                Sync();
                return why;
            }
            save.Click += (_, __) => Save();
            item = v.Unsaved.Add(label, Dirty, Save);
            Sync();
            var head = SettingsTheme.Body(label);
            var panel = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
            panel.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(hint)) panel.Children.Add(SettingsTheme.Small(hint, SettingsTheme.Faint));
            box.Margin = new Thickness(0, 6, 0, 6);
            panel.Children.Add(box);
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { save, revert, state } });
            panel.Children.Add(versions.Root);
            return new TextFileBox { Root = panel, Replace = Replace, Alive = () => v.Unsaved.Has(item) };
        }

        // ---------------- 密钥：只写不读 ----------------

        private const string KeyMoved = "接口已更换，请清空密钥框后重新填写";

        private sealed class KeyBox
        {
            public FrameworkElement Root;
            public Func<string, string> ReadFor;
        }

        /// <summary>密钥框：填了点「存」才写（DPAPI 加密）；框里永远不显示已存的密钥，只提示有没有。</summary>
        /// <param name="file">早先的密钥写文件名（paint.key，走 DataFile 找位置）；2.0 新加的写完整路径（<see cref="LolisChatPlugin.KeyFile"/>）。</param>
        /// <param name="address">这把密钥是给哪个地址的：以后只发给这一家（<see cref="OwnKeys"/>）。</param>
        private static KeyBox KeyFile(SettingsView v, string file, string label, string emptyHint, Func<string> address)
        {
            string path = Path.IsPathRooted(file) ? file : Data(file);
            var pb = VPetStyle.KeyBox();
            var draft = new OwnKeys.Draft();
            pb.PasswordChanged += (_, __) =>
            {
                if (pb.Password.Length == 0) draft = new OwnKeys.Draft();
                else draft.Matches(address());
            };
            string ReadFor(string target)
            {
                string typed = pb.Password.Trim();
                return typed.Length == 0 || draft.Matches(target) ? typed : null;
            }
            pb.Width = 260;
            SettingsTheme.Soften(pb);
            bool locked = Secret.Locked(path);
            VPetStyle.KeyHint(pb, File.Exists(path) && !locked, locked ? "这台电脑无法解密，请重新填写" : emptyHint);
            var save = SettingsTheme.Button("保存");
            save.Margin = new Thickness(8, 0, 0, 0);
            string Save()
            {
                try
                {
                    string target = address();
                    string k = ReadFor(target);
                    if (k == null) { v.Toast(KeyMoved, undo: false, error: true); return KeyMoved; }
                    if (k.Length == 0) { v.Toast("输入框是空的，没有修改", undo: false); return null; }
                    OwnKeys.Save(path, k, target);
                    pb.Clear();
                    VPetStyle.KeyHint(pb, true, emptyHint);
                    Log.Write($"设置页：{label} 已更新");
                    v.Toast($"已保存 · {label}（加密存放）", undo: false);
                    v.Unsaved.Recheck();
                    return null;
                }
                catch (Exception ex) { v.Toast($"{label} 未能保存：{ex.Message}", undo: false, error: true); return ex.Message; }
            }
            save.Click += (_, __) => Save();
            v.Unsaved.Add(label, () => pb.Password.Trim().Length > 0, Save);
            var name = SettingsTheme.Body(label);
            name.VerticalAlignment = VerticalAlignment.Center;
            var grid = new DockPanel { Margin = new Thickness(0, 6, 0, 6) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { pb, save } };
            DockPanel.SetDock(right, Dock.Right);
            grid.Children.Add(right);
            grid.Children.Add(name);
            return new KeyBox { Root = grid, ReadFor = ReadFor };
        }
    }
}
