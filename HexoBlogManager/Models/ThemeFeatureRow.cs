using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using HexoBlogManager.Services;

namespace HexoBlogManager.Models;

/// <summary>
/// 主题功能页面上的一行。
///
/// 只负责「把值摆到界面」和「接住用户的修改」，不碰文件。
/// 落盘统一由 <see cref="ThemeFeatureService"/> 在用户点保存时完成，
/// 这样中途改错可以整页放弃，不会在配置文件里留下半套改动。
/// </summary>
public sealed class ThemeFeatureRow : INotifyPropertyChanged
{
    private string _value;
    private bool _isBlocked;
    private bool _hasError;
    private string _blockedBy = string.Empty;

    public ThemeFeatureRow(ThemeFeatureDefinition definition, string value, bool isMissing)
    {
        Definition = definition;
        _value = value ?? string.Empty;
        IsMissing = isMissing;
    }

    public ThemeFeatureDefinition Definition { get; }

    public string Name => Definition.Name;

    public string Description => Definition.Description;

    public string Hint => Definition.Hint;

    public bool HasHint => Definition.Hint.Length > 0;

    public bool IsSwitch => Definition.Kind == ThemeFeatureKind.Switch;

    public bool IsChoice => Definition.Kind == ThemeFeatureKind.Choice;

    /// <summary>枚举型的候选项，直接给 ComboBox 用。</summary>
    public IReadOnlyList<ThemeChoice> Choices => Definition.Choices;

    /// <summary>配置文件里原本没有这个键，保存时会新建。</summary>
    public bool IsMissing { get; }

    /// <summary>当前值（未保存）。开关型是 "true" / "false"，枚举型是选项原值。</summary>
    public string Value
    {
        get => _value;
        set
        {
            string next = value ?? string.Empty;
            if (_value == next) return;

            _value = next;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOn));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(ShowImpact));
        }
    }

    /// <summary>是否处于「开启」状态。枚举型看值是否非空。</summary>
    public bool IsOn => ThemeFeatureCatalog.IsOn(Definition, _value);

    /// <summary>状态标签文字：已启用 / 已关闭 / 具体选项名。</summary>
    public string StatusText => ThemeFeatureCatalog.DescribeValue(Definition, _value);

    /// <summary>关闭时是否展示「关掉会怎样」。</summary>
    public bool ShowImpact => !IsOn && Definition.ImpactWhenOff.Length > 0;

    public string ImpactText => Definition.ImpactWhenOff;

    /// <summary>父功能没开，本项不可单独设置。</summary>
    public bool IsBlocked
    {
        get => _isBlocked;
        set
        {
            if (_isBlocked == value) return;
            _isBlocked = value;
            OnPropertyChanged();
        }
    }

    /// <summary>被哪一项挡住，用于提示文案。</summary>
    public string BlockedBy
    {
        get => _blockedBy;
        set
        {
            if (_blockedBy == value) return;
            _blockedBy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BlockedHint));
        }
    }

    /// <summary>被挡住时给用户看的完整说明。</summary>
    public string BlockedHint => _blockedBy.Length == 0
        ? string.Empty
        : $"需要先启用「{_blockedBy}」，否则单独打开这一项在页面上不会生效。";

    /// <summary>校验失败时描红。</summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value) return;
            _hasError = value;
            OnPropertyChanged();
        }
    }

    /// <summary>控件是否可用：既要没被父项挡住，也要不是只读的。</summary>
    public bool IsInteractive => !_isBlocked;

    /// <summary>把开关拨到指定状态（只对开关型有效）。</summary>
    public void SetOn(bool on)
    {
        if (!IsSwitch)
            return;

        Value = on ? "true" : "false";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>按分组聚合后的展示单元。</summary>
public sealed class ThemeFeatureGroupModel : INotifyPropertyChanged
{
    public ThemeFeatureGroupModel(ThemeFeatureGroup group, IReadOnlyList<ThemeFeatureRow> items)
    {
        Group = group;
        Items = items;
    }

    public ThemeFeatureGroup Group { get; }

    public string Title => ThemeFeatureDefinition.GroupName(Group);

    public IReadOnlyList<ThemeFeatureRow> Items { get; }

    public string Summary
    {
        get
        {
            int on = Items.Count(i => i.IsOn);
            return $"{Items.Count} 项 · {on} 项已启用";
        }
    }

    /// <summary>
    /// 子项状态变了要让标题旁的计数跟着变。
    /// 不重建 ItemsSource 是刻意的：重建会丢掉滚动位置和输入焦点。
    /// </summary>
    public void RefreshSummary() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Summary)));

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// 从定义 + 配置值构造整页的行模型。
/// 抽成静态方法，自检可以直接覆盖映射与依赖联动，不用启动界面。
/// </summary>
public static class ThemeFeatureRowFactory
{
    public static List<ThemeFeatureRow> Build(
        IReadOnlyDictionary<string, string> values,
        IReadOnlyCollection<string> missingPaths)
    {
        var rows = new List<ThemeFeatureRow>();

        foreach (var definition in ThemeFeatureCatalog.All)
        {
            string value = values.TryGetValue(definition.Id, out string? v)
                ? v
                : definition.DefaultValue;

            bool missing = missingPaths.Contains(definition.YamlPath);
            rows.Add(new ThemeFeatureRow(definition, value, missing));
        }

        ApplyDependencies(rows);
        return rows;
    }

    /// <summary>
    /// 重算依赖状态：父功能关闭时，子功能置灰并说明被谁挡住。
    /// 每次有值变化都要重算，否则关掉「侧栏」后下面的卡片仍然可点。
    /// </summary>
    public static void ApplyDependencies(IReadOnlyList<ThemeFeatureRow> rows)
    {
        var map = rows.ToDictionary(r => r.Definition.Id, StringComparer.Ordinal);

        foreach (var row in rows)
        {
            string parentId = row.Definition.DependsOn;

            if (parentId.Length == 0)
            {
                row.IsBlocked = false;
                row.BlockedBy = string.Empty;
                continue;
            }

            if (!map.TryGetValue(parentId, out var parent))
            {
                row.IsBlocked = false;
                row.BlockedBy = string.Empty;
                continue;
            }

            row.IsBlocked = !parent.IsOn;
            row.BlockedBy = parent.Name;
        }
    }

    /// <summary>按分组聚合，分组顺序固定。</summary>
    public static List<ThemeFeatureGroupModel> Group(IEnumerable<ThemeFeatureRow> rows) =>
        rows.GroupBy(r => r.Definition.Group)
            .OrderBy(g => ThemeFeatureDefinition.GroupOrder(g.Key))
            .Select(g => new ThemeFeatureGroupModel(g.Key, g.ToList()))
            .ToList();
}
