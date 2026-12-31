using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using LolisChat.Core;
using LolisChat.Kernel;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    // 设置页上手搭的内容：「概览 · 导出与重置」——导出设置、导入设置、全部恢复默认。登记在 SettingsBlocks.cs 的 Register 里。
    internal static partial class SettingsBlocks
    {
        private static FrameworkElement SettingsTransferBlock(SettingsView v)
        {
            var h = v.Host;
            var panel = new StackPanel();
            panel.Children.Add(Note("导出整份 settings.json，不含单独的密钥文件、人设和记忆。隐私词、指令和地址也会导出，可能含口令，分享前请检查。"));
            var reset = SettingsTheme.Button("全部恢复默认…");
            reset.Margin = new Thickness(0, 0, 8, 4);
            // 恢复默认动的是整份设置：点第一下只问一句，5 秒内再点一下才做
            object resetLabel = reset.Content;
            var armed = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            armed.Tick += (_, __) => { armed.Stop(); reset.Content = resetLabel; };
            v.OnLeave(armed.Stop);
            reset.Click += (_, __) =>
            {
                if (!armed.IsEnabled) { reset.Content = "再点一次：所有设置恢复默认"; armed.Start(); return; }
                armed.Stop();
                reset.Content = resetLabel;
                Replace(v, null, "恢复默认前", "所有设置已恢复默认");
            };
            var row = Buttons(("导出设置", () => Export(v)), ("导入设置", () => Import(v)));
            ((Panel)row).Children.Add(reset);
            panel.Children.Add(row);
            panel.Children.Add(SettingsTheme.Small("导入或重置前，会自动备份现在的设置。", SettingsTheme.Faint));
            return panel;
        }

        private static void Export(SettingsView v)
        {
            var store = v.Host.Settings.Store;
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "导出设置", Filter = "LolisChat 设置 (*.json)|*.json",
                FileName = "LolisChat 设置 " + v.Host.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json",
            };
            if (dlg.ShowDialog(Window.GetWindow(v)) != true) return;
            try
            {
                var env = SettingsTransfer.Export(store.Snapshot(), LolisChatPlugin.Version, v.Host.Now);
                AtomicFile.Write(dlg.FileName, env.ToJsonString(KernelJson.Settings));
                Log.Write("设置页：导出设置 → " + Path.GetFileName(dlg.FileName));
                v.Toast("已导出：" + Path.GetFileName(dlg.FileName) + "。分享前请检查手填内容", undo: false);
            }
            catch (Exception ex) { v.Toast("导出失败：" + ex.Message, undo: false, error: true); }
        }

        private static void Import(SettingsView v)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "导入设置", Filter = "LolisChat 设置 (*.json)|*.json|所有文件|*.*" };
            if (dlg.ShowDialog(Window.GetWindow(v)) != true) return;
            JsonObject root;
            try
            {
                root = SettingsTransfer.Import(File.ReadAllText(dlg.FileName), out string error, key => v.Host.Settings.Store.Find(key) != null);
                if (root == null) { v.Toast("导入失败：" + error, undo: false, error: true); return; }
            }
            catch (Exception ex) { v.Toast("无法读取这个文件：" + ex.Message, undo: false, error: true); return; }
            var missing = v.Host.Settings.Store.Snapshot().Select(kv => kv.Key).Except(root.Select(kv => kv.Key)).ToList();
            string preview = missing.Count > 0 ? "以下节会恢复默认：" + string.Join("、", missing) : "将替换当前设置。";
            if (MessageBox.Show(Window.GetWindow(v), preview + "\n导入前会备份。继续吗？", "导入设置",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            Replace(v, root, "导入前", $"已导入 {root.Count} 节设置（{Path.GetFileName(dlg.FileName)}）");
        }

        /// <summary>先把现在的 settings.json 存一份进 backups，再整份换掉；换完重画当前页。</summary>
        private static void Replace(SettingsView v, JsonObject root, string why, string done)
        {
            var store = v.Host.Settings.Store;
            string backup;
            try
            {
                string dir = LolisChatPlugin.Layout.BackupsDir;
                Directory.CreateDirectory(dir);
                var now = v.Host.Now;
                string stem = Path.Combine(dir, $"设置-{why}-{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}");
                backup = LolisSettings.KeepBeforeReplace(stem, SettingsTransfer.Export(store.Snapshot(), LolisChatPlugin.Version, now));
            }
            catch (Exception ex) { v.Toast("当前设置未能备份，先不做修改：" + ex.Message, undo: false, error: true); return; }
            try
            {
                v.Host.Settings.ReplaceSettings(root);
                Log.Write($"设置页：{done}；原来的存在 backups\\{Path.GetFileName(backup)}");
                v.Open(v.CurrentPage);
                v.Toast(done + "。原设置已备份至 backups\\" + Path.GetFileName(backup), undo: false);
            }
            catch (Exception ex) { v.Toast("没有替换成功：" + ex.Message, undo: false, error: true); }
        }
    }
}
