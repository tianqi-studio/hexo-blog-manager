using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// 应用设置的读写服务。
///
/// 存储位置：%AppData%\HexoBlogManager\settings.json
/// 例如：C:\Users\xxx\AppData\Roaming\HexoBlogManager\settings.json
///
/// 容错策略：
/// · 文件不存在 → 返回默认设置，不报错（首次启动的正常情况）
/// · JSON 损坏 → 把损坏文件改名备份为 settings.json.bad，然后返回默认设置
/// · 写入失败（磁盘只读、被杀软锁住）→ 返回 false + 中文错误信息，由界面提示，不抛异常
///
/// 多档案（1.2.0 起）：
/// 每个博客一条 <see cref="BlogProfile"/>，路径与该博客的 GitHub 发布配置绑在一起。
/// 旧格式（只有 BlogPath + 全局 GitHub）在 Load 时自动迁移成一条档案，不丢数据。
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // 让中文按原样写入，而不是变成 \u5B9D\u5B9D 这种，方便用户自己打开文件查看
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public string SettingsDirectory { get; }
    public string SettingsFilePath { get; }

    /// <summary>
    /// 创建读写器。
    /// </summary>
    /// <param name="directory">
    /// 设置文件所在目录。留空则用 %AppData%\HexoBlogManager（正式运行时的唯一取值）。
    /// 自检传入临时目录，避免测试覆盖用户真实的配置。
    /// </param>
    public SettingsService(string? directory = null)
    {
        SettingsDirectory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HexoBlogManager");
        SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
    }

    /// <summary>读取设置。任何异常都降级为默认值，保证程序能启动。</summary>
    public AppSettings Load()
    {
        AppSettings settings;

        try
        {
            if (!File.Exists(SettingsFilePath))
                return Migrate(new AppSettings());

            string json = File.ReadAllText(SettingsFilePath);
            settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            settings.RecentPaths ??= new List<string>();
            settings.Profiles ??= new List<BlogProfile>();
        }
        catch
        {
            // 文件损坏：备份一份，避免用户上次的路径被直接覆盖掉
            try
            {
                if (File.Exists(SettingsFilePath))
                    File.Copy(SettingsFilePath, SettingsFilePath + ".bad", overwrite: true);
            }
            catch { /* 备份失败也不影响启动 */ }

            return new AppSettings();
        }

        return Migrate(settings);
    }

    /// <summary>
    /// 把旧格式配置补齐成新格式（纯内存操作，不写盘）。
    ///
    /// 幂等：已经迁移过的配置再调用一次不会有任何变化。
    /// 不在这里写盘，是因为 Load 会被频繁调用（每个页面各调一次），
    /// 每次读都写一次盘既没必要，也会掩盖掉「保存失败」这类真正需要提示用户的错误。
    /// </summary>
    private static AppSettings Migrate(AppSettings settings)
    {
        settings.RecentPaths ??= new List<string>();
        settings.Profiles ??= new List<BlogProfile>();
        // 旧配置：只有一个 BlogPath，没有档案
        if (settings.Profiles.Count == 0 && !string.IsNullOrWhiteSpace(settings.BlogPath))
        {
            settings.Profiles.Add(new BlogProfile
            {
                Path = settings.BlogPath!,
                LastOpenedAt = settings.LastOpenedAt,
                // 旧版的全局 GitHub 配置一并交给这条档案，避免用户升级后要重填 Token
                GitHub = settings.GitHub
            });
        }

        // 档案列表里可能有路径为空的脏数据（手工改坏 JSON），直接剔掉
        settings.Profiles.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Path));

        foreach (var profile in settings.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.Id))
                profile.Id = Guid.NewGuid().ToString("N");
        }

        // ActiveProfileId 指向不存在的档案时，退回到最近打开的那一条
        if (string.IsNullOrWhiteSpace(settings.ActiveProfileId) ||
            !settings.Profiles.Any(p => p.Id == settings.ActiveProfileId))
        {
            settings.ActiveProfileId = settings.Profiles
                .OrderByDescending(p => p.LastOpenedAt ?? DateTimeOffset.MinValue)
                .FirstOrDefault()?.Id;
        }

        return settings;
    }

    /// <summary>保存设置。返回是否成功，失败时通过 error 输出中文原因。</summary>
    public bool Save(AppSettings settings, out string error)
    {
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(SettingsDirectory);

            // 先写临时文件再替换，避免写入过程中断电/崩溃留下半个文件
            string tempPath = SettingsFilePath + ".tmp";
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, SettingsFilePath, overwrite: true);
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            error = $"没有写入权限：{ex.Message}\n路径：{SettingsDirectory}";
            return false;
        }
        catch (Exception ex)
        {
            error = $"保存设置失败：{ex.Message}";
            return false;
        }
    }

    // ==================================================================
    // 博客档案
    // ==================================================================

    /// <summary>取当前激活的档案；没有档案时返回 null。</summary>
    public BlogProfile? GetActiveProfile() => GetActiveProfile(Load());

    /// <summary>在已加载的设置对象上取当前激活的档案（避免重复读盘）。</summary>
    public BlogProfile? GetActiveProfile(AppSettings settings)
    {
        if (settings.Profiles.Count == 0)
            return null;

        return settings.ActiveProfileId is null
            ? settings.Profiles[0]
            : settings.Profiles.FirstOrDefault(p => p.Id == settings.ActiveProfileId)
              ?? settings.Profiles[0];
    }

    /// <summary>
    /// 激活（或新建）一个路径对应的档案，并维护最近打开列表。
    /// 这是「连接博客」流程的落盘点，站点页校验通过后调用。
    /// </summary>
    public bool ActivateProfile(string blogPath, out string error)
    {
        error = string.Empty;
        if (string.IsNullOrWhiteSpace(blogPath))
        {
            error = "博客路径为空。";
            return false;
        }

        var settings = Load();
        string normalized = NormalizeForCompare(blogPath);

        var profile = settings.Profiles
            .FirstOrDefault(p => NormalizeForCompare(p.Path) == normalized);

        if (profile is null)
        {
            profile = new BlogProfile { Path = blogPath };
            settings.Profiles.Add(profile);
        }

        profile.Path = blogPath;
        profile.LastOpenedAt = DateTimeOffset.Now;

        settings.ActiveProfileId = profile.Id;
        settings.BlogPath = blogPath;
        settings.LastOpenedAt = profile.LastOpenedAt;

        settings.RecentPaths.RemoveAll(p => NormalizeForCompare(p) == normalized);
        settings.RecentPaths.Insert(0, blogPath);

        // 最近列表最多保留 8 条
        if (settings.RecentPaths.Count > 8)
            settings.RecentPaths = settings.RecentPaths.Take(8).ToList();

        return Save(settings, out error);
    }

    /// <summary>按 Id 激活档案（站点页切换档案时用）。</summary>
    public bool ActivateProfileById(string profileId, out string error)
    {
        error = string.Empty;

        var settings = Load();
        var profile = settings.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            error = "这个档案已经不存在了，请重新选择博客目录。";
            return false;
        }

        profile.LastOpenedAt = DateTimeOffset.Now;
        settings.ActiveProfileId = profile.Id;
        settings.BlogPath = profile.Path;
        settings.LastOpenedAt = profile.LastOpenedAt;

        return Save(settings, out error);
    }

    /// <summary>给档案改个显示名（例如「主站」「笔记站」）。</summary>
    public bool RenameProfile(string profileId, string newName, out string error)
    {
        error = string.Empty;

        var settings = Load();
        var profile = settings.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            error = "档案不存在。";
            return false;
        }

        profile.Name = (newName ?? string.Empty).Trim();
        return Save(settings, out error);
    }

    /// <summary>
    /// 从列表里移除一个档案。只删记录，不动磁盘上的博客文件。
    /// 删的是当前档案时，自动切到剩下的最近一个；一个都不剩就回到「未选择」。
    /// </summary>
    public bool RemoveProfile(string profileId, out string error)
    {
        error = string.Empty;

        var settings = Load();
        var profile = settings.Profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            error = "档案不存在。";
            return false;
        }

        settings.Profiles.Remove(profile);

        // 最近打开列表里对应的路径也一并去掉，否则「最近打开」还会列出它
        settings.RecentPaths.RemoveAll(p => NormalizeForCompare(p) == NormalizeForCompare(profile.Path));

        if (settings.ActiveProfileId == profileId)
        {
            var next = settings.Profiles
                .OrderByDescending(p => p.LastOpenedAt ?? DateTimeOffset.MinValue)
                .FirstOrDefault();

            settings.ActiveProfileId = next?.Id;
            settings.BlogPath = next?.Path;
        }

        return Save(settings, out error);
    }

    /// <summary>
    /// 记住一个博客路径：更新主路径 + 维护最近列表。
    /// 去重按「忽略大小写 + 忽略末尾斜杠」比较，避免 D:\blog 和 D:\Blog\ 被存成两条。
    /// </summary>
    public void RememberBlogPath(string blogPath)
    {
        // 失败不阻塞主流程：路径记不住只会让下次启动要重新选，不该阻断当前操作
        ActivateProfile(blogPath, out _);
    }

    // ==================================================================
    // GitHub 发布配置（按当前档案读写）
    // ==================================================================

    /// <summary>
    /// 读取当前档案的 GitHub 发布配置。
    /// 文件里没有这一段时返回一份默认配置（不写盘）。
    /// </summary>
    public GitHubPublishSettings LoadGitHub()
    {
        var settings = Load();
        var profile = GetActiveProfile(settings);

        if (profile is not null)
            return profile.GitHub ?? new GitHubPublishSettings();

        // 还没有任何档案：退回旧版全局配置，保证老用户仍能看到之前填过的仓库
        return settings.GitHub ?? new GitHubPublishSettings();
    }

    /// <summary>
    /// 保存当前档案的 GitHub 发布配置。
    /// 注意：必须「读—改—写」，否则会把其他档案和界面状态一起覆盖掉。
    /// </summary>
    public bool SaveGitHub(GitHubPublishSettings publish, out string error)
    {
        var settings = Load();
        var profile = GetActiveProfile(settings);

        if (profile is not null)
            profile.GitHub = publish;

        // 同步镜像一份到旧字段：降级回旧版本时仍能读到最近一次的仓库信息
        settings.GitHub = publish;

        return Save(settings, out error);
    }

    /// <summary>保存任意界面状态（排序列、更新检查时间等），内部走读—改—写。</summary>
    public bool UpdateSettings(Action<AppSettings> mutate, out string error)
    {
        error = string.Empty;

        var settings = Load();
        try
        {
            mutate(settings);
        }
        catch (Exception ex)
        {
            error = $"更新设置时出错：{ex.Message}";
            return false;
        }

        return Save(settings, out error);
    }

    /// <summary>归一化路径，仅用于比较是否「同一个目录」。</summary>
    public static string NormalizeForCompare(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))
                       .TrimEnd('\\', '/')
                       .ToLowerInvariant();
        }
        catch
        {
            return (path ?? string.Empty).Trim().ToLowerInvariant();
        }
    }
}
