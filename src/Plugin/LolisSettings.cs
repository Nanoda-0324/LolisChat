using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using LolisChat.Core;
using LolisChat.Features.Abilities;
using LolisChat.Features.Bond;
using LolisChat.Features.Companion;
using LolisChat.Features.Dialogue;
using LolisChat.Features.Expression;
using LolisChat.Features.Life;
using LolisChat.Features.Memory;
using LolisChat.Features.Calendar;
using LolisChat.Features.Play;
using LolisChat.Features.Senses;
using LolisChat.Kernel;
using LolisChat.Kernel.Budget;
using LolisChat.Kernel.Settings;

namespace LolisChat.Plugin
{
    /// <summary>
    /// 各功能的设置：都在数据目录的 settings.json 里，一个功能一节（内核的 SettingsStore：改了 2 秒内生效，文件坏了沿用上一份）。
    /// 第一次启动这一版时，把原来一个功能一个的旧配置文件（proactive.json……）整份收进对应的节，旧文件改名 .imported 留着
    /// （迁移收尾时收进备份区）；记忆预算从 config.json 里那一段收进「memory」节。
    /// 读出来以后照旧过一遍各配置类的 Normalize（越界的拉回来、空的补上）。
    /// config.json（模型和线路）不在这里：它每轮对话开始时重读（LolisChatPlugin.ReloadConfig）。
    /// </summary>
    internal sealed class LolisSettings
    {
        public Setting<ProactiveConfig> Proactive { get; }
        public Setting<NightSleepConfig> Night { get; }
        public Setting<BubbleConfig> Bubble { get; }
        public Setting<SelfCareConfig> SelfCare { get; }
        public Setting<SensesConfig> Senses { get; }
        public Setting<PrivacyConfig> Privacy { get; }
        public Setting<VisionConfig> Vision { get; }
        public Setting<SearchConfig> Search { get; }
        public Setting<ConfirmConfig> Confirm { get; }
        public Setting<PaintConfig> Paint { get; }
        public Setting<WorkSettleConfig> WorkSettle { get; }
        public Setting<QuestConfig> Quests { get; }
        public Setting<OutputsConfig> Outputs { get; }
        public Setting<SlashConfig> Slash { get; }
        public Setting<FeedbackConfig> Feedback { get; }
        public Setting<MemoryBudget> Memory { get; }
        public Setting<PlanConfig> Plan { get; }
        public Setting<TimetableConfig> Timetable { get; }
        public Setting<MorningConfig> Morning { get; }
        public Setting<DreamConfig> Dream { get; }
        public Setting<TravelConfig> Travel { get; }
        public Setting<RecapConfig> Recap { get; }
        public Setting<GrowthConfig> Growth { get; }
        public Setting<LolisChat.Features.Memory.KnowledgeConfig> Knowledge { get; }
        public Setting<LolisChat.Features.Companion.MomentsConfig> Moments { get; }
        public Setting<NeedsConfig> Needs { get; }
        public Setting<LolisChat.Features.Senses.WeatherConfig> Weather { get; }
        public Setting<LolisChat.Features.Companion.FocusConfig> Focus { get; }
        public Setting<LolisChat.Features.Companion.BodyConfig> Body { get; }
        public Setting<TalkConfig> Merge { get; }
        public Setting<ErrandConfig> Errand { get; }
        public Setting<LolisChat.Features.Companion.CodemateConfig> Codemate { get; }
        public Setting<PlayConfig> Play { get; }
        public Setting<SpecialDaysConfig> Days { get; }
        public Setting<WishlistConfig> Wishlist { get; }
        public Setting<BookshelfConfig> Bookshelf { get; }
        public Setting<NetworkConfig> Network { get; }
        public Setting<AddressConfig> Address { get; }
        public Setting<HoursSettings> Hours { get; }
        public SettingsStore Store { get; }
        private readonly List<string> _legacySections = new List<string>();
        private readonly HashSet<string> _left = new HashSet<string>();   // 旧配置文件在、却没收进来的节

