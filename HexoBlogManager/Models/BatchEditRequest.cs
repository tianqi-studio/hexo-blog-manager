namespace HexoBlogManager.Models;

/// <summary>
/// 批量修改请求。
/// 界面只负责收集「要做什么」，真正写文件由列表页统一执行，
/// 这样备份、错误汇总、失败提示都只有一个出口。
/// </summary>
public sealed class BatchEditRequest
{
    /// <summary>要追加的标签（已去重、已去空白）。</summary>
    public List<string> AddTags { get; } = new();

    /// <summary>要移除的标签（按名称忽略大小写匹配）。</summary>
    public List<string> RemoveTags { get; } = new();

    /// <summary>要追加的分类。</summary>
    public List<string> AddCategories { get; } = new();

    /// <summary>要移除的分类。</summary>
    public List<string> RemoveCategories { get; } = new();

    /// <summary>置顶设置。null 表示保持不变。</summary>
    public bool? SetTop { get; set; }

    /// <summary>评论开关。null 表示保持不变。</summary>
    public bool? SetComments { get; set; }

    /// <summary>是否没有任何实际操作（用户点了确定但什么都没填）。</summary>
    public bool IsEmpty =>
        AddTags.Count == 0 &&
        RemoveTags.Count == 0 &&
        AddCategories.Count == 0 &&
        RemoveCategories.Count == 0 &&
        SetTop is null &&
        SetComments is null;

    /// <summary>把「a, b，c」这类输入切成干净的列表。</summary>
    public static List<string> SplitInput(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new List<string>();

        return text
            .Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
