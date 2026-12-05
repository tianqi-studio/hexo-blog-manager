using System.IO;
using HexoBlogManager.Models;

namespace HexoBlogManager.Services;

/// <summary>
/// Butterfly 主题功能的读写服务。
///
/// 只做三件事：定位 <c>_config.butterfly.yml</c>、读出每一项的当前值、按路径写回改动的项。
///
/// 写入用 <see cref="YamlPathEditor"/> 做行级替换，不解析再序列化——
/// 主题配置里有大量注释和分组空行，重写一遍等于把用户的整理成果全部抹掉。
/// </summary>
public sealed class ThemeFeatureService
{
    /// <summary>Butterfly 配置的标准文件名，两种扩展名都认。</summary>
    private static readonly string[] CandidateNames = { "_config.butterfly.yml", "_config.butterfly.yaml" };

    public ThemeFeatureService(string blogRoot)
    {
        BlogRoot = blogRoot ?? string.Empty;
        ConfigPath = Locate(BlogRoot);
    }

    public string BlogRoot { get; }

    /// <summary>配置文件绝对路径；找不到时为 null。</summary>
    public string? ConfigPath { get; }

    public bool ConfigExists => ConfigPath is not null && File.Exists(ConfigPath);

    /// <summary>在博客根目录下找主题配置文件。</summary>
    public static string? Locate(string blogRoot)
    {
        if (string.IsNullOrWhiteSpace(blogRoot))
            return null;

        foreach (string name in CandidateNames)
        {
            string path = Path.Combine(blogRoot, name);
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    // ==================================================================
    // 读取
    // ==================================================================

    /// <summary>读出全部功能的当前值。任何异常都降级为「用默认值」，不阻断界面。</summary>
    public ThemeFeatureLoadResult Load()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<string>();

        if (!ConfigExists)
        {
            // 没有配置文件时，界面上仍按主题默认值展示，但明确告知无法保存
            foreach (var definition in ThemeFeatureCatalog.All)
                values[definition.Id] = definition.DefaultValue;

            return new ThemeFeatureLoadResult
            {
                Success = false,
                Message = "没有找到 _config.butterfly.yml。请确认这个目录确实是 Butterfly 主题的博客根目录。",
                Content = string.Empty,
                Values = values,
                MissingPaths = missing
            };
        }

        string content;
        try
        {
            content = File.ReadAllText(ConfigPath!);
        }
        catch (Exception ex)
        {
            foreach (var definition in ThemeFeatureCatalog.All)
                values[definition.Id] = definition.DefaultValue;

            return new ThemeFeatureLoadResult
            {
                Success = false,
                Message = $"读取主题配置失败：{ex.Message}",
                Content = string.Empty,
                Values = values,
                MissingPaths = missing
            };
        }

        foreach (var definition in ThemeFeatureCatalog.All)
        {
            if (!YamlPathEditor.Exists(content, definition.YamlPath))
            {
                values[definition.Id] = definition.DefaultValue;
                missing.Add(definition.YamlPath);
                continue;
            }

            string raw = YamlPathEditor.GetScalar(content, definition.YamlPath).Trim();
            values[definition.Id] = definition.Kind == ThemeFeatureKind.Switch
                ? NormalizeBool(raw, definition.DefaultValue)
                : raw;
        }

        return new ThemeFeatureLoadResult
        {
            Success = true,
            Message = string.Empty,
            Content = content,
            Values = values,
            MissingPaths = missing
        };
    }

    /// <summary>
    /// 把配置文件里的布尔写法统一成 true / false。
    /// YAML 里 true 也可能写成 yes / on / True，主题自己认，但界面只认两种状态。
    /// </summary>
    private static string NormalizeBool(string raw, string fallback)
    {
        if (raw.Length == 0)
            return fallback;

        if (raw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("on", StringComparison.OrdinalIgnoreCase))
            return "true";

        if (raw.Equals("false", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("no", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("off", StringComparison.OrdinalIgnoreCase))
            return "false";

        // 写成 true # 注释 这类形式时 GetScalar 已经剥掉注释；剩下的就当默认值处理
        return fallback;
    }

    // ==================================================================
    // 校验
    // ==================================================================

    /// <summary>
    /// 校验一组待保存的值。
    ///
    /// 分两级：
    /// · Errors —— 必须拦下来，写进去会让站点行为不可预期；
    /// · Warnings —— 允许保存，但用户需要知道「这样配了也不会生效」。
    /// </summary>
    public static ThemeValidationResult Validate(IReadOnlyDictionary<string, string> values)
    {
        var errors = new List<ThemeValidationIssue>();
        var warnings = new List<ThemeValidationIssue>();

        foreach (var definition in ThemeFeatureCatalog.All)
        {
            if (!values.TryGetValue(definition.Id, out string? value))
                continue;

            value ??= string.Empty;

            // 1) 枚举值必须落在允许集合里
            if (definition.Kind == ThemeFeatureKind.Choice &&
                !definition.Choices.Any(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add(new ThemeValidationIssue(definition.Id, string.Empty,
                    $"「{definition.Name}」的值「{value}」不是主题支持的选项。"));
                continue;
            }

            // 2) 父功能关闭时，子功能不应单独开启
            if (definition.DependsOn.Length > 0 &&
                ThemeFeatureCatalog.IsOn(definition, value) &&
                values.TryGetValue(definition.DependsOn, out string? parentValue))
            {
                var parent = ThemeFeatureCatalog.Find(definition.DependsOn);

                if (parent is not null && !ThemeFeatureCatalog.IsOn(parent, parentValue ?? string.Empty))
                {
                    errors.Add(new ThemeValidationIssue(definition.Id, string.Empty,
                        $"「{definition.Name}」依赖「{parent.Name}」，请先启用后者。"));
                }
            }
        }

        // 3) 评论系统：选了却缺关键配置，评论框会加载不出来
        if (values.TryGetValue("comments.use", out string? commentSystem))
        {
            string system = (commentSystem ?? string.Empty).Trim();

            if (system.Equals("Giscus", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string key in new[] { "giscus.repo", "giscus.repo_id", "giscus.category_id" })
                {
                    if (values.TryGetValue(key, out string? v) && string.IsNullOrWhiteSpace(v))
                    {
                        warnings.Add(new ThemeValidationIssue("comments.use", string.Empty,
                            "评论系统选了 Giscus，但 giscus 段的仓库信息不完整，评论框会显示不出来。" +
                            "可以到「配置管理」里补全。"));
                        break;
                    }
                }
            }
        }

        return new ThemeValidationResult(errors, warnings);
    }

    // ==================================================================
    // 写入
    // ==================================================================

    /// <summary>
    /// 保存改动的项。只写「与磁盘上的值不同」的键，未改动的行一个字节都不动。
    /// </summary>
    public ThemeFeatureSaveResult Save(
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string> original)
    {
        if (!ConfigExists)
            return ThemeFeatureSaveResult.Fail("没有找到 _config.butterfly.yml，无法保存。");

        var validation = Validate(values);
        if (validation.Errors.Count > 0)
        {
            var first = validation.Errors[0];
            return ThemeFeatureSaveResult.Fail(first.Message, first.FeatureId);
        }

        string content;
        try
        {
            content = File.ReadAllText(ConfigPath!);
        }
        catch (Exception ex)
        {
            return ThemeFeatureSaveResult.Fail($"读取主题配置失败：{ex.Message}");
        }

        var changed = new List<string>();
        string working = content;

        foreach (var definition in ThemeFeatureCatalog.All)
        {
            if (!values.TryGetValue(definition.Id, out string? newValue))
                continue;

            newValue ??= string.Empty;

            original.TryGetValue(definition.Id, out string? oldValue);
            oldValue ??= string.Empty;

            if (string.Equals(newValue, oldValue, StringComparison.Ordinal))
                continue;

            string before = working;
            working = YamlPathEditor.SetScalar(working, definition.YamlPath, newValue, raw: true);

            if (!string.Equals(before, working, StringComparison.Ordinal))
                changed.Add(definition.Name);
        }

        if (changed.Count == 0)
        {
            return ThemeFeatureSaveResult.Ok(
                "没有实际改动，未写入文件。", validation.Warnings, Array.Empty<string>());
        }

        // 改之前先备份：主题配置被改坏会让整个站点排版错乱，必须能退回去
        var config = new ConfigService(BlogRoot);
        string? backupPath = null;

        try
        {
            backupPath = config.Backup(ConfigPath!);
        }
        catch (Exception ex)
        {
            LogService.Warn($"备份主题配置失败：{ex.Message}");
        }

        try
        {
            config.Save(ConfigPath!, working);

            // 备份留在配置文件同目录，最多保留 10 份，避免越攒越多
            config.CleanOldBackups(ConfigPath!);
        }
        catch (Exception ex)
        {
            return ThemeFeatureSaveResult.Fail(
                $"写入失败：{ex.Message}" +
                (backupPath is null ? string.Empty : $"\n\n原文件已备份到：{backupPath}"));
        }

        string message = $"已保存 {changed.Count} 项改动，重新生成站点后生效。";

        return ThemeFeatureSaveResult.Ok(message, validation.Warnings, changed, backupPath);
    }
}

/// <summary>读取结果。</summary>
public sealed class ThemeFeatureLoadResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;

    /// <summary>配置文件原文，保存时用于比对「哪些行真的变了」。</summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>功能 Id → 当前值。</summary>
    public Dictionary<string, string> Values { get; init; } = new();

    /// <summary>配置文件里缺失的键，保存时会新建。</summary>
    public List<string> MissingPaths { get; init; } = new();
}

/// <summary>一条校验问题。</summary>
public sealed record ThemeValidationIssue(string FeatureId, string OptionKey, string Message);

/// <summary>校验汇总。</summary>
public sealed class ThemeValidationResult
{
    public ThemeValidationResult(IReadOnlyList<ThemeValidationIssue> errors, IReadOnlyList<ThemeValidationIssue> warnings)
    {
        Errors = errors;
        Warnings = warnings;
    }

    public IReadOnlyList<ThemeValidationIssue> Errors { get; }
    public IReadOnlyList<ThemeValidationIssue> Warnings { get; }

    public bool HasErrors => Errors.Count > 0;
}

/// <summary>保存结果。</summary>
public sealed class ThemeFeatureSaveResult
{
    public bool Success { get; private init; }
    public string Message { get; private init; } = string.Empty;

    /// <summary>出错的功能 Id，界面据此定位。</summary>
    public string? FeatureId { get; private init; }

    public IReadOnlyList<ThemeValidationIssue> Warnings { get; private init; } = Array.Empty<ThemeValidationIssue>();

    /// <summary>实际写入的功能名称。</summary>
    public IReadOnlyList<string> Changed { get; private init; } = Array.Empty<string>();

    /// <summary>备份文件路径（未备份时为 null）。</summary>
    public string? BackupPath { get; private init; }

    public static ThemeFeatureSaveResult Ok(
        string message,
        IReadOnlyList<ThemeValidationIssue> warnings,
        IReadOnlyList<string> changed,
        string? backupPath = null) => new()
    {
        Success = true,
        Message = message,
        Warnings = warnings,
        Changed = changed,
        BackupPath = backupPath
    };

    public static ThemeFeatureSaveResult Fail(string message, string? featureId = null) => new()
    {
        Success = false,
        Message = message,
        FeatureId = featureId
    };
}
