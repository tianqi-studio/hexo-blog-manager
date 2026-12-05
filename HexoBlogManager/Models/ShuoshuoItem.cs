using System.Text.RegularExpressions;

namespace HexoBlogManager.Models;

/// <summary>
/// 一条「说说」（碎碎念）。
///
/// 字段与 Butterfly 说说页的渲染逻辑严格对齐（themes/butterfly/layout/includes/page/shuoshuo.pug）：
/// · author  作者，留空则用站点配置的 author
/// · avatar  头像地址，留空则用主题头像
/// · date    时间，决定排序（倒序）与「几天前」的展示
/// · content 正文，会被 Hexo 渲染引擎处理，因此可以写 Markdown 和 HTML（例如 &lt;img&gt;）
/// · tags    标签数组，渲染成小标签
///
/// 数据文件：source/_data/shuoshuo.yml（YAML 数组）
/// </summary>
public sealed class ShuoshuoItem
{
    /// <summary>作者名。空字符串表示使用站点默认作者。</summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>头像地址，通常是 /img/avatar.jpg 这类站内路径。</summary>
    public string Avatar { get; set; } = string.Empty;

    /// <summary>
    /// 发布时间。
    /// 默认值故意留空（DateTime.MinValue）：解析时靠「是否仍为默认值」判断这条说说有没有写 date，
    /// 缺字段才补当前时间并给出提示。如果这里默认填 Now，就再也区分不出「没写」和「写了」。
    /// </summary>
    public DateTime Date { get; set; }

    /// <summary>时间的原始文本，保存时尽量沿用用户写法。</summary>
    public string DateText { get; set; } = string.Empty;

    /// <summary>正文。支持 Markdown 与 HTML。</summary>
    public string Content { get; set; } = string.Empty;

    /// <summary>标签。</summary>
    public List<string> Tags { get; set; } = new();

    /// <summary>
    /// 本工具不认识的字段（例如 source、layout、raw），
    /// 按原样保留并在保存时回写，避免把用户的扩展用法抹掉。
    /// </summary>
    public Dictionary<string, string> Extra { get; set; } = new();

    // ------------------------------------------------------------------
    // 展示属性（列表直接绑定）
    // ------------------------------------------------------------------

    public string DateDisplay => Date == default ? "—" : Date.ToString("yyyy-MM-dd HH:mm");

    /// <summary>列表里显示的内容摘要：去掉 Markdown 标记与 HTML 标签，压成一行。</summary>
    public string Summary
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Content))
                return "（空）";

            string text = Content;

            // 图片语法与 HTML 标签换成占位符，避免摘要里出现一长串标签
            text = Regex.Replace(text, @"!\[[^\]]*\]\([^)]*\)", "[图片]");
            text = Regex.Replace(text, @"<img[^>]*>", "[图片]", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"<[^>]+>", string.Empty);
            text = Regex.Replace(text, @"\[([^\]]*)\]\([^)]*\)", "$1");

            // 去掉行首的 # * > - 这些标记
            text = Regex.Replace(text, @"^[#>\-\*\s]+", string.Empty, RegexOptions.Multiline);
            text = Regex.Replace(text, @"\s+", " ").Trim();

            return text.Length == 0 ? "（空）" : text;
        }
    }

    public string TagsDisplay => Tags.Count == 0 ? "—" : string.Join(" · ", Tags);

    /// <summary>正文长度（不含空白），用于列表悬停提示。</summary>
    public int WordCount => PostMeta.CountWords(Content).Words;

    /// <summary>列表悬停提示：完整时间 + 字数 + 标签。</summary>
    public string DetailDisplay =>
        $"{Date:yyyy-MM-dd HH:mm:ss} · {WordCount} 字" +
        (Tags.Count > 0 ? $"\n标签：{string.Join("、", Tags)}" : string.Empty);

    /// <summary>深拷贝，用于编辑窗口的「取消不生效」语义。</summary>
    public ShuoshuoItem Clone() => new()
    {
        Author = Author,
        Avatar = Avatar,
        Date = Date,
        DateText = DateText,
        Content = Content,
        Tags = new List<string>(Tags),
        Extra = new Dictionary<string, string>(Extra)
    };
}
