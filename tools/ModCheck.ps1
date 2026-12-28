# 部署、打包之前，拿 VPet 自己的「代码插件检测」照一遍 mod 文件夹：它会拦的（弹「代码插件检测」、整个 mod 不加载），这里先知道。
#   .\tools\ModCheck.ps1                     查刚编出来的 bin\Release\LolisChat.dll
#   .\tools\ModCheck.ps1 -Mod <mod 文件夹>   查别的 mod（里面有 plugin\*.dll）
# -Quiet 只在会拦、没查成时出声。
# 返回 0 = 不拦；1 = 会拦，写出原因；2 = 没查成。不启动 VPet，也不加载被查的 dll。
# VPet 自带一整套比较新的 .NET：借它那套 coreclr 来跑 ModCheck.dll，这台机器不用另装。一个进程只能开一次，所以要单独开一个 powershell 来跑这个文件。
param(
    [string]$VPet = '',
    [string]$Mod = '',
    [switch]$Quiet
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
. "$PSScriptRoot\VPetDir.ps1"
$VPet = (Resolve-Path (Find-VPet $VPet)).Path.TrimEnd('\')
if (-not $Mod) {
    $Mod = "$PSScriptRoot\ModCheck\obj\mod"
    New-Item -ItemType Directory -Force "$Mod\plugin" | Out-Null
    Copy-Item "$PSScriptRoot\..\bin\Release\LolisChat.dll", "$PSScriptRoot\..\libs\0Harmony.dll" "$Mod\plugin" -Force
}
$Mod = (Resolve-Path $Mod).Path
dotnet build "$PSScriptRoot\ModCheck\ModCheck.csproj" -c Release -nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host '没查成：ModCheck 编译失败'; exit 2 }
$app = "$PSScriptRoot\ModCheck\bin\Release\net8.0-windows\ModCheck.dll"
$out = [IO.Path]::GetTempFileName()

Add-Type @'
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class CoreClr {
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string path, IntPtr zero, uint flags);
    [DllImport("coreclr", CallingConvention = CallingConvention.StdCall)]
    static extern int coreclr_initialize(byte[] exe, byte[] name, int count, IntPtr[] keys, IntPtr[] values, out IntPtr host, out uint domain);
    [DllImport("coreclr", CallingConvention = CallingConvention.StdCall)]
    static extern int coreclr_execute_assembly(IntPtr host, uint domain, int argc, IntPtr[] argv, byte[] path, out uint exit);
    static byte[] B(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
    static IntPtr P(string s) { var b = B(s); var p = Marshal.AllocHGlobal(b.Length); Marshal.Copy(b, 0, p, b.Length); return p; }
    public static int Run(string dir, string trusted, string app, string[] args) {
        if (LoadLibraryEx(dir + "\\coreclr.dll", IntPtr.Zero, 8) == IntPtr.Zero) throw new Exception("coreclr.dll " + Marshal.GetLastWin32Error());
        IntPtr host; uint domain, exit;
        int hr = coreclr_initialize(B(app), B("ModCheck"), 2,
            new[] { P("TRUSTED_PLATFORM_ASSEMBLIES"), P("NATIVE_DLL_SEARCH_DIRECTORIES") }, new[] { P(trusted), P(dir + ";") }, out host, out domain);
        if (hr < 0) throw new Exception("coreclr_initialize 0x" + hr.ToString("X8"));
        hr = coreclr_execute_assembly(host, domain, args.Length, Array.ConvertAll(args, a => P(a)), B(app), out exit);
        if (hr < 0) throw new Exception("coreclr_execute_assembly 0x" + hr.ToString("X8"));
        return (int)exit;
    }
}
'@
try {
    $trusted = (@(Get-ChildItem "$VPet\*.dll" | ForEach-Object FullName) + $app) -join ';'
    $code = [CoreClr]::Run($VPet, $trusted, $app, [string[]]@($VPet, $Mod, $out))
}
catch { Write-Host "没查成：$($_.Exception.Message)"; exit 2 }
$report = [IO.File]::ReadAllText($out)
[IO.File]::Delete($out)
if ($code -ne 0 -or -not $Quiet) { Write-Host $report }
exit $code
