using System;
using System.Windows;

namespace LolisChat.ActionTester
{
    /// <summary>动作测试：看动作包里每个动作的画面，点一下让正开着的 VPet 里的她做一遍。用法见 docs/改装指南.md「她的表情和动作」。</summary>
    internal static class App
    {
        [STAThread]
        private static void Main(string[] args)
        {
            var app = new Application();
            app.DispatcherUnhandledException += (_, e) => { MessageBox.Show(e.Exception.Message, "动作测试"); e.Handled = true; };
            app.Run(new MainWindow(args.Length > 0 ? args[0] : null));   // 把动作包的文件夹拖到图标上，就直接看那个
        }
    }
}
