using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using LolisChat.Core;
using LolisChat.Features.Abilities;

namespace LolisChat.Plugin
{
    /// <summary>模型档案、备用线路、隐私防护。</summary>
    public partial class LolisChatPlugin
    {
        internal static string ModelsPath => DataFile("models.json");

        /// <summary>模型档案（每次现读 models.json）。</summary>
        internal ModelProfiles Models() => ModelProfiles.Load(ModelsPath, Config);

        /// <summary>线路看护：主线路连不上时改走备用。</summary>
        internal LineGuard Line { get; private set; }
        /// <summary>看着模型有没有老是写不完。</summary>
        internal AnswerWatch Answers { get; private set; }
        /// <summary>断线这件事已经当面告诉他了（报错气泡里写了），线路模块不用再冒一句。</summary>
        internal Action LineTold { get; set; }

        private static bool Usable(ModelProfile p) => p != null && !string.IsNullOrWhiteSpace(p.BaseUrl) && !string.IsNullOrWhiteSpace(p.ApiKey) && !string.IsNullOrWhiteSpace(p.Model);

        private LolisConfig BackupFor(LolisConfig main)
        {
            string name = main.BackupProfile;
            if (string.IsNullOrWhiteSpace(name) || name == main.Profile) return null;
            var p = Models().Find(name);
            return Usable(p) ? main.With(p) : null;
        }

        /// <summary>设备用线路（档案名；"" = 不用）。</summary>
        internal void SetBackup(string name)
        {
            if (!string.IsNullOrEmpty(name))
            {
                var models = Models();
                models.EnsureWritable();
                if (models.Find(name) == null) throw new IOException("档案已不存在，请重新选择备用线路");
            }
            JsonFile.Patch(ConfigPath, new Dictionary<string, object> { ["BackupProfile"] = name ?? "" });
            ReloadConfig();
            Log.Write("备用线路：" + (string.IsNullOrEmpty(name) ? "不用" : "「" + name + "」"));
        }

        /// <summary>切到某份档案：接口地址、密钥、模型、thinking 参数写进 config.json，下一轮就用它。</summary>
        internal bool ApplyProfile(string name)
        {
            var models = Models();
            models.EnsureWritable();
            var p = models.Find(name);
            if (p == null) return false;
            // 先写真正生效的 config.json（写不进去就抛出去，什么都没变）；档案表里的「当前」只是个记号，读的时候以 config.json 为准
            JsonFile.Patch(ConfigPath, ModelProfiles.ConfigPatch(p));
            ReloadConfig();
            Line?.Reset();
            try { models.SaveChange(ModelsPath, next => next.Current = p.Name); }
            catch (Exception ex) { Log.Write($"模型档案：已经切到「{p.Name}」，档案表里的「当前」没记上（读的时候按 config.json 算）：" + ex.Message); }
            Log.Write($"模型档案：切到「{p.Name}」（{p.Model}）");
            return true;
        }

        /// <summary>隐私防护（按实际发送的接口决定是否脱敏）。</summary>
        internal PrivacyGuard Privacy { get; private set; }
    }
}
