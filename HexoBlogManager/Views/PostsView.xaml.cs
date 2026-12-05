using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace HexoBlogManager.Views;

/// <summary>
/// 内容管理页：文章 / 草稿 / 页面三类内容的列表、搜索、排序、批量操作。
///
/// 数据流：
/// PostService.LoadAll(kind) → _allPosts（全量缓存）→ ApplyFilter() 过滤+排序 → 绑定到 DataGrid
/// 每次增删改之后重新扫描一遍，保证与磁盘一致（内容数量级通常是几十到几百，重扫很快）。
///
/// 排序状态、上次查看的类型都记在 settings.json 里，下次打开保持一致。
/// </summary>
public partial class PostsView : UserControl
{
    private readonly List<PostMeta> _allPosts = new();
    private readonly SettingsService _settings = new();

    private PostService? _service;
    private string? _blogRoot;

    private PostKind _kind = PostKind.Post;
    private string _sortColumn = "date";
    private bool _sortAscending;

    private bool _initialized;
    private bool _loading;

    /// <summary>当前列表的正文总字数，用于底部汇总（只算一次，避免每次过滤都遍历全文）。</summary>
    private int _totalWords;

    /// <summary>调试用：页面加载后自动打开批量修改窗口（配合 --screenshot 验证布局）。</summary>
    public static bool DebugOpenBatch { get; set; }

    /// <summary>调试用：页面加载后自动打开标签管理窗口。</summary>
    public static bool DebugOpenTags { get; set; }

    private bool _debugWindowShown;

    public PostsView()
    {
        InitializeComponent();
        Loaded += OnLoaded;

        // 用户在「站点与目录」里切换了博客后，本页要跟着刷新
        BlogContext.Instance.SiteConnected += OnSiteConnected;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;

        RestoreSortState();
        await ReloadAsync(showError: true);
    }

    /// <summary>从设置里恢复上次的排序列与方向。</summary>
    private void RestoreSortState()
    {
        try
        {
            var settings = _settings.Load();
            if (!string.IsNullOrWhiteSpace(settings.PostsSortColumn))
                _sortColumn = settings.PostsSortColumn.ToLowerInvariant();

            _sortAscending = settings.PostsSortAscending;
        }
        catch
        {
            // 读不到就用默认：按日期倒序
            _sortColumn = "date";
            _sortAscending = false;
        }
    }

    private void SaveSortState()
    {
        try
        {
            _settings.UpdateSettings(s =>
            {
                s.PostsSortColumn = _sortColumn;
                s.PostsSortAscending = _sortAscending;
            }, out _);
        }
        catch
        {
            // 排序偏好存不住不影响使用
        }
    }

    private void OnSiteConnected(object? sender, BlogSiteInfo site)
    {
        // 事件理论上在 UI 线程，稳妥起见还是切一下
        Dispatcher.Invoke(() =>
        {
            if (_initialized)
                _ = ReloadAsync(showError: false);
        });
    }

    // ==================================================================
    // 数据加载
    // ==================================================================

    private async Task ReloadAsync(bool showError)
    {
        if (_loading) return;
        _loading = true;

        TxtBusy.Visibility = Visibility.Visible;

        try
        {
            // 用户如果直接打开本页（没经过站点页），先补一次站点校验
            var site = BlogContext.Instance.CurrentSite
                       ?? await BlogContext.Instance.EnsureSiteAsync();

            if (site is null)
            {
                ClearList();
                ShowEmptyState("还没有连接博客目录。\n请先在左侧「站点与目录」里选择一个 Hexo 博客，\n再回到这里就能看到内容列表。");
                return;
            }

            _blogRoot = site.RootPath;
            _service = new PostService(site.RootPath);

            // 文件 IO 放到线程池，几百篇内容也不会卡界面
            var kind = _kind;
            var posts = await Task.Run(() => _service.LoadAll(kind));

            _allPosts.Clear();
            _allPosts.AddRange(posts);

            _totalWords = posts.Sum(p => p.WordCount);

            ApplyFilter();
        }
        catch (Exception ex)
        {
            if (showError)
                ShowMessage($"读取内容列表失败：\n{ex.Message}\n\n" +
                            "常见原因：\n· source 目录没有读取权限\n· 目录被其他程序独占",
                    "出错了", MessageBoxImage.Error);
        }
        finally
        {
            _loading = false;
            TxtBusy.Visibility = Visibility.Collapsed;
        }
    }

