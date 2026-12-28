using System;
using LolisChat.Core;

/// <summary>日志脱敏：像密钥的东西写进日志前遮掉，正常的日志一个字不动。</summary>
internal static partial class Program
{
    private static void LogTests()
    {
        Console.WriteLine("[日志] 写之前遮掉像密钥的东西");
        Check(Log.Redact("主线路 sk-abcdEFghIJklMNopQRst12 连不上") == "主线路 sk-… 连不上", "sk- 开头的长串");
        Check(Log.Redact("Authorization: Bearer abc.def-ghi_jkl123") == "Authorization: Bearer …", "Bearer 令牌");
        Check(Log.Redact("搜索 key tvly-abcd1234efgh5678 超时") == "搜索 key tvly-… 超时", "tvly- 开头的长串");
        Check(Log.Redact("\"ApiKey\": \"dpapi:QUJDREVGR0hJSktMTU5PUFFSU1RVVg==\"") == "\"ApiKey\": \"…\"", "加密存放的 dpapi 值、键值写法");
        Check(Log.Redact("请求 https://api.example.com/v1?key=AIzaSyA1234567890abcdef 失败") == "请求 https://api.example.com/v1?key=… 失败", "网址里的 key=");
        Check(Log.Redact("password=hunter22 secret: abcdef12") == "password=… secret: …", "password=、secret: 这种");
        foreach (string plain in new[] { "用量：输入 1234 token，输出 56 token", "max_tokens=8192，思考档位 high", "sk-1 太短", "心气 30，开口欲 53", "迁移报告-20261215-121823.txt" })
            Check(Log.Redact(plain) == plain, "正常日志不动：" + plain);
        Check(Log.Redact(null) == "" && Log.Redact("") == "", "空的照样空");

        // 轮转：超过上限就改名 .old，只留一份旧的
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lolis_log_" + Guid.NewGuid().ToString("N").Substring(0, 6));
        System.IO.Directory.CreateDirectory(dir);
        string log = System.IO.Path.Combine(dir, "log.txt"), old = System.IO.Path.Combine(dir, "log.old.txt");
        System.IO.File.WriteAllText(log, new string('a', 100));
        Log.Roll(log, 200);
        Check(System.IO.File.Exists(log) && !System.IO.File.Exists(old), "没到上限不动");
        System.IO.File.WriteAllText(log, new string('b', 300));
        Log.Roll(log, 200);
        Check(!System.IO.File.Exists(log) && System.IO.File.ReadAllText(old).StartsWith("bbb"), "超过上限：改名成 log.old.txt，下一行写进新文件");
        System.IO.File.WriteAllText(log, new string('c', 300));
        Log.Roll(log, 200);
        Check(System.IO.File.ReadAllText(old).StartsWith("ccc"), "旧的只留一份（上一份 .old 被换掉）");
        try { System.IO.Directory.Delete(dir, true); } catch { }
    }
}
