#nullable enable
using System;

namespace LolisChat.Kernel.Settings
{
    /// <summary>一项设置放在哪一层：主项一直看得见；细调收在卡片的「细调」里；实验室默认不显示。</summary>
    public enum SettingLevel
    {
        Main,
        Tune,
        Lab,
    }

    /// <summary>文字类设置的写法要求（设置页按它检查，写错了不存）。</summary>
    public enum SettingFormat
    {
        None,
        /// <summary>时刻：23:00、7:30。</summary>
        Time,
        /// <summary>时刻，或者留空。</summary>
        OptionalTime,
        /// <summary>列表的首尾空格也参与匹配，只忽略整行空白。</summary>
        VerbatimLines,
    }

    /// <summary>
    /// 标在配置类上：这个类是设置文件里的哪一节、在设置页的哪一页哪张卡。
    /// <code>[SettingsSection("quests", "我们之间", "小委托", Summary = "她会向你颁布小事……")]</code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SettingsSectionAttribute : Attribute
    {
        public SettingsSectionAttribute(string key, string page, string card)
        {
            Key = key;
            Page = page;
            Card = card;
        }

        /// <summary>settings.json 里这一节的键名（小写英文）。</summary>
        public string Key { get; }
        /// <summary>设置页的页名（「陪伴」「她的生活」……）。</summary>
        public string Page { get; }
        /// <summary>卡片标题。</summary>
        public string Card { get; }
        /// <summary>卡片下面那一句说明：打开它会怎样。</summary>
        public string? Summary { get; set; }
        /// <summary>卡片在页里的顺序（小的在前；想插在两节之间就写 1.5）。</summary>
        public double Order { get; set; }
    }

    /// <summary>
    /// 标在属性上：这是一项设置。默认值就是属性的初始值。
    /// <code>[Setting("两次随口一句的最短间隔", Unit = "分钟", Level = SettingLevel.Tune, Min = 15, Max = 1440)]</code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = false)]
    public sealed class SettingAttribute : Attribute
    {
        public SettingAttribute(string label) { Label = label; }

        public string Label { get; }
        /// <summary>一句话说明（显示在旁边或悬停提示里）。</summary>
        public string? Hint { get; set; }
        public SettingLevel Level { get; set; } = SettingLevel.Main;
        /// <summary>单位（「分钟」「秒」「%」）。</summary>
        public string? Unit { get; set; }
        /// <summary>数值下限；不设为 NaN。</summary>
        public double Min { get; set; } = double.NaN;
        /// <summary>数值上限；不设为 NaN。</summary>
        public double Max { get; set; } = double.NaN;
        /// <summary>下拉选项：「值=显示|值=显示」，例如 "none=不产出|api=模型画"。</summary>
        public string? Options { get; set; }
        /// <summary>每个选项一句说明（按 Options 的顺序，| 分开）：选着哪个，名字下面就写哪一句。</summary>
        public string? Notes { get; set; }
        /// <summary>多行文本、列表的行数。</summary>
        public int Rows { get; set; }
        /// <summary>搜索时的别名（空格分开）。</summary>
        public string? Keywords { get; set; }
        /// <summary>打开会花钱（界面上标 ¥）。</summary>
        public bool Costs { get; set; }
        /// <summary>同一张卡里的顺序（小的在前；不写按声明顺序）。负数的放在最上面：总开关关着、整张卡用不上时它也不变淡。</summary>
        public int Order { get; set; }
        /// <summary>单独放到同一页的另一张卡上（不写 = 跟所在的节或组同一张）。</summary>
        public string? Card { get; set; }
        /// <summary>这张卡的总开关：放在卡片标题右边，关着时卡里别的项变淡。一张卡最多一个。</summary>
        public bool Switch { get; set; }
        /// <summary>文字的写法要求（时刻……）。</summary>
        public SettingFormat Format { get; set; }
    }

    /// <summary>
    /// 标在属性上：这是一组嵌套的设置（属性本身是个对象），里面的设置照常展开，键名前面加上这个属性名。
    /// 写了 Card 的话，这一组放到同一页的另一张卡上（一个配置类可以分成几张卡，比如「主动搭话」和「心气」）。
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, Inherited = false)]
    public sealed class SettingGroupAttribute : Attribute
    {
        /// <summary>这一组放在哪张卡上；不写 = 跟上一级同一张。</summary>
        public string? Card { get; set; }
        /// <summary>那张卡下面的一句说明。</summary>
        public string? Summary { get; set; }
    }

    /// <summary>
    /// 标在配置类上：给某张卡写一句说明（属性用 Card 单独放到另一张卡上时，那张卡的说明写在这里）。
    /// <code>[SettingCard("聊天记录", Summary = "聊天记录窗口里显示什么。")]</code>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class SettingCardAttribute : Attribute
    {
        public SettingCardAttribute(string card) { Card = card; }
        public string Card { get; }
        public string? Summary { get; set; }
        /// <summary>这张卡放到别的页上（不写 = 跟这一节同一页）。比如画画的「绘画接口」放在「连接与花费」。</summary>
        public string? Page { get; set; }
        /// <summary>这张卡在页里的顺序，和各节的 Order 比（不写 = 紧跟着这一节）。想插在两节之间就写 2.5。</summary>
        public double Order { get; set; } = double.NaN;
        /// <summary>平时折起来，只留标题那一行，点开才看得见里面（一页上好几张长卡时用）。</summary>
        public bool Fold { get; set; }
        /// <summary>这张卡什么时候才用得上：同一节里的「键=值」，比如 "talk=Both"。对不上时整张卡变淡、拨不动，说明换成 <see cref="Otherwise"/>。</summary>
        public string? When { get; set; }
        /// <summary>用不上时那一句为什么。</summary>
        public string? Otherwise { get; set; }
    }

    /// <summary>
    /// 标在配置类上：一根档位滑条，一次改好几项。
    /// <code>[SettingPreset("委托频率", "很少|少|适中|多|很多", "quickMinGapMinutes=360,240,180,120,60; quickChancePerHour=0.2,0.3,0.35,0.5,0.7")]</code>
    /// 每项后面的数依次对应每一档；中间那档通常等于代码默认值。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class SettingPresetAttribute : Attribute
    {
        public SettingPresetAttribute(string label, string levels, string values)
        {
            Label = label;
            Levels = levels;
            Values = values;
        }

        public string Label { get; }
        public string Levels { get; }
        public string Values { get; }
        public string? Hint { get; set; }
        public int Order { get; set; }
        /// <summary>滑条放在哪张卡上；不写 = 这一节的卡。</summary>
        public string? Card { get; set; }
    }
}
