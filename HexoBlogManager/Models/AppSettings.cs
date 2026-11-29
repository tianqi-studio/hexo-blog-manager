namespace HexoBlogManager.Models;

/// <summary>
/// 本地持久化的应用设置。
/// 存放位置：%AppData%\HexoBlogManager\settings.json
/// 之所以不放在程序目录，是为了避免把程序装到 Program Files 后没有写权限的问题。
/// </summary>
public sealed class AppSettings
{
    /// <summary>上次选中的 Hexo 博客根目录（绝对路径）。null 表示尚未选择。</summary>
    /// <remarks>
    /// 1.2.0 起改为「多档案」，运行时以 ActiveProfileId 指向的档案为准。
    /// 本字段保留是为了两件事：旧版本配置文件能直接读、降级回旧版本时不至于丢路径。
    /// </remarks>
    public string? BlogPath { get; set; }

    /// <summary>最近使用过的博客目录，最新的排在最前面，用于快速切换。</summary>
    public List<string> RecentPaths { get; set; } = new();

    /// <summary>最后一次成功打开博客的时间，仅用于界面展示。</summary>
    public DateTimeOffset? LastOpenedAt { get; set; }

    /// <summary>
    /// 一键发布到 GitHub Pages 的配置（旧版全局配置）。
    /// 新版本写入时会同步镜像到这里，保证降级回旧版本后仍能读到最近一次的仓库信息。
    /// </summary>
    public GitHubPublishSettings? GitHub { get; set; }

    // ==================================================================
    // 多博客档案
    // ==================================================================

    /// <summary>全部博客档案。首次读取旧配置时会用 BlogPath 自动迁移出一条。</summary>
    public List<BlogProfile> Profiles { get; set; } = new();

    /// <summary>当前激活的档案 Id。为空或指向不存在的档案时，自动退回到最近打开的那一个。</summary>
    public string? ActiveProfileId { get; set; }

    // ==================================================================
    // 界面状态（记住用户上次的选择，下次打开保持一致）
    // ==================================================================

    /// <summary>文章列表的排序列。取值：date / updated / title / tags / categories / size / name。</summary>
    public string PostsSortColumn { get; set; } = "date";

    /// <summary>文章列表是否升序。默认按日期倒序（新文章在最上面）。</summary>
    public bool PostsSortAscending { get; set; }

    // ==================================================================
    // 版本更新检查
    // ==================================================================

    /// <summary>是否在启动时检查新版本（只发一次只读的 GitHub 请求，不上传任何信息）。</summary>
    public bool UpdateCheckEnabled { get; set; } = true;

    /// <summary>上一次检查新版本的时间，避免频繁请求触发 GitHub 限流。</summary>
    public DateTimeOffset? LastUpdateCheckAt { get; set; }

    /// <summary>上一次检查发现的版本号，用于在界面上提示「有新版本」。</summary>
    public string? LatestKnownVersion { get; set; }
}