        /// <summary>这一节是不是他真的设的：设置文件读得全，早先的配置文件也收进来了。是假时手上的多半是默认值，别拿它当他的意思去认事。</summary>
        internal bool Sure(string section) => Store.Sure && !_left.Contains(section);

        public LolisSettings(string dir, SettingsStore store)
        {
            Store = store;
            Setting<T> Open<T>(string file, Action<T> normalize = null, Func<T> fresh = null) where T : class, new()
            {
                var section = store.Section<T>();
                _legacySections.Add(section.Key);
                Import(dir, file, section.Key, fresh);
                return new Setting<T>(store, section, normalize);
            }
            Proactive = Open<ProactiveConfig>("proactive.json", ProactiveConfig.Normalize);
            Night = Open<NightSleepConfig>("night_sleep.json", NightSleepConfig.Normalize);
            Bubble = Open<BubbleConfig>("bubble.json", BubbleConfig.Normalize);
            SelfCare = Open<SelfCareConfig>("selfcare.json", SelfCareConfig.Normalize);
            Senses = Open<SensesConfig>("senses.json");
            Privacy = Open<PrivacyConfig>("privacy.json");
            Vision = Open<VisionConfig>("vision.json", VisionConfig.Normalize);
            ImportTavily();
            Search = new Setting<SearchConfig>(store, store.Section<SearchConfig>(), SearchConfig.Normalize);
            Confirm = Open<ConfirmConfig>("confirm.json", ConfirmConfig.Normalize);
            Paint = Open<PaintConfig>("paint.json");
            FoldPaintSwitch();
            WorkSettle = Open<WorkSettleConfig>("work_settle.json");
            Quests = Open<QuestConfig>("quests.json");
            Outputs = Open<OutputsConfig>("outputs.json");
            Slash = Open<SlashConfig>("slash.json", SlashConfig.Normalize, SlashConfig.Default);
            Feedback = Open<FeedbackConfig>("feedback.json");
            Plan = new Setting<PlanConfig>(store, store.Section<PlanConfig>(), null);
            Timetable = new Setting<TimetableConfig>(store, store.Section<TimetableConfig>(), null);
            Morning = new Setting<MorningConfig>(store, store.Section<MorningConfig>(), null);
            Dream = new Setting<DreamConfig>(store, store.Section<DreamConfig>(), null);
            Travel = new Setting<TravelConfig>(store, store.Section<TravelConfig>(), null);
            Recap = new Setting<RecapConfig>(store, store.Section<RecapConfig>(), null);
            Growth = new Setting<GrowthConfig>(store, store.Section<GrowthConfig>(), null);
            Knowledge = new Setting<LolisChat.Features.Memory.KnowledgeConfig>(store, store.Section<LolisChat.Features.Memory.KnowledgeConfig>(), null);
            Moments = new Setting<LolisChat.Features.Companion.MomentsConfig>(store, store.Section<LolisChat.Features.Companion.MomentsConfig>(), null);
            Needs = new Setting<NeedsConfig>(store, store.Section<NeedsConfig>(), null);
            Weather = new Setting<LolisChat.Features.Senses.WeatherConfig>(store, store.Section<LolisChat.Features.Senses.WeatherConfig>(), null);
            Focus = new Setting<LolisChat.Features.Companion.FocusConfig>(store, store.Section<LolisChat.Features.Companion.FocusConfig>(), null);
            Body = new Setting<LolisChat.Features.Companion.BodyConfig>(store, store.Section<LolisChat.Features.Companion.BodyConfig>(), LolisChat.Features.Companion.BodyConfig.Normalize);
            Merge = new Setting<TalkConfig>(store, store.Section<TalkConfig>(), null);
            Errand = new Setting<ErrandConfig>(store, store.Section<ErrandConfig>(), ErrandConfig.Normalize);
            Codemate = new Setting<LolisChat.Features.Companion.CodemateConfig>(store, store.Section<LolisChat.Features.Companion.CodemateConfig>(), LolisChat.Features.Companion.CodemateConfig.Normalize);
            Play = new Setting<PlayConfig>(store, store.Section<PlayConfig>(), null);
            Days = new Setting<SpecialDaysConfig>(store, store.Section<SpecialDaysConfig>(), null);
            Memory = new Setting<MemoryBudget>(store, store.Section<MemoryBudget>(), null);
            ImportMemoryBudget(dir);
            // 心愿单、小书架的开关以前放在 senses 节：挪进各自的节（只挪一次，旧键删掉）
            MoveKeys("senses", "wishlist", ("wishlist", "enabled"));
            MoveKeys("senses", "bookshelf", ("bookshelf", "enabled"), ("bookshelfDir", "dir"));
            Wishlist = new Setting<WishlistConfig>(store, store.Section<WishlistConfig>(), null);
            Bookshelf = new Setting<BookshelfConfig>(store, store.Section<BookshelfConfig>(), null);
            Network = new Setting<NetworkConfig>(store, store.Section<NetworkConfig>(), null);
            NetProxy.Config = () => Network.Value;   // 所有出网请求的代理按这一节现查现用
            MoveQuietHours();
            Hours = new Setting<HoursSettings>(store, store.Section<HoursSettings>(), HoursSettings.Normalize);
            Address = new Setting<AddressConfig>(store, store.Section<AddressConfig>(), null);
            Who.Pronoun = () => Address.Value.Pronoun;   // 提示词里怎么称呼他，见 Who
        }

