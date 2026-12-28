using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Kernel.Settings;
using LolisChat.Kernel;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页眼里的 config.json（对话线路、对话参数）：和 settings.json 里的节一样一项一项改、能撤销。
    /// 键名是属性名原样（MaxTokens），写完让插件重读一遍配置（下一轮就用新的）。
    /// 文件里别的键（接口地址、加密的密钥……）原样保留。
    /// </summary>
    internal sealed class ConfigFileSource : ISettingsSource
    {
        private readonly object _sync;
        private readonly LolisChatPlugin _host;
        private readonly string _path;
        private readonly Dictionary<string, long> _writes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        public ConfigFileSource(LolisChatPlugin host, string path)
        {
            _host = host;
            _path = path;
            _sync = AtomicFile.LockOf(path);   // 和切线路的 JsonFile.Patch 共用同一把锁
            Descriptor = SettingsCatalog.Describe<LolisConfig>();
        }

        public SectionDescriptor Descriptor { get; }

        public event Action Changed;

        /// <summary>当前值：从文件读（他可能刚手改过），档位写错、空着的按「关」显示。</summary>
        public object Current
        {
            get
            {
                LolisConfig c;
                try { c = LolisConfig.LoadOrCreate(_path); }
                catch { c = _host.Config ?? new LolisConfig(); }
                LolisConfig.Normalize(c);
                return c;
            }
        }

        /// <summary>默认值也规整一遍（和当前值同一个写法，不然会被当成改过）。</summary>
        public object Defaults
        {
            get
            {
                var c = new LolisConfig();
                LolisConfig.Normalize(c);
                return c;
            }
        }

        public JsonNode Written(string path)
        {
            var d = Descriptor.Find(path);
            string key = d?.PropertyPath ?? path;
            lock (_sync) return Find(Read(), key)?.DeepClone();
        }

        public long Writes(string path) { lock (_sync) return _writes.GetValueOrDefault(path); }

        public void Write(IReadOnlyDictionary<string, JsonNode> values)
        {
            lock (_sync)
            {
                var root = Read();
                foreach (var kv in values)
                {
                    string key = Descriptor.Find(kv.Key)?.PropertyPath ?? kv.Key;
                    // 同名不同大小写的旧键先去掉（读的时候区分大小写，留着会读错）
                    foreach (var twin in root.Select(x => x.Key).Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList()) root.Remove(twin);
                    if (kv.Value != null) root[key] = kv.Value.DeepClone();
                }
                AtomicFile.Write(_path, root.ToJsonString(JsonOptions.Data));
                foreach (string path in values.Keys) _writes[path] = _writes.GetValueOrDefault(path) + 1;
            }
            _host.ReloadConfig();
            Log.Write("设置：config.json 改了 " + string.Join("、", values.Select(kv => kv.Key + (kv.Value == null ? "（恢复默认）" : "=" + Brief(kv.Value)))));
            Changed?.Invoke();
        }

        private JsonObject Read()
        {
            try { return JsonFile.Read(_path); }
            catch (Exception ex) { Log.Write("设置：config.json 读不懂：" + ex.Message); throw; }
        }

        private static JsonNode Find(JsonObject root, string key) =>
            root.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

        private static string Brief(JsonNode n)
        {
            string s = n.ToJsonString();
            return s.Length > 40 ? s.Substring(0, 40) + "…" : s;
        }
    }
}
