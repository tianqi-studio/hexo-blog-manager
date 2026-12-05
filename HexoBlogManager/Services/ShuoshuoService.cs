using System.IO;
using System.Text;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// 说说（碎碎念）数据的读写服务。
///
/// 数据文件：&lt;博客根目录&gt;/source/_data/shuoshuo.yml
/// 格式（YAML 数组，与 Butterfly 说说页的渲染逻辑对应）：
///
/// <code>
/// # 碎碎念数据
/// - author: ximou
///   avatar: /img/avatar.jpg
///   date: 2026-11-27 21:30:00
///   content: 一句话
///   tags:
///     - 碎碎念
/// </code>
///
/// 为什么自己写解析器而不引 YAML 库？
/// 项目坚持零 NuGet 依赖；而这份文件的形状非常固定（顶层数组 + 一层键值 + 一个字符串数组），
/// 手写解析器只要把「块标量、行内数组、引号、注释头」这几种情况覆盖到就够用，
/// 代码量比引入一个库再加一层适配要小，也更容易针对坏数据做容错。
/// </summary>
public sealed class ShuoshuoService
{
    /// <summary>默认注释头：新文件或原文件没有注释时使用。</summary>
    private static readonly string[] DefaultHeader =
    {
        "# 碎碎念数据",
        "# 每条格式：author、avatar、date、content、tags"
    };

    private readonly string _blogRoot;

    /// <summary>原文件的注释头，保存时原样带回，避免把用户写的说明冲掉。</summary>
    private List<string> _headerComments = new();

    public ShuoshuoService(string blogRoot)
    {
        _blogRoot = blogRoot;
    }

    /// <summary>source/_data 目录。</summary>
    public string DataDirectory => Path.Combine(_blogRoot, "source", "_data");

    /// <summary>说说数据文件。</summary>
    public string DataFilePath => Path.Combine(DataDirectory, "shuoshuo.yml");

    /// <summary>备份目录。</summary>
    public string BackupDirectory => Path.Combine(_blogRoot, ".hexo-manager", "backups", "shuoshuo");

    /// <summary>数据文件是否已存在。不存在时界面要给「创建第一条」的引导。</summary>
    public bool Exists => File.Exists(DataFilePath);

    /// <summary>最多保留多少份备份。</summary>
    private const int MaxBackups = 10;

    // ==================================================================
    // 读取
    // ==================================================================

    /// <summary>
    /// 读取全部说说，按时间倒序返回（最新的在前，与站点展示顺序一致）。
    /// 单条解析失败不会中断整体，问题写进 warnings。
    /// </summary>
    public List<ShuoshuoItem> Load(out List<string> warnings)
    {
        warnings = new List<string>();

        if (!File.Exists(DataFilePath))
        {
            _headerComments = new List<string>();
            return new List<ShuoshuoItem>();
        }

        string content;
        try
        {
            content = BlogSiteService.ReadTextUtf8(DataFilePath);
        }
        catch (Exception ex)
        {
            warnings.Add($"读取 {DataFilePath} 失败：{ex.Message}");
            return new List<ShuoshuoItem>();
        }

        var items = Parse(content, warnings, out _headerComments);

        return items
            .OrderByDescending(i => i.Date)
            .ToList();
    }