    private void ClearList()
    {
        _allPosts.Clear();
        _service = null;
        _blogRoot = null;
        _totalWords = 0;
        ApplyFilter();
    }

    /// <summary>按当前搜索词过滤、排序并刷新表格。</summary>
    private void ApplyFilter()
    {
        string keyword = SearchBox.Text ?? string.Empty;

        var filtered = SortPosts(_allPosts.Where(p => p.Matches(keyword))).ToList();
        PostsGrid.ItemsSource = filtered;

        UpdateSortGlyphs();

        bool searching = keyword.Trim().Length > 0;

        string summary;
        if (_allPosts.Count == 0)
        {
            summary = KindName + "列表为空";
        }
        else if (searching)
        {
            summary = $"共 {_allPosts.Count} {KindUnit}{KindName} · 匹配 {filtered.Count} {KindUnit}";
        }
        else
        {
            summary = $"共 {_allPosts.Count} {KindUnit}{KindName} · 合计 {_totalWords:N0} 字 · 双击行可直接编辑";
        }

        // 读取失败的文件不会出现在列表里，必须显式说一声，
        // 否则用户只会觉得「我明明有 30 篇，怎么只显示 29 篇」
        int skipped = _service?.LastSkippedFiles.Count ?? 0;

        if (skipped > 0)
        {
            summary += $" · {skipped} 个文件读取失败（悬停查看路径）";
            TxtCount.Foreground = (System.Windows.Media.Brush)FindResource("Brush.Danger");
            TxtCount.ToolTip = string.Join("\n", _service!.LastSkippedFiles.Take(10));
        }
        else
        {
            TxtCount.Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextTertiary");
            TxtCount.ToolTip = null;
        }

        TxtCount.Text = summary;

        // 多选相关的按钮可用性
        UpdateBatchButtonState();

        if (_allPosts.Count == 0)
            ShowEmptyState(EmptyHint());
        else
            EmptyPanel.Visibility = Visibility.Collapsed;

        MaybeOpenDebugWindow();
    }

    /// <summary>
    /// 调试专用：按启动参数自动弹出批量修改 / 标签管理窗口。
    /// 只在第一次列表加载完成后触发一次，正常使用不会走到这里。
    /// </summary>
    private void MaybeOpenDebugWindow()
    {
        if (_debugWindowShown)
            return;

        if (!DebugOpenBatch && !DebugOpenTags)
            return;

        if (_allPosts.Count == 0)
            return;

        _debugWindowShown = true;

        // 等布局稳定再弹，否则截出来的子窗口尺寸可能不对
        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DebugOpenBatch)
            {
                DebugOpenBatch = false;
                PostsGrid.SelectAll();
                BtnBatch_Click(this, new RoutedEventArgs());
            }
            else
            {
                DebugOpenTags = false;
                OpenTagManager();
            }
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private string KindName => _kind switch
    {
        PostKind.Draft => "草稿",
        PostKind.Page => "页面",
        _ => "文章"
    };

    /// <summary>
    /// 量词。文章与草稿按「篇」数，页面按「个」数 ——
    /// 「共 6 个文章」「6 篇文章」在中文里读起来差别很大，界面文字也要跟着对。
    /// </summary>
    private string KindUnit => _kind == PostKind.Page ? "个" : "篇";

    /// <summary>空列表时的引导文案，按类型区分——让用户知道该去哪建。</summary>
    private string EmptyHint() => _kind switch
    {
        PostKind.Draft =>
            "source/_drafts 下还没有草稿。\n草稿不会出现在站点上，写完后在「更多 → 发布草稿」里转到正式文章。",
        PostKind.Page =>
            "source 下还没有独立页面。\n常见的有 about（关于）页面，新建后会保存为 source/名称/index.md。",
        _ =>
            "source/_posts 下还没有文章。\n点击右上角「新建」开始写第一篇。"
    };

    // ==================================================================
    // 排序
    // ==================================================================

