using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace HexoBlogManager.Views;

/// <summary>
/// Butterfly 主题功能面板。
///
/// 交互约定：
/// · 所有改动先留在内存，点「保存更改」才写回 _config.butterfly.yml ——
///   主题配置一旦改错，整站排版都会乱，不适合「拨一下就生效」。
/// · 保存前会自动备份原文件，并把备份路径告诉用户。
/// · 父功能关闭时子项置灰并说明被谁挡住；绕过界面直接保存也会被服务层拦下。
/// · 校验失败时把对应卡片描红并滚动过去，同时在底部说明具体原因。
/// </summary>
public partial class FeaturesView : UserControl
{
    private readonly List<ThemeFeatureRow> _rows = new();
    private List<ThemeFeatureGroupModel> _groups = new();

    /// <summary>读取时的值，用于判断哪些项真的被改了。</summary>
    private Dictionary<string, string> _original = new(StringComparer.Ordinal);

    private ThemeFeatureService? _service;
    private bool _initialized;

    /// <summary>截图/自动化模式：不弹模态框。</summary>
    public static bool SuppressDialogs { get; set; }

    /// <summary>调试用：加载后制造「关闭态 / 被父项挡住」两种情况，便于截图检查布局。</summary>
    public static bool DebugDemo { get; set; }

    public FeaturesView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>页面上是否有未保存的改动，主窗口切页前会查。</summary>
    public bool HasPendingEdits => IsDirty();

