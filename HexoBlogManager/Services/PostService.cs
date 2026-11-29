using System.IO;
using System.Text;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// 文章读写服务：扫描、解析、保存、新建、删除、图片转存。
///
/// 所有方法都基于「博客根目录」构造，不依赖全局状态，方便测试与复用。
///
/// 1.2.0 起支持三类内容（<see cref="PostKind"/>）：
/// · 文章 source/_posts —— 会被生成
/// · 草稿 source/_drafts —— 默认不生成，发布后移到 _posts
/// · 页面 source/*.md —— 独立页面（about / tags 等）
/// 三者的 front-matter 结构一致，只有目录与保存规则不同，所以共用一套读写逻辑。
/// </summary>
public sealed class PostService
{
    private readonly string _blogRoot;

    public PostService(string blogRoot)
    {
        _blogRoot = blogRoot;
        Backups = new PostBackupService(blogRoot);
    }

    /// <summary>文章历史备份（编辑器里的「历史版本」直接用这个）。</summary>
    public PostBackupService Backups { get; }

    /// <summary>
    /// 上一次 LoadAll 里读取失败、被跳过的文件。
    /// 单个文件坏掉不该拖垮整个列表，但也不该让用户毫不知情——
    /// 列表页会用它提示「有 N 篇没读出来」。
    /// </summary>
    public IReadOnlyList<string> LastSkippedFiles { get; private set; } = Array.Empty<string>();

    /// <summary>source/_posts 的完整路径。</summary>
    public string PostsDirectory => Path.Combine(_blogRoot, "source", "_posts");

    /// <summary>source/_drafts 的完整路径。</summary>
    public string DraftsDirectory => Path.Combine(_blogRoot, "source", "_drafts");

    /// <summary>source 目录（独立页面所在位置）。</summary>
    public string SourceDirectory => Path.Combine(_blogRoot, "source");

    /// <summary>文章资源目录 source/images。</summary>
    public string ImagesDirectory => Path.Combine(_blogRoot, "source", "images");

    /// <summary>取某类内容所在的根目录。</summary>
    public string GetRootDirectory(PostKind kind) => kind switch
    {
        PostKind.Draft => DraftsDirectory,
        PostKind.Page => SourceDirectory,
        _ => PostsDirectory
    };

    // ==================================================================
    // 读取
    // ==================================================================

    /// <summary>扫描全部文章（source/_posts）。</summary>
    public List<PostMeta> LoadAll() => LoadAll(PostKind.Post);

    /// <summary>
    /// 扫描指定类型的内容。单个文件解析失败会被跳过，不影响其他内容。
    /// 返回结果按日期倒序（最新的在最前面），同日期按标题排序。
    /// </summary>
    public List<PostMeta> LoadAll(PostKind kind)
    {
        var posts = new List<PostMeta>();
        var skipped = new List<string>();

        LastSkippedFiles = Array.Empty<string>();

        string root = GetRootDirectory(kind);

        if (!Directory.Exists(root))
            return posts;

        IEnumerable<string> files;
        try
        {
            files = EnumerateContentFiles(root, kind);
        }
        catch (Exception ex)
        {
            throw new IOException($"无法读取{(kind == PostKind.Draft ? "草稿" : kind == PostKind.Page ? "页面" : "文章")}目录：{ex.Message}", ex);
        }

        foreach (string file in files)
        {
            try
            {
                posts.Add(ReadPost(file, kind));
            }
            catch (Exception ex)
            {
                // 单个文件损坏/无权限：跳过，不影响列表；但记下来让界面能提示
                skipped.Add(file);
                LogService.Warn($"读取{KindName(kind)}失败，已跳过：{file}（{ex.Message}）");
            }
        }

        LastSkippedFiles = skipped;

        return posts
            .OrderByDescending(p => p.Date ?? DateTime.MinValue)
            .ThenBy(p => p.Title, StringComparer.CurrentCulture)
            .ToList();
    }

