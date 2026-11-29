namespace HexoBlogManager.Models;

/// <summary>
/// 一个博客档案（profile）。
///
/// 为什么需要它？
/// 早期版本只存「一个博客路径 + 一份全局 GitHub 配置」。
/// 用户同时维护两个博客（比如主站和笔记站）时，切换目录会把仓库名和 Token 一起带过去，
/// 必须重填一遍，很容易把 A 站推到 B 仓库。
/// 拆成档案后，路径与发布配置绑在一起，切换即整套生效。
/// </summary>
public sealed class BlogProfile
{
    /// <summary>稳定标识，删除/切换都按它来（路径可能被改名，不适合当主键）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>显示名。默认取目录名，用户可以改成「主站」「笔记站」这类更好认的名字。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>博客根目录（含 _config.yml 的那一层）。</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>最后一次成功连接的时间，用于排序与「最近使用」展示。</summary>
    public DateTimeOffset? LastOpenedAt { get; set; }

    /// <summary>这个博客专属的 GitHub 发布配置。未配置过时为 null。</summary>
    public GitHubPublishSettings? GitHub { get; set; }

    /// <summary>界面上展示用的名字：优先自定义名，退回目录名，再退回路径。</summary>
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name))
                return Name;

            try
            {
                string name = System.IO.Path.GetFileName(
                    System.IO.Path.TrimEndingDirectorySeparator(Path ?? string.Empty));
                if (!string.IsNullOrWhiteSpace(name))
                    return name;
            }
            catch
            {
                // 路径非法就退回原始字符串
            }

            return string.IsNullOrWhiteSpace(Path) ? "未命名博客" : Path;
        }
    }
}
