using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>一次更新检查的结果。</summary>
public sealed class UpdateCheckResult
{
    /// <summary>检查是否成功完成（网络失败时为 false）。</summary>
    public bool Ok { get; init; }

    /// <summary>失败原因（Ok 为 false 时才有值）。</summary>
    public string? Error { get; init; }

    /// <summary>是否有比当前更新的版本。</summary>
    public bool HasUpdate { get; init; }

    /// <summary>当前运行版本，例如 1.2.0。</summary>
    public string CurrentVersion { get; init; } = string.Empty;

    /// <summary>最新版本号（去掉 v 前缀），例如 1.3.0。</summary>
    public string? LatestVersion { get; init; }

    /// <summary>Release 页面地址，可直接打开下载。</summary>
    public string? ReleaseUrl { get; init; }

    /// <summary>Release 说明（只用于展示一小段，可能为空）。</summary>
    public string? Notes { get; init; }

    /// <summary>发布时间。</summary>
    public DateTimeOffset? PublishedAt { get; init; }
}

/// <summary>
/// 版本更新检查。
///
/// 设计取舍：
/// · 用匿名请求读公开 Release，不需要用户 Token —— 检查更新不该要求任何凭据
/// · 失败一律静默（返回 Ok=false），绝不能因为「网断了」影响正常使用
/// · 结果缓存 12 小时，避免每次启动都打一次 GitHub API（匿名限流 60 次/小时）
/// </summary>
public static class UpdateChecker
{
    private const string Owner = "tianqi-studio";
    private const string Repo = "hexo-blog-manager";

    /// <summary>两次自动检查之间的最小间隔。</summary>
    private static readonly TimeSpan CacheWindow = TimeSpan.FromHours(12);

    /// <summary>Release 页面地址（检查失败时也能让用户自己去看）。</summary>
    public static string ReleasePageUrl => $"https://github.com/{Owner}/{Repo}/releases";

    /// <summary>当前运行版本，形如 1.2.0。</summary>
    public static string CurrentVersion
    {
        get
        {
            try
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                if (version is null)
                    return "0.0.0";

                return version.Build > 0
                    ? $"{version.Major}.{version.Minor}.{version.Build}"
                    : $"{version.Major}.{version.Minor}";
            }
            catch
            {
                return "0.0.0";
            }
        }
    }

    /// <summary>
    /// 检查是否有新版本。
    /// </summary>
    /// <param name="proxy">可选的 HTTP 代理（复用发布页里填的那个，国内访问 GitHub 常需要）。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<UpdateCheckResult> CheckAsync(string? proxy = null, CancellationToken ct = default)
    {
        string current = CurrentVersion;

        try
        {
            using var handler = new HttpClientHandler();

            if (!string.IsNullOrWhiteSpace(proxy))
            {
                try
                {
                    handler.Proxy = new WebProxy(proxy.Trim());
                    handler.UseProxy = true;
                }
                catch
                {
                    // 代理地址写错就退回直连，不要因此让检查整体失败
                }
            }

            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(12)
            };

            // GitHub API 要求带 User-Agent，否则直接 403
            client.DefaultRequestHeaders.UserAgent.ParseAdd($"HexoBlogManager/{current}");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            string url = $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";
            using var response = await client.GetAsync(url, ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Ok = false,
                    CurrentVersion = current,
                    Error = $"GitHub 返回 {(int)response.StatusCode}（可能被限流，稍后再试）"
                };
            }

            string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagElement)
                ? tagElement.GetString() ?? string.Empty
                : string.Empty;

            string latest = NormalizeVersion(tag);
            string releaseUrl = root.TryGetProperty("html_url", out var urlElement)
                ? urlElement.GetString() ?? ReleasePageUrl
                : ReleasePageUrl;

            string? notes = root.TryGetProperty("body", out var bodyElement)
                ? bodyElement.GetString()
                : null;

            DateTimeOffset? publishedAt = null;
            if (root.TryGetProperty("published_at", out var pubElement) &&
                DateTimeOffset.TryParse(pubElement.GetString(), out var parsed))
            {
                publishedAt = parsed;
            }

            return new UpdateCheckResult
            {
                Ok = true,
                CurrentVersion = current,
                LatestVersion = latest,
                ReleaseUrl = releaseUrl,
                Notes = notes,
                PublishedAt = publishedAt,
                HasUpdate = IsNewer(latest, current)
            };
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult
            {
                Ok = false,
                CurrentVersion = current,
                Error = "检查已取消。"
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Ok = false,
                CurrentVersion = current,
                Error = $"无法连接 GitHub：{ex.Message}"
            };
        }
    }

    /// <summary>
    /// 带缓存与节流的检查：12 小时内只真正请求一次。
    /// 返回 null 表示「本次不需要检查」（缓存期内且没有已知新版本）。
    /// </summary>
    public static async Task<UpdateCheckResult?> CheckThrottledAsync(
        SettingsService settings, string? proxy, bool force, CancellationToken ct = default)
    {
        AppSettings snapshot;

        try
        {
            snapshot = settings.Load();
        }
        catch
        {
            snapshot = new AppSettings();
        }

        if (!force)
        {
            if (!snapshot.UpdateCheckEnabled)
                return null;

            if (snapshot.LastUpdateCheckAt is { } last &&
                DateTimeOffset.Now - last < CacheWindow)
            {
                // 缓存期内：只有「上次发现过新版本」才值得提示，其余直接跳过
                if (string.IsNullOrWhiteSpace(snapshot.LatestKnownVersion) ||
                    !IsNewer(snapshot.LatestKnownVersion, CurrentVersion))
                    return null;
            }
        }

        var result = await CheckAsync(proxy, ct).ConfigureAwait(false);

        if (!result.Ok)
            return result;

        // 记下这次检查，避免短时间内反复请求
        try
        {
            settings.UpdateSettings(s =>
            {
                s.LastUpdateCheckAt = DateTimeOffset.Now;
                s.LatestKnownVersion = result.LatestVersion;
            }, out _);
        }
        catch
        {
            // 记不住只是下次会多查一次，无关紧要
        }

        return result;
    }

    /// <summary>"v1.2.0" → "1.2.0"。</summary>
    private static string NormalizeVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return string.Empty;

        return tag.Trim().TrimStart('v', 'V');
    }

    /// <summary>latest 是否比 current 新。任一版本号解析失败都返回 false（宁可不提示，也不要误报）。</summary>
    private static bool IsNewer(string? latest, string current)
    {
        if (string.IsNullOrWhiteSpace(latest))
            return false;

        if (!TryParseVersion(latest, out var latestVersion) ||
            !TryParseVersion(current, out var currentVersion))
            return false;

        return latestVersion > currentVersion;
    }

    private static bool TryParseVersion(string text, out Version version)
    {
        version = new Version(0, 0);

        // 只取前三段数字，忽略 -beta 这类后缀
        string cleaned = text.Trim();
        int dash = cleaned.IndexOfAny(new[] { '-', '+', ' ' });
        if (dash > 0)
            cleaned = cleaned[..dash];

        return Version.TryParse(cleaned, out version!);
    }
}