        /// <summary>
        /// 把一节里的几个键挪到另一节（设置换了归属时用）：新的那一节还没有才挪；挪完（或新节本来就有）把旧键删掉。
        /// 旧节里没写过这些键（一直是默认值）就什么都不做。
        /// </summary>
        private void MoveKeys(string from, string to, params (string oldKey, string newKey)[] keys)
        {
            try
            {
                var moved = Store.MoveKeys(from, to, keys);
                if (moved.Count > 0) Log.Write($"设置：「{from}」里的 {string.Join("、", moved)} 挪到「{to}」节");
            }
            catch (Exception ex) { Log.Write($"设置：「{from}」→「{to}」没挪成（{ex.Message}），先用默认值"); }
        }

        /// <summary>
        /// 安静时段以前是陪伴那一节的三项（开关、从几点、到几点），现在是分时段设置里的一份档案：他改过的照搬过去（只搬一次，旧键删掉）。
        /// 上次没搬成、他又动过别的档案时，那份还是预设的样子就照旧键补上；他自己改过的听新的。
        /// </summary>
        private void MoveQuietHours()
        {
            const string from = "companion", to = "hours", list = "profiles";
            try
            {
                var old = Store.ReadSection(from);
                JsonNode Old(string key) => old.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
                var keys = new[] { "quietEnabled", "quietFrom", "quietTo" }.Where(k => old.Any(kv => string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase))).ToList();
                if (keys.Count == 0) return;
                // 文件坏了：手上的是备份，不趁这时把它重写了。旧键还在，等文件好了再搬
                if (!Store.Sure) { Log.Write("设置：settings.json 读不懂，安静时段等下次启动再挪"); return; }
                var parts = new List<(string, IReadOnlyDictionary<string, JsonNode>)> { (from, keys.ToDictionary(k => k, _ => (JsonNode)null)) };
                // 照以前读这三项的办法认：时刻先夹在 0 到 23 再取整，写成字符串的也认；开关也认数字和「False」
                int Hour(string key, int usual) => double.TryParse(Old(key)?.ToString(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out double h) && double.IsFinite(h)
                    ? (int)Math.Round(Math.Clamp(h, 0, 23)) : usual;
                var enabled = Old("quietEnabled");
                bool on = enabled?.GetValueKind() == JsonValueKind.Number ? enabled.GetValue<double>() != 0
                    : !bool.TryParse(enabled?.ToString(), out bool flag) || flag;
                int start = Hour("quietFrom", 23), end = Hour("quietTo", 8);
                var hours = Store.ReadSection(to).Deserialize<HoursSettings>(KernelJson.Settings) ?? new HoursSettings();
                HoursSettings.Normalize(hours);
                var quiet = hours.Find(HourProfile.QuietId);
                bool Usual() => quiet.Enabled && quiet.Same(HourProfile.QuietHours());
                bool moved = Usual();
                if (moved)
                {
                    quiet.Enabled = on && start != end;   // 起止一样：以前就等于没开
                    if (start != end) quiet.Spans = new List<HourSpan> { new HourSpan { Days = HourDays.Daily, From = HourSpan.Word(start * 60), To = HourSpan.Word(end * 60) } };
                    moved = !Usual();   // 和预设一样就不用写
                }
                if (moved) parts.Add((to, new Dictionary<string, JsonNode> { [list] = JsonSerializer.SerializeToNode(hours.Profiles, KernelJson.Settings) }));
                Store.PatchSections(parts);
                Log.Write("设置：安静时段挪到「分时段设置」" + (moved ? $"（{(quiet.Enabled ? quiet.When() : "关")}）" : ""));
            }
            catch (Exception ex) { Log.Write($"设置：安静时段没挪成（{ex.Message}），先用默认的 23 点到 8 点"); }
        }