    /// <summary>
    /// 解析 YAML 文本。独立成静态方法，方便自检直接喂字符串。
    /// </summary>
    /// <param name="content">文件内容。</param>
    /// <param name="warnings">解析过程中的问题（坏行、日期无法识别等）。</param>
    /// <param name="headerComments">输出：第一个条目前的注释行。</param>
    public static List<ShuoshuoItem> Parse(
        string? content,
        List<string> warnings,
        out List<string> headerComments)
    {
        var items = new List<ShuoshuoItem>();
        headerComments = new List<string>();

        if (string.IsNullOrWhiteSpace(content))
            return items;

        string[] lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        ShuoshuoItem? current = null;

        string? key = null;          // 当前正在处理的字段名
        int keyIndent = 0;           // 该字段的缩进
        bool inBlock = false;        // 是否正在收集块标量（| 或 >）
        bool folded = false;         // 块标量是否为折叠式（>）
        var blockLines = new List<string>();

        bool inList = false;         // 是否在收集列表项（tags）
        int listIndent = 0;

        // 结束块标量：把收集到的行去掉公共缩进后写回字段
        void FlushBlock()
        {
            if (!inBlock)
                return;

            inBlock = false;

            if (current is not null && key is not null)
            {
                string text = BuildBlockText(blockLines, folded);
                SetField(current, key, text);
            }

            blockLines.Clear();
            key = null;
        }

        foreach (string rawLine in lines)
        {
            string line = rawLine.Replace("\t", "    ");
            string trimmed = line.Trim();
            int indent = line.Length - line.TrimStart(' ').Length;

            // ---------- 空行 ----------
            if (trimmed.Length == 0)
            {
                if (inBlock)
                    blockLines.Add(string.Empty);   // 块标量里的空行是段落分隔，要保留
                continue;
            }

            // ---------- 块标量内容 ----------
            if (inBlock)
            {
                if (indent > keyIndent)
                {
                    blockLines.Add(line);
                    continue;
                }

                // 缩进退回，说明块标量结束，本行要按普通行继续处理
                FlushBlock();
            }

            // ---------- 注释 ----------
            if (trimmed.StartsWith('#'))
            {
                if (current is null)
                    headerComments.Add(line.TrimEnd());
                continue;
            }

            // ---------- 列表项 ----------
            if (trimmed.StartsWith('-') && (trimmed.Length == 1 || trimmed[1] == ' '))
            {
                string rest = trimmed.Length > 1 ? trimmed[2..].Trim() : string.Empty;

                // 在 tags 上下文里、且缩进比字段更深 → 这是数组元素
                if (inList && current is not null && indent > listIndent)
                {
                    string value = ParseScalar(rest);

                    if (value.Length > 0)
                        current.Tags.Add(value);

                    continue;
                }

                // 否则：这是一个新条目的开始
                FlushBlock();
                inList = false;

                current = new ShuoshuoItem();
                items.Add(current);

                if (rest.Length == 0)
                {
                    key = null;
                    continue;
                }

                // "- key: value" 这种把字段写在行首的写法
                if (TrySplitKeyValue(rest, out string firstKey, out string firstValue))
                {
                    key = firstKey;
                    keyIndent = indent;

                    if (IsBlockIndicator(firstValue, out bool isFolded))
                    {
                        inBlock = true;
                        folded = isFolded;
                        blockLines.Clear();
                    }
                    else if (firstValue.Length == 0)
                    {
                        inList = true;
                        listIndent = indent;
                    }
                    else
                    {
                        SetField(current, firstKey, ParseScalar(firstValue));
                    }
                }
                else
                {
                    // 不是键值对，当成一条纯文本说说
                    current.Content = ParseScalar(rest);
                    key = null;
                }

                continue;
            }

            // ---------- 普通键值 ----------
            if (current is not null && TrySplitKeyValue(trimmed, out string k, out string v))
            {
                key = k;
                keyIndent = indent;

                if (IsBlockIndicator(v, out bool isFolded))
                {
                    inList = false;
                    inBlock = true;
                    folded = isFolded;
                    blockLines.Clear();
                    continue;
                }

                if (v.Length == 0)
                {
                    // 期待后续的列表项
                    inList = true;
                    listIndent = indent;
                    continue;
                }

                inList = false;

                if (v.StartsWith('[') && v.EndsWith(']'))
                {
                    current.Tags = ParseInlineList(v);
                    continue;
                }

                SetField(current, k, ParseScalar(v));
                continue;
            }

            // ---------- 其他：无法识别的行 ----------
            if (current is not null)
                warnings.Add($"忽略无法识别的行：{trimmed}");
        }

        FlushBlock();

        // 补齐日期：没有 date 字段或格式不对时用「现在」兜底，避免排序时全部挤在一起
        foreach (var item in items)
        {
            if (item.Date == default)
            {
                item.Date = DateTime.Now;
                warnings.Add("有一条说说缺少可识别的 date，已按当前时间处理。");
            }
        }

        return items;
    }

