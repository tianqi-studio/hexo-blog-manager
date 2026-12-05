using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// Butterfly 主题功能清单。
///
/// 这里只列「用户真的会想开/关」的项，而不是把 _config.butterfly.yml 里
/// 每一个键都搬上来——那样就成了第二个配置文件编辑器，反而不好用。
///
/// 所有 <c>YamlPath</c> 都对照 Butterfly 5.x 的实际配置键，写错会静默失效。
/// </summary>
public static class ThemeFeatureCatalog
{
    private static ThemeFeatureDefinition Switch(
        string name, ThemeFeatureGroup group, string path, string description,
        bool def = true, string impact = "", string depends = "", string hint = "")
        => new()
        {
            Id = path,
            Name = name,
            Group = group,
            YamlPath = path,
            Description = description,
            Kind = ThemeFeatureKind.Switch,
            DefaultValue = def ? "true" : "false",
            ImpactWhenOff = impact,
            DependsOn = depends,
            Hint = hint
        };

    private static ThemeFeatureDefinition Choice(
        string name, ThemeFeatureGroup group, string path, string description,
        string def, ThemeChoice[] choices, string impact = "", string hint = "")
        => new()
        {
            Id = path,
            Name = name,
            Group = group,
            YamlPath = path,
            Description = description,
            Kind = ThemeFeatureKind.Choice,
            DefaultValue = def,
            Choices = choices,
            ImpactWhenOff = impact,
            Hint = hint
        };

    /// <summary>「不使用」选项：枚举型功能的关闭方式。</summary>
    private static readonly ThemeChoice None = new(string.Empty, "不使用");