        /// <summary>学画画早先另有总开关，现在并进「她的画」：关着的就是不产出（只并一次，旧键删掉）。</summary>
        private void FoldPaintSwitch()
        {
            if (!Store.ReadSection("paint").TryGetPropertyValue("enabled", out var on)) return;
            var gone = new Dictionary<string, JsonNode> { ["enabled"] = null };
            if (on?.ToString() == "false") gone["source"] = null;
            try { Store.PatchSection("paint", gone); }
            catch (Exception ex) { Log.Write("设置：学画画的旧开关没并成 " + ex.Message); }
        }

        // 新装不主动补空节。只有明确恢复默认或整份导入，才阻止残留文件在下次启动重新生效。
        private JsonObject Defaults()
        {
            var defaults = new JsonObject
            {
                ["search"] = new JsonObject(),
                ["memory"] = new JsonObject(),
                ["slash"] = JsonSerializer.SerializeToNode(SlashConfig.Default(), KernelJson.Settings),
            };
            foreach (string key in _legacySections) defaults[key] ??= new JsonObject();
            return defaults;
        }

        /// <summary>导入、恢复默认前留底。同一秒或时钟回拨撞名时另存，不替换原备份。</summary>
        internal static string KeepBeforeReplace(string stem, JsonObject envelope)
        {
            string path = stem + ".json";
            AtomicFile.Swap(path, System.Text.Encoding.UTF8.GetBytes(envelope.ToJsonString(KernelJson.Settings)), tmp =>
            {
                for (int n = 2; ; n++)
                {
                    try { File.Move(tmp, path); break; }
                    catch (IOException) when (File.Exists(path) && n <= 1000) { path = $"{stem}-{n}.json"; }
                }
            });
            return path;
        }

        internal void ReplaceSettings(JsonObject root)
        {
            var next = Defaults();
            if (root != null)
                foreach (var section in root) next[section.Key] = section.Value?.DeepClone();
            Store.ReplaceAll(next);
            FoldPaintSwitch();
            MoveQuietHours();   // 导入的可能是旧版导出的
        }

        private static readonly JsonDocumentOptions Lenient = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        /// <summary>
        /// 旧配置文件 → settings.json 里的一节（这一节还没有时）。收进来以后旧文件改名 .imported。
        /// 旧文件也没有、又给了 fresh：把 fresh 写进去（比如斜杠指令默认那几条）。收不进来就先用默认值，旧文件不动，下次启动再试。
        /// </summary>
        private void Import<T>(string dir, string file, string key, Func<T> fresh) where T : class
        {
            if (Store.Has(key)) return;
            string path = Path.Combine(dir, file);
            try
            {
                if (File.Exists(path))
                {
                    _left.Add(key);
                    if (JsonNode.Parse(File.ReadAllText(path), documentOptions: Lenient) is not JsonObject node || !Store.ImportSection(key, node)) return;
                    _left.Remove(key);
                    File.Move(path, path + ".imported", overwrite: true);
                    Log.Write($"设置：{file} 收进 settings.json 的「{key}」，旧文件改名 {file}.imported");
                    return;
                }
                if (fresh != null && JsonSerializer.SerializeToNode(fresh(), KernelJson.Settings) is JsonObject init) Store.ImportSection(key, init);
            }
            catch (Exception ex) { Log.Write($"设置：{file} 没收进来（{ex.Message}），「{key}」先用默认值，旧文件留着"); }
        }

