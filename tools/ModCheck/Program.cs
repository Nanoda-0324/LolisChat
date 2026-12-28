using System;
using System.IO;
using System.Reflection;
using System.Threading;

// 拿 VPet 自己的「代码插件检测」照一遍 mod 文件夹（里面要有 plugin\*.dll）。只看，不加载、不改任何东西。
// 别直接跑：VPet 用的 .NET 比这台机器装的新，要借它自带的那一套来跑，见 tools\ModCheck.ps1。
//   参数：VPet 安装目录、mod 文件夹、结果写到哪个文件
// 会被拦的返回 1，并写出 VPet 要弹的那段话；这一版 VPet 里找不到检测返回 2。
static class Program
{
    static int Main(string[] args)
    {
        using var say = new StreamWriter(args[2]);
        try
        {
            var check = Assembly.LoadFrom(Path.Combine(args[0], "VPet-Simulator.Windows.dll")).GetType("VPet_Simulator.Windows.WorkshopProbablyCheck");
            var scan = check?.GetMethod("Scan", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (scan == null) { say.WriteLine("这一版 VPet 里没找到代码插件检测，没查成"); return 2; }
            var result = scan.Invoke(null, new object?[] { new DirectoryInfo(args[1]), default(CancellationToken), null })!;
            var type = result.GetType();
            say.WriteLine(type.GetMethod("Report")!.Invoke(result, null));
            return (bool)type.GetProperty("Blocked")!.GetValue(result)! ? 1 : 0;
        }
        catch (Exception ex) { say.WriteLine("没查成：" + ex); return 2; }
    }
}