    /// <summary>全部功能定义，顺序即界面顺序。</summary>
    public static IReadOnlyList<ThemeFeatureDefinition> All { get; } = new List<ThemeFeatureDefinition>
    {
        // ==================== 阅读体验 ====================
        Switch("文章目录", ThemeFeatureGroup.Reading, "toc.post",
            "在文章右侧（或左上角）显示标题目录，可点击跳转。",
            impact: "文章页不再显示目录。长文读者失去快速定位的能力。"),

        Switch("独立页面目录", ThemeFeatureGroup.Reading, "toc.page",
            "让「关于」「友链」这类独立页面也生成目录。",
            def: false,
            impact: "独立页面不显示目录，只影响这类页面。"),

        Switch("目录自动编号", ThemeFeatureGroup.Reading, "toc.number",
            "目录项前显示 1. / 1.1 这样的层级编号。",
            depends: "toc.post",
            impact: "目录只显示标题文字，没有编号。"),

        Switch("目录默认展开", ThemeFeatureGroup.Reading, "toc.expand",
            "进入文章时目录处于展开状态，否则需要手动点开。",
            depends: "toc.post",
            impact: "目录默认折叠，读者需要点一下才能看到。"),

        Switch("阅读进度百分比", ThemeFeatureGroup.Reading, "toc.scroll_percent",
            "在「回到顶部」按钮上显示当前阅读进度。",
            impact: "回到顶部按钮只显示箭头，没有百分比。"),

        Switch("字数统计", ThemeFeatureGroup.Reading, "wordcount.enable",
            "启用文章字数与阅读时长的计算（总开关）。",
            impact: "下面两项字数相关功能一并失效。"),

        Switch("文章字数", ThemeFeatureGroup.Reading, "wordcount.post_wordcount",
            "在文章信息栏显示本篇字数。",
            depends: "wordcount.enable",
            impact: "文章信息栏不显示字数。"),

        Switch("阅读时长", ThemeFeatureGroup.Reading, "wordcount.min2read",
            "在文章信息栏显示「约 X 分钟读完」。",
            depends: "wordcount.enable",
            impact: "文章信息栏不显示阅读时长。"),

        Switch("相关推荐", ThemeFeatureGroup.Reading, "related_post.enable",
            "文章末尾按标签推荐相关文章。",
            impact: "文章底部不再有「相关推荐」区块。"),

        Switch("文章版权声明", ThemeFeatureGroup.Reading, "post_copyright.enable",
            "文章末尾显示作者、链接与版权说明。",
            impact: "文章末尾不显示版权区块。转载者看不到出处信息。"),

        Switch("代码复制按钮", ThemeFeatureGroup.Reading, "copy.enable",
            "代码块右上角显示复制按钮。",
            impact: "读者只能手动选中复制代码。"),

        Switch("复制带版权", ThemeFeatureGroup.Reading, "copy.copyright.enable",
            "复制正文超过一定字数时，自动在末尾附加原文链接。",
            def: false,
            depends: "copy.enable",
            impact: "复制内容就是纯文本，不附加出处。"),

        Switch("打赏", ThemeFeatureGroup.Reading, "reward.enable",
            "文章末尾显示微信 / 支付宝打赏按钮。",
            def: false,
            impact: "文章末尾不显示打赏。"),

        Switch("编辑按钮", ThemeFeatureGroup.Reading, "post_edit.enable",
            "文章末尾显示「编辑此页」按钮，跳转到仓库的编辑地址。",
            def: false,
            impact: "文章末尾不显示编辑入口。",
            hint: "需要在 post_edit 段填好 url 模板，否则按钮指向空地址。"),

        Switch("文章过期提醒", ThemeFeatureGroup.Reading, "noticeOutdate.enable",
            "文章发布超过设定天数后，顶部提示内容可能已过时。",
            def: false,
            impact: "旧文章不再有过期提示。"),

        // ==================== 外观与动效 ====================
        Switch("深色模式", ThemeFeatureGroup.Visual, "darkmode.enable",
            "提供深色 / 浅色两套配色。",
            impact: "站点只有浅色主题，夜间阅读体验变差。"),

        Switch("深色切换按钮", ThemeFeatureGroup.Visual, "darkmode.button",
            "右下角显示手动切换明暗的按钮。",
            depends: "darkmode.enable",
            impact: "读者只能跟随系统或按时间自动切换，无法手动切换。"),

        Switch("主题色", ThemeFeatureGroup.Visual, "theme_color.enable",
            "使用 theme_color 里配置的主色，而不是主题默认色。",
            impact: "站点回到 Butterfly 默认配色。"),

        Switch("加载动画", ThemeFeatureGroup.Visual, "preloader.enable",
            "页面加载时先显示一个全屏动画。",
            def: false,
            impact: "页面直接显示内容，没有过渡动画。"),

        Switch("页面美化", ThemeFeatureGroup.Visual, "beautify.enable",
            "标题与页面切换的额外动效。",
            def: false,
            impact: "关闭额外动效，页面更朴素但更省性能。"),

        Switch("分割线图标", ThemeFeatureGroup.Visual, "hr_icon.enable",
            "Markdown 的 --- 分割线显示为中心图标。",
            impact: "分割线显示为普通横线。"),

        Switch("首页副标题", ThemeFeatureGroup.Visual, "subtitle.enable",
            "首页顶部轮播显示副标题文字。",
            impact: "首页只显示主标题。"),

        Switch("404 页面", ThemeFeatureGroup.Visual, "error_404.enable",
            "使用主题自带的 404 页面，而不是服务器默认页。",
            impact: "访问不存在的地址时显示托管平台的默认 404。"),

        Switch("首页封面", ThemeFeatureGroup.Visual, "cover.index_enable",
            "首页顶部显示大图封面。",
            impact: "首页直接进入文章列表，没有封面区。"),

        Switch("归档页封面", ThemeFeatureGroup.Visual, "cover.archives_enable",
            "归档页顶部显示封面图。",
            impact: "归档页没有封面区。"),

        // ==================== 侧栏卡片 ====================
        Switch("侧栏", ThemeFeatureGroup.Aside, "aside.enable",
            "显示右侧信息栏。关掉后正文占满整个宽度。",
            impact: "所有侧栏卡片一并消失，正文变为单栏。"),

        Switch("作者卡", ThemeFeatureGroup.Aside, "aside.card_author.enable",
            "侧栏顶部显示头像、昵称与简介。",
            depends: "aside.enable",
            impact: "侧栏不显示作者信息。"),

        Switch("公告卡", ThemeFeatureGroup.Aside, "aside.card_announcement.enable",
            "侧栏显示一条公告文字。",
            depends: "aside.enable",
            impact: "侧栏不显示公告。"),

        Switch("最近文章", ThemeFeatureGroup.Aside, "aside.card_recent_post.enable",
            "侧栏列出最近发布的几篇文章。",
            depends: "aside.enable",
            impact: "侧栏不显示最近文章。"),

        Switch("最新评论", ThemeFeatureGroup.Aside, "aside.card_newest_comments.enable",
            "侧栏显示最近的评论。",
            def: false,
            depends: "aside.enable",
            impact: "侧栏不显示评论动态。",
            hint: "需要评论系统支持读取评论列表，否则会显示为空。"),

        Switch("分类卡", ThemeFeatureGroup.Aside, "aside.card_categories.enable",
            "侧栏列出全部分类。",
            depends: "aside.enable",
            impact: "侧栏不显示分类。"),

        Switch("标签卡", ThemeFeatureGroup.Aside, "aside.card_tags.enable",
            "侧栏显示标签云。",
            depends: "aside.enable",
            impact: "侧栏不显示标签。"),

        Switch("归档卡", ThemeFeatureGroup.Aside, "aside.card_archives.enable",
            "侧栏按月份列出文章数量。",
            depends: "aside.enable",
            impact: "侧栏不显示归档。"),

        Switch("文章系列卡", ThemeFeatureGroup.Aside, "aside.card_post_series.enable",
            "侧栏显示当前文章所属系列的目录。",
            depends: "aside.enable",
            impact: "侧栏不显示系列导航。"),

        Switch("网站资讯", ThemeFeatureGroup.Aside, "aside.card_webinfo.enable",
            "侧栏显示文章数、运行天数、访问量等统计。",
            depends: "aside.enable",
            impact: "侧栏不显示站点统计。"),

        // ==================== 评论与互动 ====================
        Choice("评论系统", ThemeFeatureGroup.Interaction, "comments.use",
            "选择使用哪套评论服务。选「不使用」即可彻底关闭评论。",
            def: "Giscus",
            choices: new[]
            {
                None,
                new ThemeChoice("Giscus", "Giscus"),
                new ThemeChoice("Twikoo", "Twikoo"),
                new ThemeChoice("Waline", "Waline"),
                new ThemeChoice("Valine", "Valine"),
                new ThemeChoice("Utterances", "Utterances"),
                new ThemeChoice("Disqus", "Disqus"),
                new ThemeChoice("Gitalk", "Gitalk")
            },
            impact: "文章底部不再有评论区。",
            hint: "切换系统后，还要在对应的配置段里填好密钥或仓库信息，否则评论框加载不出来。"),

        Switch("评论懒加载", ThemeFeatureGroup.Interaction, "comments.lazyload",
            "评论框滚动到可见区域时才加载。",
            def: false,
            depends: "comments.use",
            impact: "评论框随页面一起加载，首屏稍慢但评论数统计更准。",
            hint: "开启后评论数统计会失效，这是 Butterfly 的已知行为。"),

        Switch("评论数显示", ThemeFeatureGroup.Interaction, "comments.count",
            "在文章顶部封面区显示评论数量。",
            def: false,
            depends: "comments.use",
            impact: "文章顶部不显示评论数。"),

        Switch("点击文字特效", ThemeFeatureGroup.Interaction, "clickShowText.enable",
            "点击页面时在鼠标位置弹出预设文字。",
            impact: "点击页面没有文字特效。"),

        Switch("点击爱心", ThemeFeatureGroup.Interaction, "click_heart.enable",
            "点击页面时飘出爱心动画。",
            def: false,
            impact: "点击页面没有爱心特效。"),

        // ==================== 性能与加速 ====================
        Switch("PJAX 无刷新", ThemeFeatureGroup.Performance, "pjax.enable",
            "站内跳转不重新加载整个页面，只替换内容区。",
            def: false,
            impact: "每次跳转都完整加载页面，切换稍慢但兼容性最好。",
            hint: "开启后部分依赖页面加载事件的脚本可能失效，需要逐个确认。"),

        Switch("图片懒加载", ThemeFeatureGroup.Performance, "lazyload.enable",
            "图片滚动到可视区域时才加载。",
            impact: "所有图片随页面一起加载，长文首屏会明显变慢。"),

        Switch("PWA", ThemeFeatureGroup.Performance, "pwa.enable",
            "把站点变成可安装的渐进式应用，支持离线访问。",
            def: false,
            impact: "站点不能被安装到桌面，也没有离线缓存。",
            hint: "需要额外的 manifest 与 service worker 配置，开启后请先本地验证。"),

        Switch("消息条", ThemeFeatureGroup.Performance, "snackbar.enable",
            "页面右下角弹出轻量提示条。",
            impact: "站内提示改用浏览器原生对话框或直接不显示。"),

        // ==================== 扩展集成 ====================
        Choice("站内搜索", ThemeFeatureGroup.Extension, "search.use",
            "选择搜索方案。选「不使用」则不生成搜索入口。",
            def: "local_search",
            choices: new[]
            {
                None,
                new ThemeChoice("local_search", "本地搜索（无需第三方服务）"),
                new ThemeChoice("algolia_search", "Algolia"),
                new ThemeChoice("docsearch", "DocSearch")
            },
            impact: "导航栏不显示搜索按钮。",
            hint: "本地搜索需要安装 hexo-generator-searchdb 插件，否则搜不到内容。"),

        Choice("数学公式", ThemeFeatureGroup.Extension, "math.use",
            "渲染 Markdown 里的 LaTeX 公式。",
            def: "mathjax",
            choices: new[]
            {
                None,
                new ThemeChoice("mathjax", "MathJax"),
                new ThemeChoice("katex", "KaTeX")
            },
            impact: "公式按原始文本显示，不会排版。"),

        Switch("Mermaid 图表", ThemeFeatureGroup.Extension, "mermaid.enable",
            "渲染 mermaid 代码块为流程图、时序图。",
            impact: "mermaid 代码块显示为普通代码。"),

        Switch("Chart.js 图表", ThemeFeatureGroup.Extension, "chartjs.enable",
            "渲染 chart 代码块为统计图表。",
            impact: "chart 代码块显示为普通代码。"),

        Switch("乐谱 ABCJS", ThemeFeatureGroup.Extension, "abcjs.enable",
            "渲染 abc 代码块为五线谱。",
            impact: "abc 代码块显示为普通代码。"),

        Switch("文章系列", ThemeFeatureGroup.Extension, "series.enable",
            "支持用 front-matter 的 series 字段把多篇文章串成系列。",
            impact: "系列功能失效，侧栏的系列卡也会空着。"),

        Switch("Umami 统计", ThemeFeatureGroup.Extension, "umami_analytics.enable",
            "接入 Umami 访问统计。",
            impact: "不再上报访问数据。",
            hint: "需要在 umami_analytics 段填好服务地址与站点 ID。"),

        Switch("Google 广告", ThemeFeatureGroup.Extension, "google_adsense.enable",
            "在页面中插入 Google AdSense 广告位。",
            def: false,
            impact: "页面不显示广告。",
            hint: "需要填好 google_adsense 段的 client 与 slot。"),

        // ==================== SEO ====================
        Switch("Open Graph", ThemeFeatureGroup.Seo, "Open_Graph_meta.enable",
            "输出 og: 系列标签，让社交平台分享时显示标题与封面。",
            impact: "分享到微信、Twitter 等平台时只显示裸链接。"),

        Switch("结构化数据", ThemeFeatureGroup.Seo, "structured_data.enable",
            "输出 JSON-LD 结构化数据，帮助搜索引擎理解页面。",
            impact: "搜索结果不再有富摘要。")
    };

    /// <summary>按 Id（即 YAML 路径）查定义。</summary>
    public static ThemeFeatureDefinition? Find(string id) =>
        All.FirstOrDefault(f => string.Equals(f.Id, id, StringComparison.Ordinal));

    /// <summary>判断一个值是否代表「开启」。枚举型看是否非空。</summary>
    public static bool IsOn(ThemeFeatureDefinition definition, string value)
    {
        if (definition.Kind == ThemeFeatureKind.Choice)
            return !string.IsNullOrWhiteSpace(value);

        return string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>把内部值转成界面上显示的文字。</summary>
    public static string DescribeValue(ThemeFeatureDefinition definition, string value)
    {
        if (definition.Kind == ThemeFeatureKind.Choice)
        {
            var choice = definition.Choices.FirstOrDefault(c =>
                string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase));

            return choice?.Label ?? (string.IsNullOrWhiteSpace(value) ? "未设置" : value);
        }

        return IsOn(definition, value) ? "已启用" : "已关闭";
    }
}