        /// <summary>
        /// 联网搜索以前只认 tavily.key（填了就用 Tavily）；2.0 有了「搜索服务」这一节，默认是免费的网页搜索。
        /// 这一节还没有、tavily.key 又在的：写上「Tavily」，照旧用他填的那份密钥。
        /// </summary>
        private void ImportTavily()
        {
            const string key = "search";
            if (Store.Has(key)) return;
            try
            {
                if (!File.Exists(LolisChatPlugin.DataFile("tavily.key"))) return;
                _left.Add(key);
                if (!Store.ImportSection(key, new JsonObject { ["provider"] = SearchProviders.Tavily })) return;
                _left.Remove(key);
                Log.Write("设置：有 tavily.key，「搜索服务」设成 Tavily");
            }
            catch (Exception ex) { Log.Write("设置：搜索服务没接上 tavily.key（" + ex.Message + "），先用网页搜索"); }
        }

        /// <summary>记忆预算原来在 config.json 的 MemoryBudget（大写开头的键）：收进「memory」节（键名改成驼峰）。config.json 不动。</summary>
        private void ImportMemoryBudget(string dir)
        {
            const string key = "memory";
            if (Store.Has(key)) return;
            try
            {
                string path = LolisChatPlugin.DataFile("config.json");
                if (!File.Exists(path) || JsonNode.Parse(File.ReadAllText(path), documentOptions: Lenient) is not JsonObject root) return;
                var mb = root.FirstOrDefault(kv => string.Equals(kv.Key, "MemoryBudget", StringComparison.OrdinalIgnoreCase)).Value as JsonObject;
                if (mb != null && Store.ImportSection(key, mb, camelCaseKeys: true)) Log.Write("设置：config.json 里的记忆预算收进 settings.json 的「memory」");
            }
            catch (Exception ex) { Log.Write("设置：记忆预算没收进来（" + ex.Message + "），先用默认值"); }
        }
    }

    /// <summary>
    /// 一个功能的设置（settings.json 里的一节）。Value 是当前值（读出来先 Normalize 一遍；别直接改它的属性）；
    /// Changed 给（旧值，新值），在改动的那个线程上触发。改设置用 Update（写了设置说明的键）或 Patch（没写说明的，比如斜杠指令列表）。
    /// </summary>
    internal sealed class Setting<T> where T : class, new()
    {
        private readonly object _sync = new object();
        private readonly SettingsStore _store;
        private readonly Action<T> _normalize;
        private T _normalized;   // 已经 Normalize 过的那份
        private T _last;         // 上一次通知时的那份（Changed 的旧值）

        public Setting(SettingsStore store, SettingsSection<T> section, Action<T> normalize)
        {
            _store = store;
            Section = section;
            _normalize = normalize;
            _last = Value;
            section.Changed += _ =>
            {
                T old, now = Value;
                lock (_sync) { old = _last; _last = now; }
                if (old == null || ReferenceEquals(old, now)) return;
                try { Changed?.Invoke(old, now); }
                catch (Exception ex) { Log.Write($"设置「{section.Key}」更新后处理出错：{ex.Message}"); }
            };
        }

        public SettingsSection<T> Section { get; }
        public string Key => Section.Key;
        public event Action<T, T> Changed;

        public T Value
        {
            get
            {
                var v = Section.Value;
                lock (_sync)
                {
                    if (!ReferenceEquals(v, _normalized)) { _normalize?.Invoke(v); _normalized = v; }
                }
                return v;
            }
        }

        /// <summary>改写了设置说明的键（在副本上改，写回、通知）。</summary>
        public void Update(Action<T> change) => Section.Update(change);

        /// <summary>按路径整段替换一个没写设置说明的键（比如 commands）。</summary>
        public void Patch(string path, object value) =>
            _store.PatchSection(Key, new System.Collections.Generic.Dictionary<string, JsonNode> { [path] = JsonSerializer.SerializeToNode(value, KernelJson.Settings) });
    }
}
