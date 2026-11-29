using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// 一次发布将要带来的内容变化（按「文章 / 页面」这一层统计，不是生成后的 html 文件数）。
///
/// 之所以按源文件统计：用户关心的是「我这次是不是少了一篇文章」，
/// 而不是「public 目录里多了 37 个 html」——后者是生成器的中间产物，看不出问题。
/// </summary>
public sealed class PublishChangeSummary
{
    /// <summary>本地还没有发布记录（第一次用本工具发布）。</summary>
    public bool IsFirstPublish { get; init; }

    /// <summary>当前站点共有多少个内容文件。</summary>
    public int Total { get; init; }

    /// <summary>本次新增的相对路径。</summary>
    public List<string> Added { get; init; } = new();

    /// <summary>本次内容有变化的相对路径。</summary>
    public List<string> Modified { get; init; } = new();

    /// <summary>上次发布有、现在文件已经不在的相对路径（最需要盯的一类）。</summary>
    public List<string> Removed { get; init; } = new();

    public bool HasChanges => Added.Count > 0 || Modified.Count > 0 || Removed.Count > 0;

    /// <summary>一行概要，写进日志用。</summary>
    public string Brief => IsFirstPublish
        ? $"首次发布，共 {Total} 个内容文件"
        : $"新增 {Added.Count} · 修改 {Modified.Count} · 删除 {Removed.Count}（共 {Total} 个文件）";

    /// <summary>给确认弹窗用的多行描述。</summary>
    public string Describe()
    {
        var sb = new StringBuilder();

        if (IsFirstPublish)
        {
            sb.Append("这是本工具第一次为这个博客发布。\n");
            sb.Append($"将上传 {Total} 个内容文件生成的结果。\n");
            return sb.ToString();
        }

        if (!HasChanges)
        {
            sb.Append("内容与上次发布时完全一致。\n");
            sb.Append("继续发布会重新生成并推送，但页面不会有什么变化。\n");
            return sb.ToString();
        }

        sb.Append($"相比上次发布（共同步 {Total} 个文件）：\n\n");

        AppendList(sb, "新增", Added);
        AppendList(sb, "修改", Modified);

        if (Removed.Count > 0)
        {
            sb.Append($"删除 {Removed.Count} 个：\n");
            foreach (string path in Removed.Take(6))
                sb.Append("  · ").Append(path).Append('\n');

            if (Removed.Count > 6)
                sb.Append($"  … 还有 {Removed.Count - 6} 个\n");

            sb.Append("\n这些页面发布后会从站点上消失。如果是误删，请先关掉发布，\n");
            sb.Append("到「内容管理」确认，或从回收站 / 历史版本里恢复。\n");
        }

        return sb.ToString();
    }

    private static void AppendList(StringBuilder sb, string label, List<string> items)
    {
        if (items.Count == 0)
            return;

        sb.Append($"{label} {items.Count} 个：\n");
        foreach (string path in items.Take(6))
            sb.Append("  · ").Append(path).Append('\n');

        if (items.Count > 6)
            sb.Append($"  … 还有 {items.Count - 6} 个\n");

        sb.Append('\n');
    }
}

/// <summary>
/// 发布清单：记录「上一次成功发布时，源文件长什么样」。
///
/// 存放位置：&lt;博客根目录&gt;/.hexo-manager/last-publish.json
/// 里面同时写一个 .gitignore（内容为 *），保证它不会出现在博客仓库的 git status 里。
///
/// 判定依据是「相对路径 + 文件长度 + 最后修改时间」，不读文件内容：
/// 上千篇文章逐个算哈希要几秒，而长度+时间戳的误判概率在实际使用中足够低。
/// </summary>
public static class DeploymentManifest
{
    private sealed class ManifestFile
    {
        public long Size { get; set; }
        public long Ticks { get; set; }
    }

    private sealed class Manifest
    {
        public int Version { get; set; } = 1;
        public DateTimeOffset SavedAt { get; set; }
        public Dictionary<string, ManifestFile> Files { get; set; } = new();
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static string ManagerDirectory(string blogRoot)
        => Path.Combine(blogRoot, ".hexo-manager");

    private static string ManifestPath(string blogRoot)
        => Path.Combine(ManagerDirectory(blogRoot), "last-publish.json");