    // ==================================================================
    // 加载
    // ==================================================================

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            _initialized = true;
            Reload();
            return;
        }

        // 切回本页：没有未保存改动就重新读，反映「配置管理」页里刚改过的值
        if (!HasPendingEdits)
            Reload();
        else
            UpdateStatus();
    }

    private void Reload()
    {
        string? root = BlogContext.Instance.CurrentBlogPath;

        // 还没在「站点与目录」里连接过时，退回上次保存的路径：
        // 只要目录还在、主题配置也找得到，就直接用，省得用户为了改个开关先绕一圈。
        if (string.IsNullOrWhiteSpace(root))
        {
            string? saved = BlogContext.Instance.SavedBlogPath;

            if (!string.IsNullOrWhiteSpace(saved) &&
                Directory.Exists(saved) &&
                ThemeFeatureService.Locate(saved) is not null)
            {
                root = saved;
            }
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            _service = null;
            ShowEmpty("还没有连接博客目录。请先到「站点与目录」选择一个使用 Butterfly 主题的博客根目录。");
            TxtConfigPath.Text = "未连接博客";
            return;
        }

        _service = new ThemeFeatureService(root);
        TxtConfigPath.Text = _service.ConfigPath ?? Path.Combine(root, "_config.butterfly.yml") + "（未找到）";
        TxtConfigPath.ToolTip = _service.ConfigPath ?? "博客根目录下没有找到 _config.butterfly.yml";

        var result = _service.Load();

        if (!result.Success)
        {
            ShowEmpty(result.Message);
            return;
        }

        HideEmpty();

        _original = new Dictionary<string, string>(result.Values, StringComparer.Ordinal);

        foreach (var row in _rows)
            row.PropertyChanged -= OnRowChanged;

        _rows.Clear();
        _rows.AddRange(ThemeFeatureRowFactory.Build(result.Values, result.MissingPaths));

        foreach (var row in _rows)
            row.PropertyChanged += OnRowChanged;

        _groups = ThemeFeatureRowFactory.Group(_rows);
        GroupList.ItemsSource = _groups;

        UpdateStatus();

        if (DebugDemo)
            ApplyDemoState();
    }

    private void ShowEmpty(string message)
    {
        PanelEmpty.Visibility = Visibility.Visible;
        ScrollHost.Visibility = Visibility.Collapsed;
        TxtEmptyHint.Text = message;
        GroupList.ItemsSource = null;
        SetStatus("无法读取主题配置。", isError: true);
        TxtHint.Text = string.Empty;
        BtnSave.IsEnabled = false;
        BtnDiscard.IsEnabled = false;
    }

    private void HideEmpty()
    {
        PanelEmpty.Visibility = Visibility.Collapsed;
        ScrollHost.Visibility = Visibility.Visible;
    }

    // ==================================================================
    // 变更追踪
    // ==================================================================

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 纯展示属性，不影响「是否已修改」
        if (e.PropertyName is nameof(ThemeFeatureRow.HasError)
            or nameof(ThemeFeatureRow.IsBlocked)
            or nameof(ThemeFeatureRow.BlockedBy))
            return;

        // 一个开关可能连带影响子项可用性，每次改动都重算一遍
        ThemeFeatureRowFactory.ApplyDependencies(_rows);

        foreach (var group in _groups)
            group.RefreshSummary();

        UpdateStatus();
    }

    private bool IsDirty()
    {
        foreach (var row in _rows)
        {
            string saved = _original.TryGetValue(row.Definition.Id, out string? v) ? v : string.Empty;

            if (!string.Equals(row.Value, saved, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private int CountChanged() =>
        _rows.Count(r =>
            !string.Equals(
                r.Value,
                _original.TryGetValue(r.Definition.Id, out string? v) ? v : string.Empty,
                StringComparison.Ordinal));

    private void UpdateStatus()
    {
        int on = _rows.Count(r => r.IsOn);
        bool dirty = IsDirty();

        if (dirty)
            SetStatus($"有 {CountChanged()} 项未保存的修改 —— 点右下角「保存更改」后才会写入配置文件。",
                      isError: false, isWarning: true);
        else
            SetStatus("与配置文件一致，没有未保存的改动。", isError: false);

        TxtHint.Text = $"{_rows.Count} 项功能 · {on} 项已启用 · {_rows.Count - on} 项已关闭";

        BtnSave.IsEnabled = dirty;
        BtnDiscard.IsEnabled = dirty;
    }

    private void SetStatus(string text, bool isError, bool isWarning = false)
    {
        TxtStatus.Text = text;

        TxtStatus.Foreground = isError
            ? (Brush)FindResource("Brush.Danger")
            : isWarning
                ? (Brush)FindResource("Brush.Warning")
                : (Brush)FindResource("Brush.TextTertiary");
    }

    // ==================================================================
    // 交互
    // ==================================================================

    private void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle || toggle.DataContext is not ThemeFeatureRow row)
            return;

        // 被父项挡住时控件本来是禁用的；这里兜底一次，避免样式异常时静默无反应
        if (row.IsBlocked)
        {
            toggle.IsChecked = row.IsOn;

            ShowInfo(
                $"「{row.Name}」需要先启用「{row.BlockedBy}」。\n\n" +
                "父级功能关着的时候，单独打开这一项在页面上不会生效。",
                "无法单独启用");
            return;
        }

        row.SetOn(toggle.IsChecked == true);
    }

    private void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowInfo("还没有连接博客，无法保存。", "无法保存");
            return;
        }

        foreach (var row in _rows)
            row.HasError = false;

        var values = _rows.ToDictionary(r => r.Definition.Id, r => r.Value, StringComparer.Ordinal);
        var result = _service.Save(values, _original);

        if (!result.Success)
        {
            var target = _rows.FirstOrDefault(r => r.Definition.Id == result.FeatureId);
            if (target is not null)
            {
                target.HasError = true;
                ScrollTo(target);
            }

            SetStatus(result.Message.Replace('\n', ' '), isError: true);
            ShowInfo(result.Message, "无法保存这项设置");
            return;
        }

        // 保存成功后以磁盘为准重新读一遍：写回时可能顺手补了缺失的键
        Reload();
        SetStatus(result.Message, isError: false);

        if (result.Warnings.Count > 0)
        {
            string text = string.Join("\n\n", result.Warnings.Select(w => "· " + w.Message));
            TxtHint.Text = "已保存，但有需要注意的地方：" + result.Warnings[0].Message;
            ShowInfo("配置已保存，不过有一处需要你确认：\n\n" + text, "已保存，有提示");
            return;
        }

        if (!SuppressDialogs)
        {
            string backup = result.BackupPath is null
                ? string.Empty
                : $"\n\n原文件已备份到：\n{result.BackupPath}";

            MessageBox.Show(Window.GetWindow(this),
                result.Message + backup, "保存成功",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BtnDiscard_Click(object sender, RoutedEventArgs e)
    {
        if (!IsDirty())
            return;

        if (!SuppressDialogs)
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                "放弃本次未保存的修改？\n\n界面会恢复成配置文件里的当前值。",
                "放弃修改", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes)
                return;
        }

        Reload();
        SetStatus("已放弃未保存的修改。", isError: false);
    }

    private void BtnReload_Click(object sender, RoutedEventArgs e)
    {
        if (IsDirty() && !SuppressDialogs)
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                "重新读取会丢弃未保存的修改，继续吗？",
                "重新读取", MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes)
                return;
        }

        Reload();
    }

    // ==================================================================
    // 调试
    // ==================================================================

    /// <summary>
    /// 调试用：摆出两种形态——关闭态（看橙色影响提示）、
    /// 父项关闭导致子项被挡（看提示与禁用）。只改内存，不落盘。
    /// </summary>
    private void ApplyDemoState()
    {
        var aside = _rows.FirstOrDefault(r => r.Definition.Id == "aside.enable");
        if (aside is not null)
            aside.SetOn(false);

        var preloader = _rows.FirstOrDefault(r => r.Definition.Id == "preloader.enable");
        if (preloader is not null)
            preloader.SetOn(true);

        UpdateStatus();

        // 滚到评论系统：这一屏能同时看到枚举型下拉框与「被挡住」的卡片
        var anchor = _rows.FirstOrDefault(r => r.Definition.Id == "comments.use");
        if (anchor is not null)
            ScrollTo(anchor);
    }

    // ==================================================================
    // 辅助
    // ==================================================================

    private void ScrollTo(ThemeFeatureRow row)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var card = FindCard(this, row);
            card?.BringIntoView();
        }), DispatcherPriority.Loaded);
    }

    private static FrameworkElement? FindCard(DependencyObject root, ThemeFeatureRow row)
    {
        if (root is FrameworkElement element &&
            element.Name == "CardRoot" &&
            ReferenceEquals(element.DataContext, row))
        {
            return element;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindCard(VisualTreeHelper.GetChild(root, i), row);
            if (found is not null)
                return found;
        }

        return null;
    }

    private void ShowInfo(string message, string title)
    {
        if (SuppressDialogs)
            return;

        MessageBox.Show(Window.GetWindow(this), message, title,
            MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