    /// <summary>把块标量的多行文本按缩进规则还原。</summary>
    private static string BuildBlockText(List<string> lines, bool folded)
    {
        // 去掉末尾多余空行
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
            lines.RemoveAt(lines.Count - 1);

        if (lines.Count == 0)
            return string.Empty;

        // 公共缩进 = 所有非空行的最小前导空格数
        int commonIndent = lines
            .Where(l => l.Trim().Length > 0)
            .Select(l => l.Length - l.TrimStart(' ').Length)
            .DefaultIfEmpty(0)
            .Min();

        var cleaned = lines
            .Select(l => l.Length >= commonIndent ? l[commonIndent..] : l.TrimStart(' '))
            .ToList();

        if (!folded)
            return string.Join("\n", cleaned);

        // 折叠式（>）：普通换行变空格，空行保留为段落分隔
        var sb = new StringBuilder();
        foreach (string line in cleaned)
        {
            if (line.Trim().Length == 0)
                sb.Append('\n');
            else
                sb.Append(line).Append(' ');
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>判断值是否是块标量指示符（|、|-、|+、&gt;、&gt;- 等）。</summary>
    private static bool IsBlockIndicator(string value, out bool folded)
    {
        folded = false;

        if (value.Length == 0)
            return false;

        char first = value[0];
        if (first != '|' && first != '>')
            return false;

        // 后面只能是 +/- 或数字，否则就是普通文本（例如 "| 竖线开头的一句话"）
        for (int i = 1; i < value.Length; i++)
        {
            if (value[i] is not ('+' or '-' or (>= '1' and <= '9')))
                return false;
        }

        folded = first == '>';
        return true;
    }

    /// <summary>拆出 "key: value"；不是键值对时返回 false。</summary>
    private static bool TrySplitKeyValue(string text, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        int colon = text.IndexOf(':');
        if (colon <= 0)
            return false;

        string candidate = text[..colon].Trim();

        // 键只允许字母、数字、下划线、连字符
        if (candidate.Length == 0)
            return false;

        foreach (char c in candidate)
        {
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '-')
                return false;
        }

        key = candidate;
        value = text[(colon + 1)..].Trim();
        return true;
    }

    /// <summary>把字段写进条目对象。</summary>
    private static void SetField(ShuoshuoItem item, string key, string value)
    {
        switch (key.ToLowerInvariant())
        {
            case "author":
                item.Author = value;
                break;

            case "avatar":
                item.Avatar = value;
                break;

            case "date":
                item.DateText = value;
                item.Date = PostMeta.ParseDate(value) ?? default;
                break;

            case "content":
                item.Content = value;
                break;

            case "tags":
                item.Tags = value.Length == 0 ? new List<string>() : new List<string> { value };
                break;

            default:
                // 不认识的字段原样留着（source、layout、raw 等扩展用法）
                item.Extra[key] = value;
                break;
        }
    }

    /// <summary>解析行内数组：[a, b, "c, d"]。</summary>
    private static List<string> ParseInlineList(string text)
    {
        var result = new List<string>();

        string inner = text.Trim();
        if (inner.StartsWith('['))
            inner = inner[1..];
        if (inner.EndsWith(']'))
            inner = inner[..^1];

        if (inner.Trim().Length == 0)
            return result;

        foreach (string part in SplitRespectingQuotes(inner))
        {
            string value = ParseScalar(part);
            if (value.Length > 0)
                result.Add(value);
        }

        return result;
    }

    /// <summary>按逗号切分，但忽略引号内的逗号。</summary>
    private static IEnumerable<string> SplitRespectingQuotes(string text)
    {
        var sb = new StringBuilder();
        char quote = '\0';

        foreach (char c in text)
        {
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
                sb.Append(c);
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                sb.Append(c);
                continue;
            }

            if (c == ',')
            {
                yield return sb.ToString();
                sb.Clear();
                continue;
            }

            sb.Append(c);
        }

        if (sb.Length > 0)
            yield return sb.ToString();
    }

