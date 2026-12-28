using System;
using System.IO;
using System.Reflection;
using System.Threading;
using LolisChat.Core;
using VPet_Simulator.Windows.Interface;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 外部重启通道：有人在数据目录写 restart.request，就调用 VPet 自己的 MainWindow.Restart()
    /// （通知插件收尾 → 存档 → 拉起新进程，跟菜单里点重启同一条路）。deploy.ps1 -Restart 用它。
    /// 防循环：启动时先删掉残留请求；请求文件超过 2 分钟视为过期，只删不执行。
    /// </summary>
    internal sealed class RestartChannel : ILolisModule
    {
        public const string FileName = "restart.request";
        private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);

        private IMainWindow _mw;
        private string _path;
        private Timer _timer;
        private int _fired;

        public string Name => "重启通道";

        // 这里故意不挂心跳、自己起定时器：部署脚本（deploy.ps1 -Restart）靠这个通道重启 VPet，
        // 内核或心跳出了问题时也得能用它重启——救命绳不能拴在可能坏掉的东西上。

        public void Start(LolisChatPlugin host)
        {
            _mw = host.MW;
            _path = Path.Combine(LolisChatPlugin.DataDir, FileName);
            TryDelete();
            _timer = new Timer(_ => Check(), null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2));
            Log.Write("重启通道就绪：" + _path);
        }

        private void Check()
        {
            try
            {
                if (_fired != 0 || !File.Exists(_path)) return;
                var age = DateTime.Now - File.GetLastWriteTime(_path);
                TryDelete();
                if (age > MaxAge)
                {
                    Log.Write("重启请求已过期（" + (int)age.TotalSeconds + " 秒前），忽略。");
                    return;
                }
                if (Interlocked.Exchange(ref _fired, 1) != 0) return;

                MethodInfo restart = _mw.GetType().GetMethod("Restart", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (restart == null)
                {
                    Log.Write("重启请求：找不到 MainWindow.Restart()，VPet 版本可能变了。");
                    _fired = 0;
                    return;
                }
                Log.Write("收到重启请求，调用 VPet 的 Restart()。");
                _mw.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { restart.Invoke(_mw, null); }
                    catch (Exception ex) { Log.Write("Restart() 失败：" + (ex.InnerException ?? ex).Message); _fired = 0; }
                }));
            }
            catch (Exception ex) { Log.Write("重启通道检查失败：" + ex.Message); }
        }

        private void TryDelete()
        {
            try { if (File.Exists(_path)) File.Delete(_path); } catch { }
        }

        public void Dispose() => _timer?.Dispose();
    }
}
