namespace HexoBlogManager.Models;

/// <summary>
/// 标签使用统计（标签名 + 用了它的内容数量），供标签管理窗口展示。
/// </summary>
public sealed class TagUsage
{
    public string Name { get; init; } = string.Empty;

    public int Count { get; init; }

    /// <summary>列表里显示的一行文本。</summary>
    public string Display => $"{Name}    {Count} 个";
}