    /// <summary>去掉值两侧的引号并反转义。</summary>
    public static string ParseScalar(string? raw)
    {
        if (raw is null)
            return string.Empty;

        string value = raw.Trim();

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            string inner = value[1..^1];
            var sb = new StringBuilder();

            for (int i = 0; i < inner.Length; i++)
            {
                if (inner[i] == '\\' && i + 1 < inner.Length)
                {
                    char next = inner[++i];
                    sb.Append(next switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        _ => next
                    });
                }
                else
                {
                    sb.Append(inner[i]);
                }
            }

            return sb.ToString();
        }

        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'");

        return value;
    }

    // ==================================================================
    // 保存
    // ==================================================================

    /// <summary>
    /// 保存全部说说：先备份原文件，再原子替换。
    /// 顺序按传入顺序写入（调用方通常已按时间倒序排好）。
    /// </summary>
    public void Save(IReadOnlyList<ShuoshuoItem> items)
    {
        BackupBeforeSave();

        string text = Serialize(items, _headerComments);

        Directory.CreateDirectory(DataDirectory);

        // 先写临时文件再替换：中途崩溃也不会留下半个文件
        string temp = DataFilePath + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, DataFilePath, overwrite: true);
    }

    /// <summary>
    /// 序列化为 YAML 文本。静态方法，方便自检做「解析 → 序列化 → 再解析」的往返验证。
    /// </summary>
    public static string Serialize(IReadOnlyList<ShuoshuoItem> items, IReadOnlyList<string>? headerComments)
    {
        var sb = new StringBuilder();

        var header = headerComments is { Count: > 0 }
            ? headerComments
            : DefaultHeader;

        foreach (string line in header)
            sb.Append(line).Append('\n');

        sb.Append('\n');

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];

            if (i > 0)
                sb.Append('\n');

            // 第一条的 "- " 与后续字段的缩进对齐
            sb.Append("- author: ").Append(Quote(item.Author)).Append('\n');
            sb.Append("  avatar: ").Append(Quote(item.Avatar)).Append('\n');
            sb.Append("  date: ").Append(FormatDate(item)).Append('\n');

            AppendContent(sb, item.Content);

            if (item.Tags.Count == 0)
            {
                sb.Append("  tags: []\n");
            }
            else
            {
                sb.Append("  tags:\n");
                foreach (string tag in item.Tags)
                {
                    if (string.IsNullOrWhiteSpace(tag))
                        continue;

                    sb.Append("    - ").Append(Quote(tag.Trim())).Append('\n');
                }
            }

            // 保留用户自己加的字段，放在最后，避免打乱主要字段的阅读顺序
            foreach (var (extraKey, extraValue) in item.Extra.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(extraKey))
                    continue;

                sb.Append("  ").Append(extraKey).Append(": ").Append(Quote(extraValue)).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static void AppendContent(StringBuilder sb, string? content)
    {
        string text = (content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

        // 单行且不含容易误解析的字符 → 直接写，读起来更接近手写
        if (!text.Contains('\n') && IsSafePlainScalar(text))
        {
            sb.Append("  content: ").Append(text.Trim()).Append('\n');
            return;
        }

        // 其余情况一律用块标量：换行、冒号、井号、引号都不用操心转义
        sb.Append("  content: |-\n");

        string[] lines = text.Split('\n');
        foreach (string line in lines)
            sb.Append("    ").Append(line).Append('\n');
    }

    /// <summary>日期：能解析就写标准格式，否则沿用原文本。</summary>
    private static string FormatDate(ShuoshuoItem item)
    {
        if (item.Date != default)
            return item.Date.ToString("yyyy-MM-dd HH:mm:ss");

        if (!string.IsNullOrWhiteSpace(item.DateText))
            return Quote(item.DateText);

        return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    }

    /// <summary>判断能否不加引号直接写。</summary>
    private static bool IsSafePlainScalar(string text)
    {
        string value = text.Trim();

        if (value.Length == 0)
            return false;

        // 开头是 YAML 的特殊字符时必须加引号
        if ("-?:,[]{}#&*!|>'\"%@`".Contains(value[0]))
            return false;

        // 中间出现「冒号+空格」或「空格+井号」会被当成结构/注释
        if (value.Contains(": ") || value.Contains(" #"))
            return false;

        return true;
    }

    /// <summary>按需加引号或加引号转义。</summary>
    private static string Quote(string? raw)
    {
        string value = raw ?? string.Empty;

        if (value.Length == 0)
            return "''";

        if (IsSafePlainScalar(value) && !value.Contains('\n'))
            return value.Trim();

        return "\"" + value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r") + "\"";
    }

    // ==================================================================
    // 备份
    // ==================================================================

    /// <summary>保存前把当前文件复制到备份目录，最多保留 10 份。</summary>
    private void BackupBeforeSave()
    {
        try
        {
            if (!File.Exists(DataFilePath))
                return;

            Directory.CreateDirectory(BackupDirectory);
            EnsureGitIgnore();

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string path = Path.Combine(BackupDirectory, $"shuoshuo-{stamp}.yml");

            // 同一秒内多次保存时顺延，避免互相覆盖
            int suffix = 1;
            while (File.Exists(path))
                path = Path.Combine(BackupDirectory, $"shuoshuo-{stamp}-{suffix++}.yml");

            File.Copy(DataFilePath, path);

            TrimBackups();
        }
        catch (Exception ex)
        {
            // 备份失败不阻断保存：保存本身的优先级更高
            LogService.Warn($"备份说说数据失败：{ex.Message}");
        }
    }

    private void TrimBackups()
    {
        try
        {
            var files = new DirectoryInfo(BackupDirectory)
                .GetFiles("shuoshuo-*.yml")
                .OrderByDescending(f => f.LastWriteTime)
                .Skip(MaxBackups)
                .ToList();

            foreach (var file in files)
                file.Delete();
        }
        catch
        {
            // 清理失败不影响主流程
        }
    }

    /// <summary>让 .hexo-manager 整体不进博客仓库。</summary>
    private void EnsureGitIgnore()
    {
        try
        {
            string dir = Path.Combine(_blogRoot, ".hexo-manager");
            Directory.CreateDirectory(dir);

            string path = Path.Combine(dir, ".gitignore");
            if (!File.Exists(path))
                File.WriteAllText(path, "*\n", new UTF8Encoding(false));
        }
        catch
        {
            // 写不进去也无所谓，只是博客的 git status 里会多几行
        }
    }

    // ==================================================================
    // 默认值
    // ==================================================================

    /// <summary>
    /// 新建说说时的默认作者与头像：
    /// · 作者取博客 _config.yml 的 author
    /// · 头像沿用已有条目里最近一条的设置，没有就用 /img/avatar.jpg
    /// </summary>
    public (string Author, string Avatar) SuggestDefaults()
    {
        string author = string.Empty;
        string avatar = string.Empty;

        try
        {
            string configPath = Path.Combine(_blogRoot, "_config.yml");
            if (File.Exists(configPath))
            {
                var parsed = YamlFlatReader.Parse(BlogSiteService.ReadTextUtf8(configPath));
                if (parsed.Entries.TryGetValue("author", out var entry))
                    author = entry.Value;
            }
        }
        catch
        {
            // 读不到就用空值，界面里仍可手填
        }

        try
        {
            var items = Load(out _);
            avatar = items.FirstOrDefault(i => !string.IsNullOrWhiteSpace(i.Avatar))?.Avatar ?? string.Empty;
        }
        catch
        {
            // 忽略
        }

        if (string.IsNullOrWhiteSpace(avatar))
            avatar = "/img/avatar.jpg";

        return (author, avatar);
    }
}