    /// <summary>
    /// 枚举待读取的 Markdown 文件。
    /// 页面（source）需要排除 _posts / _drafts 与所有下划线开头的目录——
    /// 那些是 Hexo 的私有目录，里面不是页面。
    /// </summary>
    private static IEnumerable<string> EnumerateContentFiles(string root, PostKind kind)
    {
        var all = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories);

        foreach (string file in all)
        {
            string ext = Path.GetExtension(file);
            if (!ext.Equals(".md", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase))
                continue;

            // Hexo 会忽略以 _ 开头的文件，这里保持一致
            if (Path.GetFileName(file).StartsWith('_'))
                continue;

            if (kind == PostKind.Page)
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');

                // 顶层私有目录直接跳过
                if (relative.StartsWith("_posts/", StringComparison.OrdinalIgnoreCase) ||
                    relative.StartsWith("_drafts/", StringComparison.OrdinalIgnoreCase))
                    continue;

                // 路径里任何一段以 _ 开头的目录也跳过（例如 source/_data/xxx.md）
                string[] segments = relative.Split('/');
                bool inPrivateDir = segments
                    .Take(segments.Length - 1)
                    .Any(s => s.StartsWith('_'));

                if (inPrivateDir)
                    continue;
            }

            yield return file;
        }
    }

    /// <summary>读取单篇文章（默认按文章处理，兼容旧调用）。</summary>
    public PostMeta ReadPost(string filePath) => ReadPost(filePath, PostKind.Post);

    /// <summary>读取单个文件，并按类型计算相对路径。</summary>
    public PostMeta ReadPost(string filePath, PostKind kind)
    {
        string content = BlogSiteService.ReadTextUtf8(filePath);
        var fm = FrontMatter.Parse(content);

        string root = GetRootDirectory(kind);

        var meta = new PostMeta
        {
            FilePath = filePath,
            Kind = kind,
            FileName = Path.GetFileName(filePath),
            RelativePath = SafeRelativePath(root, filePath),
            Body = fm.Body,
            FrontMatter = fm
        };

        meta.Title = FrontMatter.GetScalar(fm, "title");
        if (string.IsNullOrWhiteSpace(meta.Title))
        {
            // 没有 title 字段时退化为文件名，保证列表里不是空白
            // 页面（about/index.md）用目录名更贴近用户认知
            meta.Title = kind == PostKind.Page && meta.FileName.Equals("index.md", StringComparison.OrdinalIgnoreCase)
                ? new DirectoryInfo(Path.GetDirectoryName(filePath) ?? filePath).Name
                : Path.GetFileNameWithoutExtension(filePath);
        }

        meta.DateText = FrontMatter.GetScalar(fm, "date");
        meta.Date = PostMeta.ParseDate(meta.DateText);
        meta.Updated = PostMeta.ParseDate(FrontMatter.GetScalar(fm, "updated"));

        // 没有 date 字段时用文件修改时间兜底，列表排序不会乱
        var info = new FileInfo(filePath);
        meta.FileModified = info.LastWriteTime;
        meta.FileSize = info.Length;
        meta.Date ??= info.LastWriteTime;

        meta.Tags = FrontMatter.GetList(fm, "tags");
        meta.Categories = FrontMatter.GetList(fm, "categories");
        meta.Top = FrontMatter.GetTop(fm);
        meta.Comments = FrontMatter.GetBool(fm, "comments", defaultValue: true);

        return meta;
    }

    /// <summary>相对路径计算：文件不在根目录下时退回文件名，不让异常冒到界面上。</summary>
    private static string SafeRelativePath(string root, string filePath)
    {
        try
        {
            string relative = Path.GetRelativePath(root, filePath);
            return relative.StartsWith("..", StringComparison.Ordinal) ? Path.GetFileName(filePath) : relative;
        }
        catch
        {
            return Path.GetFileName(filePath);
        }
    }

    private static string KindName(PostKind kind) => kind switch
    {
        PostKind.Draft => "草稿",
        PostKind.Page => "页面",
        _ => "文章"
    };

    // ==================================================================
    // 保存 / 新建
    // ==================================================================

    /// <summary>把元信息 + 正文写回文件（UTF-8 无 BOM，符合 Hexo 习惯）。</summary>
    public void Save(PostMeta meta, string body)
    {
        // 覆盖之前先留一份原文：改坏了、误删了都能退回来。
        // 备份失败不会阻断保存（内部已吞异常并记日志），保存本身的优先级更高。
        if (File.Exists(meta.FilePath))
            Backups.BackupBeforeSave(meta.FilePath, meta.RelativePath);

        meta.Body = body ?? string.Empty;

        string content = FrontMatter.Build(meta, meta.FrontMatter);
        WriteText(meta.FilePath, content);

        // 回读文件时间，让列表显示的修改时间与实际一致
        try
        {
            var info = new FileInfo(meta.FilePath);
            meta.FileModified = info.LastWriteTime;
            meta.FileSize = info.Length;
        }
        catch { }
    }

    /// <summary>新建文章（默认写入 source/_posts）。</summary>
    public string CreateNew(string fileNameWithoutExt, PostMeta meta, string body)
        => CreateNew(fileNameWithoutExt, meta, body, PostKind.Post);

    /// <summary>
    /// 新建内容。
    ///
    /// 目录规则：
    /// · 文章 → source/_posts/name.md
    /// · 草稿 → source/_drafts/name.md
    /// · 页面 → source/name/index.md（Hexo 页面惯例，URL 为 /name/）
    /// </summary>
    public string CreateNew(string fileNameWithoutExt, PostMeta meta, string body, PostKind kind)
    {
        string safeName = SanitizeFileName(fileNameWithoutExt);
        if (safeName.Length == 0)
            safeName = DateTime.Now.ToString("yyyyMMddHHmmss");

        string root = GetRootDirectory(kind);
        string filePath;

        if (kind == PostKind.Page)
        {
            // 页面用「目录 + index.md」结构，URL 才是 /about/ 而不是 /about.html
            string dir = MakeUniqueDirectory(root, safeName);
            filePath = Path.Combine(dir, "index.md");
            Directory.CreateDirectory(dir);
        }
        else
        {
            Directory.CreateDirectory(root);
            filePath = MakeUniquePath(root, safeName, ".md");
        }

        meta.Kind = kind;
        meta.FilePath = filePath;
        meta.FileName = Path.GetFileName(filePath);
        meta.RelativePath = SafeRelativePath(root, filePath);
        meta.Body = body ?? string.Empty;

        // 新内容没有历史 front-matter，用空白结构即可
        meta.FrontMatter = new FrontMatterBlock();
        meta.FrontMatter.Exists = true;

        string content = FrontMatter.Build(meta, meta.FrontMatter);
        WriteText(filePath, content);

        return filePath;
    }

    /// <summary>
    /// 把草稿发布为正式文章：移动到 source/_posts，并补齐 date。
    ///
    /// 为什么不用 hexo publish？
    /// 它会启动 node 加载整个站点配置，失败时的报错对普通用户没什么信息量；
    /// 而且它会重写 date，把用户自己定的发布时间改掉。这里只做「移动 + 补字段」两件事。
    /// </summary>
    public string? PublishDraft(PostMeta draft, DateTime? publishAt, out string error)
    {
        error = string.Empty;

        if (draft.Kind != PostKind.Draft)
        {
            error = "这不是草稿，无需发布。";
            return null;
        }

        if (!File.Exists(draft.FilePath))
        {
            error = "草稿文件已经不存在了。";
            return null;
        }

        Directory.CreateDirectory(PostsDirectory);

        string nameWithoutExt = Path.GetFileNameWithoutExtension(draft.FileName);
        string targetPath = MakeUniquePath(PostsDirectory, nameWithoutExt, ".md");

        try
        {
            File.Move(draft.FilePath, targetPath);
        }
        catch (Exception ex)
        {
            error = $"移动草稿失败：{ex.Message}";
            return null;
        }

        // 移动后补 date：Hexo 用 date 决定文章 URL 与排序，缺失会退回生成时间
        DateTime date = publishAt ?? draft.Date ?? DateTime.Now;

        var moved = ReadPost(targetPath, PostKind.Post);
        moved.Date = date;
        moved.DateText = PostMeta.FormatDate(date);
        moved.Updated = DateTime.Now;

        try
        {
            Save(moved, moved.Body);
        }
        catch (Exception ex)
        {
            // 字段没补上不算彻底失败：文件已经在 _posts 里了，只是日期可能不准
            error = $"文章已移动到 _posts，但写入日期失败：{ex.Message}";
            return targetPath;
        }

        return targetPath;
    }

    // ==================================================================
    // 删除
    // ==================================================================

    /// <summary>删除内容（优先移入回收站，失败时提示调用方决定是否强删）。</summary>
    public bool Delete(PostMeta meta, out string error)
    {
        error = string.Empty;

        if (!File.Exists(meta.FilePath))
        {
            error = "文件已经不存在了。";
            return false;
        }

        if (RecycleBin.Delete(meta.FilePath, out string recycleError))
        {
            // 页面是「目录 + index.md」，删掉 index.md 后留下空目录会让 source 里越来越多垃圾
            TryRemoveEmptyPageFolder(meta);
            return true;
        }

        // 回收站不可用（例如网络盘）时，退化为直接删除，但要让调用方知道
        try
        {
            File.Delete(meta.FilePath);
            TryRemoveEmptyPageFolder(meta);
            return true;
        }
        catch (Exception ex)
        {
            error = $"删除失败：{ex.Message}\n（回收站错误：{recycleError}）";
            return false;
        }
    }

    /// <summary>
    /// 页面删除后收拾掉空的父目录（仅当父目录直接位于 source 下且已空）。
    /// 只是清理残留，失败一律忽略——空目录不影响 Hexo 生成。
    /// </summary>
    private void TryRemoveEmptyPageFolder(PostMeta meta)
    {
        if (meta.Kind != PostKind.Page)
            return;

        try
        {
            string? dir = Path.GetDirectoryName(meta.FilePath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return;

            // 只处理 source 的直接子目录，避免误删 source 本身或更上层的目录
            string? parent = Path.GetDirectoryName(dir);
            if (parent is null ||
                !string.Equals(NormalizePath(parent), NormalizePath(SourceDirectory), StringComparison.Ordinal))
                return;

            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir);
        }
        catch
        {
            // 清理残留失败无所谓
        }
    }

    // ==================================================================
    // 图片转存
    // ==================================================================

    /// <summary>
    /// 把拖入的图片复制到 source/images/yyyy/MM/ 下，并返回可直接插入正文的 Markdown 片段。
    ///
    /// 为什么放 source/images 而不是文章同名目录？
    /// 因为 post_asset_folder 需要在 _config.yml 里显式开启，不是所有博客都开了。
    /// source/images 是 Hexo 通用约定，配合绝对路径 /images/xxx 在任何配置下都能正确显示。
    /// </summary>
    public string ImportImage(string sourcePath)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("图片文件不存在。", sourcePath);

        string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
        if (!IsImageExtension(ext))
            throw new InvalidOperationException("不支持的图片格式：" + ext);

        string subFolder = DateTime.Now.ToString("yyyy/MM");
        string destDir = Path.Combine(ImagesDirectory, subFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(destDir);

        string baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(sourcePath));
        if (baseName.Length == 0)
            baseName = "image";

        string destPath = MakeUniquePath(destDir, baseName, ext);
        File.Copy(sourcePath, destPath, overwrite: false);

        return BuildImageMarkdown(subFolder, Path.GetFileName(destPath));
    }

    /// <summary>
    /// 把剪贴板里的位图存成 PNG 并返回 Markdown 片段（Ctrl+V 粘贴用）。
    /// 剪贴板图片没有文件名，统一用 paste-yyyyMMdd-HHmmss 命名。
    /// </summary>
    public string ImportClipboardImage(byte[] pngBytes)
    {
        ArgumentNullException.ThrowIfNull(pngBytes);

        if (pngBytes.Length == 0)
            throw new InvalidOperationException("剪贴板图片内容为空。");

        string subFolder = DateTime.Now.ToString("yyyy/MM");
        string destDir = Path.Combine(ImagesDirectory, subFolder.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(destDir);

        string baseName = "paste-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
        string destPath = MakeUniquePath(destDir, baseName, ".png");
        File.WriteAllBytes(destPath, pngBytes);

        return BuildImageMarkdown(subFolder, Path.GetFileName(destPath));
    }

    private static string BuildImageMarkdown(string subFolder, string fileName)
    {
        string urlPath = $"/images/{subFolder}/{fileName}";
        return $"![{Path.GetFileNameWithoutExtension(fileName)}]({urlPath})";
    }

    /// <summary>判断扩展名是否为常见图片格式。</summary>
    public static bool IsImageExtension(string extension)
    {
        return extension.ToLowerInvariant() is
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".svg" or ".avif";
    }

    // ==================================================================
    // 工具方法
    // ==================================================================

    /// <summary>去掉 Windows 文件名里的非法字符，空格转连字符。</summary>
    public static string SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var sb = new StringBuilder();
        foreach (char c in name.Trim())
        {
            if (Path.GetInvalidFileNameChars().Contains(c))
                sb.Append('-');
            else if (c == ' ')
                sb.Append('-');
            else
                sb.Append(c);
        }

        string result = sb.ToString().Trim().TrimEnd('.');

        // 压缩连续的连字符：a---b → a-b
        while (result.Contains("--", StringComparison.Ordinal))
            result = result.Replace("--", "-", StringComparison.Ordinal);

        return result.Trim('-');
    }

    /// <summary>在指定目录下生成不冲突的文件路径：name.md → name-1.md → name-2.md …</summary>
    public static string MakeUniquePath(string directory, string baseName, string extension)
    {
        string candidate = Path.Combine(directory, baseName + extension);
        if (!File.Exists(candidate))
            return candidate;

        for (int i = 1; i < 1000; i++)
        {
            candidate = Path.Combine(directory, $"{baseName}-{i}{extension}");
            if (!File.Exists(candidate))
                return candidate;
        }

        // 极端情况：用时间戳兜底
        return Path.Combine(directory, $"{baseName}-{DateTime.Now:yyyyMMddHHmmss}{extension}");
    }

    /// <summary>在指定目录下生成不冲突的子目录：name → name-1 → name-2 …（页面用）</summary>
    public static string MakeUniqueDirectory(string parentDirectory, string baseName)
    {
        string candidate = Path.Combine(parentDirectory, baseName);
        if (!Directory.Exists(candidate) && !File.Exists(candidate))
            return candidate;

        for (int i = 1; i < 1000; i++)
        {
            candidate = Path.Combine(parentDirectory, $"{baseName}-{i}");
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
                return candidate;
        }

        return Path.Combine(parentDirectory, $"{baseName}-{DateTime.Now:yyyyMMddHHmmss}");
    }

    /// <summary>写 UTF-8 无 BOM 文本（主流程写文章/配置统一走这里）。</summary>
    public static void WriteText(string path, string content)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>
    /// 路径归一化，仅用于判断「是不是同一个目录」。
    /// 这里自己实现而不复用 SettingsService，是为了让 PostService 不依赖设置层——
    /// 自检工程只链接纯逻辑文件，少一层依赖就少一处编译牵连。
    /// </summary>
    private static string NormalizePath(string path)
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