    /// <summary>
    /// 比较「磁盘现状」与「上次发布时的清单」，得出本次的变化摘要。
    /// 任何异常都不该阻断发布，调用方应把异常当作「没有摘要」处理。
    /// </summary>
    public static PublishChangeSummary Compare(string blogRoot)
    {
        var current = ScanContent(blogRoot);
        var previous = ReadManifest(blogRoot);

        if (previous is null)
        {
            return new PublishChangeSummary
            {
                IsFirstPublish = true,
                Total = current.Count
            };
        }

        var added = new List<string>();
        var modified = new List<string>();
        var removed = new List<string>();

        foreach (var (relative, file) in current)
        {
            if (!previous.Files.TryGetValue(relative, out var old))
            {
                added.Add(relative);
                continue;
            }

            if (old.Size != file.Size || old.Ticks != file.Ticks)
                modified.Add(relative);
        }

        foreach (string relative in previous.Files.Keys)
        {
            if (!current.ContainsKey(relative))
                removed.Add(relative);
        }

        added.Sort(StringComparer.CurrentCultureIgnoreCase);
        modified.Sort(StringComparer.CurrentCultureIgnoreCase);
        removed.Sort(StringComparer.CurrentCultureIgnoreCase);

        return new PublishChangeSummary
        {
            IsFirstPublish = false,
            Total = current.Count,
            Added = added,
            Modified = modified,
            Removed = removed
        };
    }

    /// <summary>发布成功后调用：把当前状态写成新的基线。</summary>
    public static void Save(string blogRoot)
    {
        var current = ScanContent(blogRoot);

        var manifest = new Manifest
        {
            SavedAt = DateTimeOffset.Now,
            Files = current.ToDictionary(
                kv => kv.Key,
                kv => new ManifestFile { Size = kv.Value.Size, Ticks = kv.Value.Ticks },
                StringComparer.OrdinalIgnoreCase)
        };

        try
        {
            string dir = ManagerDirectory(blogRoot);
            Directory.CreateDirectory(dir);

            // 让这个目录整体不进博客仓库；已经有 .gitignore 就不动它
            string gitignore = Path.Combine(dir, ".gitignore");
            if (!File.Exists(gitignore))
                File.WriteAllText(gitignore, "*\n", new UTF8Encoding(false));

            // 先写临时文件再替换，避免写一半崩溃留下坏 JSON
            string temp = ManifestPath(blogRoot) + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, ManifestPath(blogRoot), overwrite: true);
        }
        catch (Exception ex)
        {
            // 清单只是「锦上添花」，写不进去不能影响已经成功的发布
            LogService.Warn($"写入发布清单失败：{ex.Message}");
        }
    }

    /// <summary>读取上次的清单；不存在或损坏时返回 null（当作首次发布）。</summary>
    private static Manifest? ReadManifest(string blogRoot)
    {
        try
        {
            string path = ManifestPath(blogRoot);
            if (!File.Exists(path))
                return null;

            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), JsonOptions);

            // 版本不匹配就当作没有清单，宁可显示「首次发布」也不要算出错乱的差异
            if (manifest is null || manifest.Version != 1)
                return null;

            manifest.Files ??= new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase);
            return manifest;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 扫描会参与生成的内容文件：source/_posts 与 source 下的独立页面。
    /// 草稿不参与（它不会被生成），所以也不算进发布差异。
    /// </summary>
    private static Dictionary<string, ManifestFile> ScanContent(string blogRoot)
    {
        var result = new Dictionary<string, ManifestFile>(StringComparer.OrdinalIgnoreCase);

        var service = new PostService(blogRoot);

        ScanDirectory(service.PostsDirectory, "posts", result);
        ScanDirectory(service.SourceDirectory, "pages", result, skipPrivate: true);

        return result;
    }

    private static void ScanDirectory(
        string root,
        string prefix,
        Dictionary<string, ManifestFile> result,
        bool skipPrivate = false)
    {
        if (!Directory.Exists(root))
            return;

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories);
        }
        catch
        {
            return;
        }

        foreach (string file in files)
        {
            string ext = Path.GetExtension(file);
            if (!ext.Equals(".md", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase))
                continue;

            if (Path.GetFileName(file).StartsWith('_'))
                continue;

            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');

            if (skipPrivate)
            {
                if (relative.StartsWith("_posts/", StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith("_drafts/", StringComparison.OrdinalIgnoreCase))
                    continue;

                string[] segments = relative.Split('/');
                if (segments.Take(segments.Length - 1).Any(s => s.StartsWith('_')))
                    continue;
            }

            try
            {
                var info = new FileInfo(file);
                result[$"{prefix}/{relative}"] = new ManifestFile
                {
                    Size = info.Length,
                    Ticks = info.LastWriteTimeUtc.Ticks
                };
            }
            catch
            {
                // 单个文件读不到属性就跳过，不影响整体摘要
            }
        }
    }
}
