namespace HexoBlogManager.Models;

/// <summary>主题功能的分组，只影响界面排列与标题。</summary>
public enum ThemeFeatureGroup
{
    /// <summary>阅读体验：目录、字数、相关推荐、版权等。</summary>
    Reading,

    /// <summary>外观与动效：深色模式、加载动画、封面、404。</summary>
    Visual,

    /// <summary>侧栏卡片。</summary>
    Aside,

    /// <summary>评论与页面互动。</summary>
    Interaction,

    /// <summary>性能与加速。</summary>
    Performance,

    /// <summary>扩展集成：搜索、公式、图表、统计、广告。</summary>
    Extension,

    /// <summary>搜索引擎优化。</summary>
    Seo
}

/// <summary>功能的取值形态。</summary>
public enum ThemeFeatureKind
{
    /// <summary>布尔开关，写入 true / false。</summary>
    Switch,

    /// <summary>枚举选择，写入具体字符串；空字符串表示「不使用」。</summary>
    Choice
}

/// <summary>枚举型功能的一个候选项。<paramref name="Value"/> 是写进 YAML 的原值。</summary>
public sealed record ThemeChoice(string Value, string Label);

/// <summary>
/// 一项 Butterfly 主题功能的定义。
///
/// 全部字段都对应 <c>_config.butterfly.yml</c> 里真实存在的键，
/// 不凭空发明配置项——写进去的键如果主题不认，只会静默失效，比报错更难查。
/// </summary>
public sealed class ThemeFeatureDefinition
{
    /// <summary>唯一标识，直接用 YAML 路径，保证「一个键只有一条定义」。</summary>
    public required string Id { get; init; }

    /// <summary>界面上的中文名。</summary>
    public required string Name { get; init; }

    public required ThemeFeatureGroup Group { get; init; }

    /// <summary>一句话说明这项功能在页面上呈现什么。</summary>
    public required string Description { get; init; }

    /// <summary>配置文件里的点路径，例如 <c>aside.card_author.enable</c>。</summary>
    public required string YamlPath { get; init; }

    public ThemeFeatureKind Kind { get; init; } = ThemeFeatureKind.Switch;

    /// <summary>
    /// 配置文件里读不到这个键时使用的值。
    /// 取主题默认值，避免用户没配置过就被显示成「关闭」。
    /// </summary>
    public string DefaultValue { get; init; } = "true";

    /// <summary>枚举型的候选项，第一项通常是「不使用」。</summary>
    public IReadOnlyList<ThemeChoice> Choices { get; init; } = Array.Empty<ThemeChoice>();

    /// <summary>关闭后在页面上的实际影响。</summary>
    public string ImpactWhenOff { get; init; } = string.Empty;

    /// <summary>父功能 Id。父项关闭时本项不可单独开启。</summary>
    public string DependsOn { get; init; } = string.Empty;

    /// <summary>额外提示，例如「还需要在 giscus 段填写仓库信息」。</summary>
    public string Hint { get; init; } = string.Empty;

    /// <summary>分组中文名。</summary>
    public static string GroupName(ThemeFeatureGroup group) => group switch
    {
        ThemeFeatureGroup.Reading => "阅读体验",
        ThemeFeatureGroup.Visual => "外观与动效",
        ThemeFeatureGroup.Aside => "侧栏卡片",
        ThemeFeatureGroup.Interaction => "评论与互动",
        ThemeFeatureGroup.Performance => "性能与加速",
        ThemeFeatureGroup.Extension => "扩展集成",
        ThemeFeatureGroup.Seo => "搜索引擎优化",
        _ => "其他"
    };

    /// <summary>分组排序权重。</summary>
    public static int GroupOrder(ThemeFeatureGroup group) => group switch
    {
        ThemeFeatureGroup.Reading => 0,
        ThemeFeatureGroup.Visual => 1,
        ThemeFeatureGroup.Aside => 2,
        ThemeFeatureGroup.Interaction => 3,
        ThemeFeatureGroup.Performance => 4,
        ThemeFeatureGroup.Extension => 5,
        ThemeFeatureGroup.Seo => 6,
        _ => 9
    };
}