    private IEnumerable<PostMeta> SortPosts(IEnumerable<PostMeta> source)
    {
        // 文本列单独处理：用 CurrentCultureIgnoreCase 比较，中文才不会排得乱七八糟
        bool isTextColumn = _sortColumn is "title" or "tagsdisplay" or "categoriesdisplay" or "filename";

        IOrderedEnumerable<PostMeta> ordered;

        if (isTextColumn)
        {
            Func<PostMeta, string> textKey = _sortColumn switch
            {
                "title" => p => p.Title,
                "tagsdisplay" => p => p.TagsDisplay,
                "categoriesdisplay" => p => p.CategoriesDisplay,
                _ => p => p.FileName
            };

            ordered = _sortAscending
                ? source.OrderBy(textKey, StringComparer.CurrentCultureIgnoreCase)
                : source.OrderByDescending(textKey, StringComparer.CurrentCultureIgnoreCase);
        }
        else
        {
            Func<PostMeta, object?> key = _sortColumn switch
            {
                "updated" => p => p.Updated ?? DateTime.MinValue,
                "top" => p => p.Top,
                "comments" => p => p.Comments,
                "size" => p => p.FileSize,
                _ => p => p.Date ?? DateTime.MinValue
            };

            ordered = _sortAscending
                ? source.OrderBy(key)
                : source.OrderByDescending(key);
        }

        // 次级排序固定按日期倒序，同一天的几篇位置才稳定
        return ordered.ThenByDescending(p => p.Date ?? DateTime.MinValue);
    }

    /// <summary>列头点击：同一列切换升降序，换列则从升序开始。</summary>
    private void PostsGrid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        string column = (e.Column.SortMemberPath ?? string.Empty).ToLowerInvariant();
        if (column.Length == 0)
            return;

        // 自己接管排序，避免 DataGrid 默认排序和手动排序打架
        e.Handled = true;

