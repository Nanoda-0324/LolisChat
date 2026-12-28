using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LolisChat.Core;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 设置页用到的所有节：插件里每个标了 [SettingsSection] 的配置类都自动算进来（settings.json 里的节），
    /// config.json 那一节走 <see cref="ConfigFileSource"/>。加一个新功能的设置，写好配置类和说明就会出现在设置页上，不用来这里登记。
    /// </summary>
    internal sealed class SettingsSources
    {
        private readonly Dictionary<string, ISettingsSource> _byKey = new Dictionary<string, ISettingsSource>(StringComparer.OrdinalIgnoreCase);

        public SettingsSources(LolisChatPlugin host)
        {
            var types = typeof(SettingsSources).Assembly.GetTypes()
                .Where(t => t.GetCustomAttribute<SettingsSectionAttribute>() != null && !t.IsAbstract)
                .OrderBy(t => t.FullName, StringComparer.Ordinal);
            foreach (var t in types)
            {
                try
                {
                    var src = t == typeof(LolisConfig)
                        ? new ConfigFileSource(host, LolisChatPlugin.DataFile("config.json"))
                        : host.Settings.Store.Section(t);
                    _byKey[src.Descriptor.Key] = src;
                }
                catch (Exception ex) { Log.Write($"设置页：{t.Name} 的设置读不出来，先不显示：{ex.Message}"); }
            }
            Layout = SettingsLayout.Build(_byKey.Values.Select(s => s.Descriptor), SettingsBlocks.Declarations);
        }

        public IEnumerable<ISettingsSource> All => _byKey.Values;

        public SettingsLayout Layout { get; }

        public ISettingsSource For(SectionDescriptor section) => _byKey[section.Key];

        public ISettingsSource For(string key) => _byKey.TryGetValue(key, out var s) ? s : null;
    }
}
