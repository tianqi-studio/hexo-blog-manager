using System.Windows;
using System.Windows.Controls;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace HexoBlogManager.Views;

/// <summary>
/// 说说管理页：列表 + 搜索 + 新建 / 编辑 / 删除。
///
/// 数据流：
/// ShuoshuoService.Load() → _allItems（按时间倒序）→ ApplyFilter() 过滤 → 绑定到 DataGrid
///
/// 每次改动都「先算新列表、写盘成功、再替换内存」，
/// 这样写盘失败时界面不会显示一个其实没保存进去的结果。
/// </summary>
public partial class ShuoshuoView : UserControl
{
    private readonly List<ShuoshuoItem> _allItems = new();

    private ShuoshuoService? _service;
    private string? _blogRoot;

    private bool _initialized;
    private bool _loading;

    /// <summary>调试用：页面加载后自动打开编辑窗口（配合 --screenshot 验证布局）。</summary>
    public static bool DebugOpenEditor { get; set; }

    private bool _debugEditorShown;

    public ShuoshuoView()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        // 切换博客后要重新指向新博客的数据文件
        BlogContext.Instance.SiteConnected += OnSiteConnected;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;

        await ReloadAsync(showError: true);
    }

    private void OnSiteConnected(object? sender, BlogSiteInfo site)
    {
        Dispatcher.Invoke(() =>
        {
            if (_initialized)
                _ = ReloadAsync(showError: false);
        });
    }

    // ==================================================================
    // 读取
    // ==================================================================

    private async Task ReloadAsync(bool showError)
    {
        if (_loading) return;
        _loading = true;

        TxtBusy.Visibility = Visibility.Visible;

        try
        {
            var site = BlogContext.Instance.CurrentSite
                       ?? await BlogContext.Instance.EnsureSiteAsync();

            if (site is null)
            {
                _allItems.Clear();
                _service = null;
                _blogRoot = null;
                ApplyFilter();
                ShowEmptyState("还没有连接博客目录。\n请先在左侧「站点与目录」里选择一个 Hexo 博客，\n再回到这里管理说说。");
                return;
            }

            _blogRoot = site.RootPath;
            _service = new ShuoshuoService(site.RootPath);

            var service = _service;
            var (items, warnings) = await Task.Run(() =>
            {
                var loaded = service.Load(out var w);
                return (loaded, w);
            });

            _allItems.Clear();
            _allItems.AddRange(items);

            ApplyFilter(warnings);
        }
        catch (Exception ex)
        {
            if (showError)
                ShowMessage($"读取说说失败：\n{ex.Message}\n\n" +
                            "常见原因：\n· source/_data 没有读取权限\n· shuoshuo.yml 格式严重损坏",
                    "出错了", MessageBoxImage.Error);
        }
        finally
        {
            _loading = false;
            TxtBusy.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>按搜索词过滤并刷新表格。说说固定按时间倒序（与站点展示顺序一致）。</summary>
    private void ApplyFilter(List<string>? warnings = null)
    {
        string keyword = (SearchBox.Text ?? string.Empty).Trim();

        var filtered = _allItems
            .Where(i => Matches(i, keyword))
            .OrderByDescending(i => i.Date)
            .ToList();

        ShuoshuoGrid.ItemsSource = filtered;

        int totalWords = _allItems.Sum(i => i.WordCount);

        string summary;
        if (_service is null)
        {
            summary = "未连接博客";
        }
        else if (_allItems.Count == 0)
        {
            summary = _service.Exists ? "数据文件是空的" : "还没有数据文件";
        }
        else if (keyword.Length > 0)
        {
            summary = $"共 {_allItems.Count} 条 · 匹配 {filtered.Count} 条";
        }
        else
        {
            summary = $"共 {_allItems.Count} 条说说 · 合计 {totalWords:N0} 字 · 双击行可直接编辑";
        }

        // 解析警告要显式说出来：坏行被跳过时，用户会以为「我明明写了一条」
        if (warnings is { Count: > 0 })
        {
            summary += $" · {warnings.Count} 处需要注意（悬停查看）";
            TxtCount.Foreground = (System.Windows.Media.Brush)FindResource("Brush.Danger");
            TxtCount.ToolTip = string.Join("\n", warnings.Take(10));
        }
        else
        {
            TxtCount.Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextTertiary");
            TxtCount.ToolTip = null;
        }

        TxtCount.Text = summary;

        if (TxtPageDesc is not null && _service is not null)
        {
            TxtPageDesc.Text = $"管理 {_service.DataFilePath} 里的碎碎念。双击任意一行可直接编辑。";
            TxtPageDesc.ToolTip = _service.DataFilePath;
        }

        // 空状态：区分「文件不存在」与「文件存在但没有条目」，两种情况该做的事不一样
        if (_allItems.Count == 0 && keyword.Length == 0)
        {
            if (_service is null)
            {
                // 未连接的提示已经在 ReloadAsync 里设过了
            }
            else if (!_service.Exists)
            {
                ShowEmptyState(
                    "还没有说说数据文件。\n\n" +
                    "点右上角「新建说说」会自动创建 source/_data/shuoshuo.yml，\n" +
                    "并写入第一条内容。");
            }
            else
            {
                ShowEmptyState("数据文件里还没有内容。\n点右上角「新建说说」写第一条。");
            }
        }
        else
        {
            EmptyPanel.Visibility = Visibility.Collapsed;
        }

        MaybeOpenDebugEditor();
    }

    /// <summary>调试专用：按启动参数自动打开第一条的编辑窗口，只在首次加载后触发一次。</summary>
    private void MaybeOpenDebugEditor()
    {
        if (_debugEditorShown || !DebugOpenEditor)
            return;

        if (_allItems.Count == 0 || ShuoshuoGrid.Items.Count == 0)
            return;

        _debugEditorShown = true;

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            DebugOpenEditor = false;
            ShuoshuoGrid.SelectedIndex = 0;
            EditSelected();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private static bool Matches(ShuoshuoItem item, string keyword)
    {
        if (keyword.Length == 0)
            return true;

        return item.Content.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || item.Author.Contains(keyword, StringComparison.OrdinalIgnoreCase)
            || item.Tags.Any(t => t.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private void ShowEmptyState(string message)
    {
        TxtEmpty.Text = message;
        EmptyPanel.Visibility = Visibility.Visible;
    }

    // ==================================================================
    // 交互
    // ==================================================================

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initialized) return;

        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ApplyFilter();
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        _ = ReloadAsync(showError: true);
    }

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null || _blogRoot is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        try
        {
            var (author, avatar) = _service.SuggestDefaults();

            var dialog = new ShuoshuoEditorWindow(_blogRoot, null, author, avatar)
            {
                Owner = Window.GetWindow(this)
            };

            if (dialog.ShowDialog() != true)
                return;

            var next = _allItems.ToList();
            next.Add(dialog.Result);
            next = next.OrderByDescending(i => i.Date).ToList();

            if (!Persist(next))
                return;

            _allItems.Clear();
            _allItems.AddRange(next);
            ApplyFilter();
            TxtCount.Text = $"已添加一条说说（{dialog.Result.Date:yyyy-MM-dd HH:mm}）";
        }
        catch (Exception ex)
        {
            ShowMessage($"新建说说失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    private void BtnEdit_Click(object sender, RoutedEventArgs e) => EditSelected();

    private void ShuoshuoGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => EditSelected();

    private void EditSelected()
    {
        if (_service is null || _blogRoot is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        if (ShuoshuoGrid.SelectedItem is not ShuoshuoItem selected)
        {
            ShowMessage("请先在列表里选中一条说说。", "提示", MessageBoxImage.Information);
            return;
        }

        try
        {
            int index = _allItems.IndexOf(selected);
            if (index < 0)
            {
                ShowMessage("这条说说已经不在列表里了，请点「刷新」后重试。", "提示", MessageBoxImage.Information);
                return;
            }

            var (author, avatar) = _service.SuggestDefaults();

            var dialog = new ShuoshuoEditorWindow(_blogRoot, selected, author, avatar)
            {
                Owner = Window.GetWindow(this)
            };

            if (dialog.ShowDialog() != true)
                return;

            var next = _allItems.ToList();
            next[index] = dialog.Result;
            next = next.OrderByDescending(i => i.Date).ToList();

            if (!Persist(next))
                return;

            _allItems.Clear();
            _allItems.AddRange(next);
            ApplyFilter();
            TxtCount.Text = "已保存修改";
        }
        catch (Exception ex)
        {
            ShowMessage($"保存修改失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    private void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        if (ShuoshuoGrid.SelectedItem is not ShuoshuoItem selected)
        {
            ShowMessage("请先在列表里选中要删除的说说。", "提示", MessageBoxImage.Information);
            return;
        }

        string message =
            "确定要删除这条说说吗？\n\n" +
            $"{selected.Date:yyyy-MM-dd HH:mm}\n" +
            $"{selected.Summary}\n\n" +
            "会从 source/_data/shuoshuo.yml 里移除这一条，重新生成后线上才会消失。\n" +
            "删除前会自动备份整个数据文件，可以从 .hexo-manager/backups/shuoshuo 里找回。";

        var owner = Window.GetWindow(this);
        var result = owner is null
            ? MessageBox.Show(message, "删除说说", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, "删除说说", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
            return;

        try
        {
            var next = _allItems.Where(i => !ReferenceEquals(i, selected)).ToList();

            if (!Persist(next))
                return;

            _allItems.Clear();
            _allItems.AddRange(next);
            ApplyFilter();
            TxtCount.Text = "已删除 1 条说说（数据文件已备份）";
        }
        catch (Exception ex)
        {
            ShowMessage($"删除失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    /// <summary>写盘。成功返回 true；失败时弹窗并把原因说清楚，调用方不应更新内存列表。</summary>
    private bool Persist(List<ShuoshuoItem> items)
    {
        if (_service is null)
            return false;

        try
        {
            _service.Save(items);
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            ShowMessage($"没有写入权限，保存失败：\n{ex.Message}\n\n路径：{_service.DataFilePath}",
                "保存失败", MessageBoxImage.Error);
            return false;
        }
        catch (Exception ex)
        {
            ShowMessage($"写入 {_service.DataFilePath} 失败：\n{ex.Message}\n\n" +
                        "如果文件正被其他编辑器占用，请关闭后再试。",
                "保存失败", MessageBoxImage.Error);
            return false;
        }
    }

    // ==================================================================
    // 供主窗口转发快捷键
    // ==================================================================

    /// <summary>Ctrl+F：聚焦搜索框。</summary>
    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Ctrl+N：新建说说。</summary>
    public void StartNew() => BtnNew_Click(this, new RoutedEventArgs());

    /// <summary>F5：重新读取。</summary>
    public void RefreshList() => _ = ReloadAsync(showError: true);

    // ==================================================================
    // 小工具
    // ==================================================================

    private void ShowMessage(string text, string caption, MessageBoxImage icon)
    {
        var owner = Window.GetWindow(this);
        if (owner is not null)
            MessageBox.Show(owner, text, caption, MessageBoxButton.OK, icon);
        else
            MessageBox.Show(text, caption, MessageBoxButton.OK, icon);
    }
}