        if (string.Equals(column, _sortColumn, StringComparison.Ordinal))
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            // 日期列默认倒序（新内容在上），其余列默认升序
            _sortAscending = column is not ("date" or "updated");
        }

        SaveSortState();
        ApplyFilter();
    }

    /// <summary>把当前排序列的箭头显示出来，其余列清空。</summary>
    private void UpdateSortGlyphs()
    {
        foreach (var column in PostsGrid.Columns)
        {
            string path = (column.SortMemberPath ?? string.Empty).ToLowerInvariant();
            column.SortDirection = null;

            if (string.Equals(path, _sortColumn, StringComparison.Ordinal))
                column.SortDirection = _sortAscending
                    ? ListSortDirection.Ascending
                    : ListSortDirection.Descending;
        }
    }

    // ==================================================================
    // 类型切换
    // ==================================================================

    private async void KindTab_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag })
            return;

        PostKind kind = tag switch
        {
            "Draft" => PostKind.Draft,
            "Page" => PostKind.Page,
            _ => PostKind.Post
        };

        if (_kind == kind && _initialized)
            return;

        _kind = kind;

        // 切换类型时清掉搜索词：上一类的关键词对新列表多半没意义，
        // 留着反而让用户以为「草稿一篇都没有」
        if (_initialized && SearchBox is not null)
            SearchBox.Text = string.Empty;

        UpdateHeaderForKind();

        if (_initialized)
            await ReloadAsync(showError: false);
    }

    private void UpdateHeaderForKind()
    {
        if (TxtPageDesc is null || BtnNew is null)
            return;

        switch (_kind)
        {
            case PostKind.Draft:
                TxtPageDesc.Text = "管理 source/_drafts 下的草稿。草稿不会出现在站点上，发布后才会移到 source/_posts。";
                BtnNew.Content = "新建草稿";
                break;

            case PostKind.Page:
                TxtPageDesc.Text = "管理 source 下的独立页面（如 about）。新建后会保存为 source/名称/index.md。";
                BtnNew.Content = "新建页面";
                break;

            default:
                TxtPageDesc.Text = "读取 source/_posts 下的全部 Markdown 文章。双击任意一行可直接编辑。";
                BtnNew.Content = "新建";
                break;
        }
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

    private async void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        if (_blogRoot is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        try
        {
            var editor = new PostEditorWindow(_blogRoot, null, _kind)
            {
                Owner = Window.GetWindow(this)
            };

            if (editor.ShowDialog() == true)
            {
                await ReloadAsync(showError: false);
                TxtCount.Text = $"已创建：{editor.SavedFileName}";
            }
        }
        catch (Exception ex)
        {
            ShowMessage($"打开编辑器失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    private async void BtnEdit_Click(object sender, RoutedEventArgs e)
    {
        await EditSelectedAsync();
    }

    private void PostsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _ = EditSelectedAsync();
    }

    private async Task EditSelectedAsync()
    {
        if (_blogRoot is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        if (PostsGrid.SelectedItems.Count > 1)
        {
            ShowMessage("一次只能编辑一个。\n\n要同时改多个的标签、分类或置顶，请用「批量」。",
                "提示", MessageBoxImage.Information);
            return;
        }

        if (PostsGrid.SelectedItem is not PostMeta post)
        {
            ShowMessage($"请先在列表里选中一个{KindName}。", "提示", MessageBoxImage.Information);
            return;
        }

        try
        {
            var editor = new PostEditorWindow(_blogRoot, post)
            {
                Owner = Window.GetWindow(this)
            };

            if (editor.ShowDialog() == true)
                await ReloadAsync(showError: false);
        }
        catch (Exception ex)
        {
            ShowMessage($"打开编辑器失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    private async void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        var targets = PostsGrid.SelectedItems.OfType<PostMeta>().ToList();

        if (targets.Count == 0)
        {
            ShowMessage($"请先在列表里选中要删除的{KindName}。", "提示", MessageBoxImage.Information);
            return;
        }

        // 二次确认：把标题和路径都亮出来，避免删错
        string message = targets.Count == 1
            ? $"确定要删除这个{KindName}吗？\n\n" +
              $"《{targets[0].Title}》\n" +
              $"{targets[0].RelativePath}\n\n" +
              "删除后会移入 Windows 回收站，可以从回收站还原。"
            : $"确定要删除这 {targets.Count} {KindUnit}{KindName}吗？\n\n" +
              string.Join("\n", targets.Take(8).Select(p => "· " + p.Title)) +
              (targets.Count > 8 ? $"\n… 还有 {targets.Count - 8} 个" : string.Empty) +
              "\n\n删除后会移入 Windows 回收站，可以从回收站还原。";

        if (!Confirm(message, "删除确认"))
            return;

        var failures = new List<string>();
        int deleted = 0;

        try
        {
            foreach (var post in targets)
            {
                if (_service.Delete(post, out string error))
                {
                    _allPosts.Remove(post);
                    deleted++;
                }
                else
                {
                    failures.Add($"{post.Title}：{error}");
                }
            }

            ApplyFilter();
            TxtCount.Text = deleted == targets.Count
                ? $"已删除 {deleted} {KindUnit}{KindName}"
                : $"已删除 {deleted} {KindUnit} · {failures.Count} 项失败";
        }
        catch (Exception ex)
        {
            ShowMessage($"删除时出错：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }

        if (failures.Count > 0)
        {
            ShowMessage("以下内容没能删除：\n\n" + string.Join("\n", failures.Take(10)),
                "部分删除失败", MessageBoxImage.Warning);
        }
    }

    private void PostsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateBatchButtonState();
    }

    /// <summary>批量按钮的提示随选中数量变化，并顺便启用/禁用下拉菜单里的项。</summary>
    private void UpdateBatchButtonState()
    {
        if (BtnBatch is null) return;

        int count = PostsGrid.SelectedItems.Count;
        BtnBatch.Content = count > 1 ? $"批量（{count}）" : "批量";
        BtnEdit.IsEnabled = count <= 1;
    }

    // ==================================================================
    // 批量编辑
    // ==================================================================

    private async void BtnBatch_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        var targets = PostsGrid.SelectedItems.OfType<PostMeta>().ToList();

        if (targets.Count == 0)
        {
            ShowMessage("请先在列表里选中要批量修改的内容。\n\n按住 Shift 或 Ctrl 可以多选。",
                "提示", MessageBoxImage.Information);
            return;
        }

        var dialog = new BatchEditWindow(targets.Count) { Owner = Window.GetWindow(this) };

        if (dialog.ShowDialog() != true)
            return;

        var request = dialog.Request;

        if (request.IsEmpty)
        {
            ShowMessage("没有选择任何要修改的项。", "提示", MessageBoxImage.Information);
            return;
        }

        var failures = new List<string>();
        int changed = 0;
        int untouched = 0;

        try
        {
            foreach (var post in targets)
            {
                bool dirty = ApplyBatchRequest(post, request);

                if (!dirty)
                {
                    untouched++;
                    continue;
                }

                try
                {
                    // 注意：批量改标签不动 updated 字段。
                    // 否则一改标签，所有文章的「更新日期」都变成今天，
                    // 站点上的时间线会整体错乱。
                    _service.Save(post, post.Body);
                    changed++;
                }
                catch (Exception ex)
                {
                    failures.Add($"{post.Title}：{ex.Message}");
                }
            }

            await ReloadAsync(showError: false);

            TxtCount.Text = $"批量修改完成：{changed} {KindUnit}已更新" +
                            (untouched > 0 ? $" · {untouched} {KindUnit}无变化" : string.Empty) +
                            (failures.Count > 0 ? $" · {failures.Count} 项失败" : string.Empty);
        }
        catch (Exception ex)
        {
            ShowMessage($"批量修改时出错：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }

        if (failures.Count > 0)
        {
            ShowMessage("以下内容修改失败：\n\n" + string.Join("\n", failures.Take(10)),
                "部分修改失败", MessageBoxImage.Warning);
        }
    }

    /// <summary>把批量修改请求应用到一篇文章的内存对象上。返回是否发生了变化。</summary>
    private static bool ApplyBatchRequest(PostMeta post, BatchEditRequest request)
    {
        bool dirty = false;

        foreach (string tag in request.RemoveTags)
        {
            int removed = post.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.CurrentCultureIgnoreCase));
            if (removed > 0) dirty = true;
        }

        foreach (string tag in request.AddTags)
        {
            if (!post.Tags.Any(t => string.Equals(t, tag, StringComparison.CurrentCultureIgnoreCase)))
            {
                post.Tags.Add(tag);
                dirty = true;
            }
        }

        foreach (string category in request.RemoveCategories)
        {
            int removed = post.Categories.RemoveAll(c => string.Equals(c, category, StringComparison.CurrentCultureIgnoreCase));
            if (removed > 0) dirty = true;
        }

        foreach (string category in request.AddCategories)
        {
            if (!post.Categories.Any(c => string.Equals(c, category, StringComparison.CurrentCultureIgnoreCase)))
            {
                post.Categories.Add(category);
                dirty = true;
            }
        }

        if (request.SetTop is bool top && post.Top != top)
        {
            post.Top = top;
            dirty = true;
        }

        if (request.SetComments is bool comments && post.Comments != comments)
        {
            post.Comments = comments;
            dirty = true;
        }

        return dirty;
    }

    // ==================================================================
    // 更多菜单：发布草稿 / 标签管理 / 打开目录
    // ==================================================================

    private void BtnMore_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = BtnMore,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var publishItem = new MenuItem
        {
            Header = "发布选中的草稿…",
            Padding = new Thickness(10, 6, 16, 6)
        };
        publishItem.Click += async (_, _) => await PublishSelectedDraftsAsync();
        // 只有草稿视图下才有意义；在别的视图里禁用比隐藏更好，用户能明白「这个功能在这」
        publishItem.IsEnabled = _kind == PostKind.Draft;
        menu.Items.Add(publishItem);

        var tagItem = new MenuItem
        {
            Header = "标签管理（重命名 / 清理）…",
            Padding = new Thickness(10, 6, 16, 6)
        };
        tagItem.Click += (_, _) => OpenTagManager();
        tagItem.IsEnabled = _kind != PostKind.Page;
        menu.Items.Add(tagItem);

        menu.Items.Add(new Separator());

        var openItem = new MenuItem
        {
            Header = "在资源管理器里打开目录",
            Padding = new Thickness(10, 6, 16, 6),
            IsEnabled = _service is not null
        };
        openItem.Click += (_, _) =>
        {
            if (_service is null) return;
            OpenInExplorer(_service.GetRootDirectory(_kind));
        };
        menu.Items.Add(openItem);

        menu.IsOpen = true;
    }

    /// <summary>把选中（或全部）草稿发布为正式文章。</summary>
    private async Task PublishSelectedDraftsAsync()
    {
        if (_service is null || _blogRoot is null)
            return;

        var drafts = PostsGrid.SelectedItems.OfType<PostMeta>()
            .Where(p => p.Kind == PostKind.Draft)
            .ToList();

        if (drafts.Count == 0)
        {
            ShowMessage("请先选中要发布的草稿。\n\n如果想全部发布，可以先 Ctrl+A 全选。",
                "提示", MessageBoxImage.Information);
            return;
        }

        string message = drafts.Count == 1
            ? $"把《{drafts[0].Title}》发布为正式文章？\n\n" +
              "· 文件会移动到 source/_posts\n" +
              "· date 设为当前时间（可在编辑器里改）\n" +
              "· 发布后需要重新生成站点才会出现在线上"
            : $"把这 {drafts.Count} 篇草稿发布为正式文章？\n\n" +
              string.Join("\n", drafts.Take(8).Select(d => "· " + d.Title)) +
              (drafts.Count > 8 ? $"\n… 还有 {drafts.Count - 8} 篇" : string.Empty) +
              "\n\n文件会移动到 source/_posts，date 设为当前时间。";

        if (!Confirm(message, "发布草稿"))
            return;

        var failures = new List<string>();
        int published = 0;

        foreach (var draft in drafts)
        {
            string? path = _service.PublishDraft(draft, DateTime.Now, out string error);

            if (path is null)
            {
                failures.Add($"{draft.Title}：{error}");
                continue;
            }

            published++;

            // 日期写入失败时文章已经在 _posts 里了，这里只提示，不算发布失败
            if (!string.IsNullOrEmpty(error))
                failures.Add($"{draft.Title}：{error}");
        }

        await ReloadAsync(showError: false);

        TxtCount.Text = $"已发布 {published} 篇草稿到 source/_posts";

        if (failures.Count > 0)
        {
            ShowMessage("以下草稿在发布过程中有问题：\n\n" + string.Join("\n", failures.Take(10)) +
                        "\n\n文件可能已经在 _posts 里了，请到「文章」页确认。",
                "部分发布异常", MessageBoxImage.Warning);
        }
    }

    /// <summary>打开标签管理窗口，执行批量重命名。</summary>
    private async void OpenTagManager()
    {
        if (_service is null)
        {
            ShowMessage("请先在「站点与目录」里选择博客目录。", "提示", MessageBoxImage.Information);
            return;
        }

        if (_allPosts.Count == 0)
        {
            ShowMessage($"当前{KindName}列表是空的，没有标签可以管理。", "提示", MessageBoxImage.Information);
            return;
        }

        // 只在当前类型范围内重命名，避免「在文章页改标签，草稿里的同名标签没跟着改」这种意外
        var dialog = new TagManagerWindow(_allPosts, _kind)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() != true || dialog.RenameFrom is null)
            return;

        string oldTag = dialog.RenameFrom;
        string newTag = dialog.RenameTo;

        var failures = new List<string>();
        int changed = 0;

        foreach (var post in _allPosts)
        {
            bool hit = false;

            for (int i = 0; i < post.Tags.Count; i++)
            {
                if (!string.Equals(post.Tags[i], oldTag, StringComparison.CurrentCultureIgnoreCase))
                    continue;

                post.Tags[i] = newTag;
                hit = true;
            }

            if (!hit)
                continue;

            // 重命名后可能出现重复标签（原文同时有 旧名 和 新名）
            var distinct = post.Tags
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            post.Tags = distinct;

            try
            {
                _service.Save(post, post.Body);
                changed++;
            }
            catch (Exception ex)
            {
                failures.Add($"{post.Title}：{ex.Message}");
            }
        }

        await ReloadAsync(showError: false);

        TxtCount.Text = $"标签「{oldTag}」已改为「{newTag}」，影响 {changed} {KindUnit}{KindName}";

        if (failures.Count > 0)
        {
            ShowMessage("以下内容没能改写：\n\n" + string.Join("\n", failures.Take(10)),
                "部分失败", MessageBoxImage.Warning);
        }
    }

    private void OpenInExplorer(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                ShowMessage($"目录不存在：\n{path}\n\n可能还没有创建过。", "提示", MessageBoxImage.Information);
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowMessage($"打开资源管理器失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    // ==================================================================
    // 供主窗口调用（全局快捷键转发）
    // ==================================================================

    /// <summary>Ctrl+F：把焦点放到搜索框。</summary>
    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Ctrl+N：新建当前类型的条目。</summary>
    public void StartNew() => BtnNew_Click(this, new RoutedEventArgs());

    /// <summary>F5：重新扫描。</summary>
    public void RefreshList() => _ = ReloadAsync(showError: true);

    // ==================================================================
    // 小工具
    // ==================================================================

    private void ShowEmptyState(string message)
    {
        TxtEmpty.Text = message;
        EmptyPanel.Visibility = Visibility.Visible;
    }

    private bool Confirm(string message, string caption)
    {
        var owner = Window.GetWindow(this);
        var result = owner is null
            ? MessageBox.Show(message, caption, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No)
            : MessageBox.Show(owner, message, caption, MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    private void ShowMessage(string text, string caption, MessageBoxImage icon)
    {
        var owner = Window.GetWindow(this);
        if (owner is not null)
            MessageBox.Show(owner, text, caption, MessageBoxButton.OK, icon);
        else
            MessageBox.Show(text, caption, MessageBoxButton.OK, icon);
    }
}
