using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

// WPF 的 System.Windows.Controls 里也有一个 ValidationResult（用于数据绑定校验），
// 与我们的模型同名，这里用别名明确指向自己的类型，避免歧义。
using ValidationResult = HexoBlogManager.Models.ValidationResult;

namespace HexoBlogManager.Views;

/// <summary>
/// 「站点与目录」页。
///
/// 职责：
/// 1) 启动时自动加载上次保存的博客路径并校验
/// 2) 让用户选择新的博客目录，选择后立即校验
/// 3) 展示站点信息（标题、主题、文章数等）
/// 4) 展示 Node / hexo 环境自检结果，失败时给出中文排查建议
///
/// 线程模型：
/// · 目录校验、命令探测都是异步的，不阻塞 UI
/// · 文件 IO 用 Task.Run 丢到线程池，避免网络盘卡住界面
/// </summary>
public partial class SiteView : UserControl
{
    // ---- 状态点 / 徽章配色（统一在这里定义，避免散落各处） ----
    private static readonly Color ColorSuccess = Color.FromRgb(0x0F, 0x7B, 0x0F);
    private static readonly Color ColorDanger = Color.FromRgb(0xC4, 0x2B, 0x1C);
    private static readonly Color ColorNeutral = Color.FromRgb(0x6A, 0x6F, 0x76);
    private static readonly Color ColorSuccessBg = Color.FromRgb(0xE7, 0xF5, 0xE7);
    private static readonly Color ColorDangerBg = Color.FromRgb(0xFD, 0xEC, 0xEA);
    private static readonly Color ColorNeutralBg = Color.FromRgb(0xEF, 0xF1, 0xF4);

    private readonly BlogSiteService _siteService = new();
    private readonly EnvironmentProbe _probe = new();
    private readonly SettingsService _settings = new();

    private bool _initialized;      // 防止 Loaded 多次触发重复初始化
    private bool _busy;             // 校验进行中，避免重复点击
    private string? _currentPath;   // 当前界面上展示的路径（可能尚未校验通过）

    /// <summary>代码里改档案下拉时置位，避免触发 SelectionChanged 又去校验一遍。</summary>
    private bool _suppressProfileChange;

    /// <summary>发现新版本时的下载页地址。</summary>
    private string? _updateUrl;

    public SiteView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    // ==================================================================
    // 初始化
    // ==================================================================

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;

        try
        {
            var settings = new SettingsService();
            TxtSettingsPath.Text =
                $"设置文件：{settings.SettingsFilePath}（删除该文件可重置所有记录）";

            // 恢复上次使用的博客目录
            string? saved = BlogContext.Instance.SavedBlogPath;
            if (!string.IsNullOrWhiteSpace(saved))
            {
                _currentPath = saved;
                TxtPath.Text = saved;
                await ValidateAsync(saved, fromUser: false);
            }
            else
            {
                ShowNotConfigured();
            }

            // 环境检测独立进行，不等待目录校验结果
            StartEnvironmentProbe();

            // 档案下拉 + 版本信息
            RefreshProfileCombo();
            TxtVersion.Text = "当前 v" + UpdateChecker.CurrentVersion;
            _ = CheckUpdateAsync(force: false);
        }
        catch (Exception ex)
        {
            ShowMessage($"初始化站点页面时出错：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    // ==================================================================
    // 目录校验
    // ==================================================================

    /// <summary>校验指定目录并更新界面。</summary>
    /// <param name="path">要校验的目录。</param>
    /// <param name="fromUser">是否由用户主动触发（是的话，失败时弹窗说明）。</param>
    private async Task ValidateAsync(string path, bool fromUser)
    {
        if (_busy) return;

        SetBusy(true, "校验中…");

        ValidationResult result;
        try
        {
            // 目录可能位于网络驱动器或慢速机械盘，放到线程池执行
            result = await Task.Run(() => _siteService.Validate(path));
        }
        catch (Exception ex)
        {
            result = ValidationResult.Fail("校验目录时发生异常", ex.Message);
        }

        SetBusy(false, null);
        _currentPath = path;
        TxtPath.Text = path;
        ApplyResult(result);

        if (!result.IsValid)
        {
            // 校验失败：清掉内存里的站点状态，但保留磁盘上的路径记录，
            // 方便用户插好移动硬盘后直接点「重新校验」。
            BlogContext.Instance.ClearCurrentSite();
            ResetBlogCommandLine("目录不可用，无法检测");

            if (fromUser)
            {
                ShowMessage(
                    $"这个目录不能作为博客根目录使用。\n\n【{result.Message}】\n\n{result.Hint}",
                    "目录校验未通过", MessageBoxImage.Warning);
            }
            return;
        }

        // 校验通过：写入全局状态并落盘
        BlogContext.Instance.SetCurrentSite(result.Site!);

        // 连接成功会激活（或新建）对应档案，下拉要跟着更新
        RefreshProfileCombo();

        // 顺带验证「在这个目录下执行 hexo 命令」是否正常
        await RunBlogCommandProbeAsync(result.Site!.RootPath);
    }

    /// <summary>把校验结果反映到界面上。</summary>
    private void ApplyResult(ValidationResult result)
    {
        if (result.IsValid && result.Site is not null)
        {
            SetPill("已连接", ColorSuccessBg, ColorSuccess);
            PanelNotice.Visibility = Visibility.Collapsed;

            CardSite.Visibility = Visibility.Visible;
            FillSiteInfo(result.Site);

            BtnOpen.IsEnabled = true;
            return;
        }

        SetPill("校验失败", ColorDangerBg, ColorDanger);
        CardSite.Visibility = Visibility.Collapsed;
        BtnOpen.IsEnabled = Directory.Exists(_currentPath);

        TxtNoticeTitle.Text = result.Message;
        TxtNoticeHint.Text = result.Hint;
        PanelNotice.Visibility = Visibility.Visible;
    }

    /// <summary>填充站点信息卡片。</summary>
    private void FillSiteInfo(BlogSiteInfo site)
    {
        TxtSiteTitle.Text = OrPlaceholder(site.Title);
        TxtSubtitle.Text = OrPlaceholder(site.Subtitle);
        TxtAuthor.Text = OrPlaceholder(site.Author);

        bool themeMissing = !string.IsNullOrWhiteSpace(site.Theme) && !site.ThemeInstalled;
        TxtTheme.Text = string.IsNullOrWhiteSpace(site.Theme)
            ? "（未设置）"
            : site.Theme + (themeMissing ? "（未安装）" : string.Empty);

        TxtPostCount.Text = site.PostCount == 1 ? "1 篇" : $"{site.PostCount} 篇";
        TxtConfigTime.Text = site.ConfigLastWrite?.ToString("yyyy-MM-dd HH:mm") ?? "未知";

        if (themeMissing)
        {
            TxtThemeWarning.Text =
                $"在 themes\\ 和 node_modules\\ 下都没有找到主题「{site.Theme}」。\n" +
                "generate 时可能会退回默认主题或直接报错。\n\n" +
                "解决办法（任选其一）：\n" +
                "· 在博客根目录执行：npm install hexo-theme-" + site.Theme + "\n" +
                "· 或把主题文件夹放到 themes\\" + site.Theme + " 下";
            PanelThemeWarning.Visibility = Visibility.Visible;
        }
        else
        {
            PanelThemeWarning.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowNotConfigured()
    {
        _currentPath = null;
        TxtPath.Text = "尚未选择目录";
        SetPill("未连接", ColorNeutralBg, ColorNeutral);
        PanelNotice.Visibility = Visibility.Collapsed;
        CardSite.Visibility = Visibility.Collapsed;
        BtnOpen.IsEnabled = false;
        ResetBlogCommandLine("选择目录后检测");
        RefreshProfileCombo();
    }

    // ==================================================================
    // 博客档案
    // ==================================================================

    /// <summary>把内存里的档案列表刷到下拉框，并选中当前激活的那一个。</summary>
    private void RefreshProfileCombo()
    {
        _suppressProfileChange = true;

        try
        {
            var profiles = BlogContext.Instance.Profiles.ToList();
            ProfileCombo.ItemsSource = profiles;

            var active = BlogContext.Instance.ActiveProfile;

            if (active is null)
            {
                ProfileCombo.SelectedIndex = -1;
            }
            else
            {
                ProfileCombo.SelectedItem = profiles.FirstOrDefault(p => p.Id == active.Id)
                                            ?? profiles.FirstOrDefault(p =>
                                                SettingsService.NormalizeForCompare(p.Path) ==
                                                SettingsService.NormalizeForCompare(active.Path));
            }

            BtnProfileMenu.IsEnabled = profiles.Count > 0;
        }
        finally
        {
            _suppressProfileChange = false;
        }
    }

    /// <summary>
    /// 下拉里换了档案：先校验目录，再让全局状态跟着切。
    ///
    /// 校验通过后 BlogContext.SetCurrentSite 会按路径激活对应档案（路径相同就是同一条），
    /// 所以这里不需要再单独调一次 ActivateProfile。
    /// </summary>
    private async void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileChange || !_initialized)
            return;

        if (ProfileCombo.SelectedItem is not BlogProfile profile)
            return;

        string? current = BlogContext.Instance.CurrentBlogPath;

        if (current is not null &&
            SettingsService.NormalizeForCompare(current) ==
            SettingsService.NormalizeForCompare(profile.Path))
            return;

        await ValidateAsync(profile.Path, fromUser: true);

        // 校验失败时下拉会停在「切换后」的位置，但内容区还是旧的。
        // 这里退回到真正连接的档案，避免界面自相矛盾。
        RefreshProfileCombo();
    }

    private async void BtnProfileMenu_Click(object sender, RoutedEventArgs e)
    {
        var profile = BlogContext.Instance.ActiveProfile;

        var menu = new ContextMenu
        {
            PlacementTarget = BtnProfileMenu,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        var renameItem = new MenuItem
        {
            Header = "重命名当前档案…",
            Padding = new Thickness(10, 6, 16, 6),
            IsEnabled = profile is not null
        };
        renameItem.Click += (_, _) => RenameProfile(profile!);
        menu.Items.Add(renameItem);

        var removeItem = new MenuItem
        {
            Header = "从列表移除当前档案…",
            Padding = new Thickness(10, 6, 16, 6),
            IsEnabled = profile is not null
        };
        removeItem.Click += async (_, _) => await RemoveProfileAsync(profile!);
        menu.Items.Add(removeItem);

        menu.Items.Add(new Separator());

        var openSettingsItem = new MenuItem
        {
            Header = "打开设置文件所在目录",
            Padding = new Thickness(10, 6, 16, 6)
        };
        openSettingsItem.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{_settings.SettingsDirectory}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                ShowMessage($"打开目录失败：\n{ex.Message}", "出错了", MessageBoxImage.Error);
            }
        };
        menu.Items.Add(openSettingsItem);

        menu.IsOpen = true;
    }

    private void RenameProfile(BlogProfile profile)
    {
        string? name = PromptWindow.Ask(
            Window.GetWindow(this),
            "重命名档案",
            $"给这个博客起一个好认的名字。\n路径：{profile.Path}",
            profile.DisplayName,
            v => v.Length == 0 ? "名称不能为空。" : null);

        if (name is null)
            return;

        if (!_settings.RenameProfile(profile.Id, name, out string error))
        {
            ShowMessage($"重命名失败：\n{error}", "出错了", MessageBoxImage.Error);
            return;
        }

        BlogContext.Instance.ReloadProfiles();
        RefreshProfileCombo();
    }

    /// <summary>
    /// 从列表移除档案。只删记录，不碰磁盘上的博客文件。
    /// 移除的是当前档案时，自动切到剩下的最近一个。
    /// </summary>
    private async Task RemoveProfileAsync(BlogProfile profile)
    {
        var owner = Window.GetWindow(this);

        string message =
            $"从列表里移除这个档案？\n\n" +
            $"「{profile.DisplayName}」\n" +
            $"{profile.Path}\n\n" +
            "只会删除本工具里的记录，博客目录、文章、配置都不会被删除。\n" +
            "该档案里保存的 GitHub 发布配置（含 Token）会一并移除。";

        var result = owner is null
            ? MessageBox.Show(message, "移除档案", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No)
            : MessageBox.Show(owner, message, "移除档案", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
            return;

        if (!_settings.RemoveProfile(profile.Id, out string error))
        {
            ShowMessage($"移除失败：\n{error}", "出错了", MessageBoxImage.Error);
            return;
        }

        BlogContext.Instance.ReloadProfiles();

        // 当前站点被移除了：内存里的连接状态也必须跟着失效，
        // 否则其他页面还能读到已经不存在的博客路径
        var next = BlogContext.Instance.ActiveProfile;
        BlogContext.Instance.ClearCurrentSite();

        RefreshProfileCombo();

        if (next is null)
        {
            ShowNotConfigured();
            return;
        }

        await ValidateAsync(next.Path, fromUser: false);
    }

    // ==================================================================
    // 版本检查
    // ==================================================================

    private async Task CheckUpdateAsync(bool force)
    {
        if (force)
        {
            BtnCheckUpdate.IsEnabled = false;
            TxtUpdateStatus.Text = "正在检查…";
            TxtUpdateStatus.Foreground = (Brush)FindResource("Brush.TextSecondary");
        }

        try
        {
            string proxy = string.Empty;
            try { proxy = _settings.LoadGitHub().Proxy; } catch { /* 读不到就不走代理 */ }

            var result = await UpdateChecker.CheckThrottledAsync(_settings, proxy, force);

            // null = 缓存期内且没有已知新版本，保持默认文案不动
            if (result is null)
                return;

            if (!result.Ok)
            {
                // 自动检查失败不打扰用户；手动点的时候才说清楚原因
                if (force)
                {
                    TxtUpdateStatus.Text = "检查失败：" + result.Error;
                    TxtUpdateStatus.Foreground = (Brush)FindResource("Brush.TextSecondary");
                }
                return;
            }

            if (result.HasUpdate)
            {
                _updateUrl = result.ReleaseUrl;

                TxtUpdateStatus.Text =
                    $"有新版本 v{result.LatestVersion}（当前 v{result.CurrentVersion}）。" +
                    "下载后解压覆盖即可，settings.json 里的博客路径、Token 都不受影响。";
                TxtUpdateStatus.Foreground = (Brush)FindResource("Brush.Accent");
                BtnGoDownload.Visibility = Visibility.Visible;
            }
            else
            {
                _updateUrl = null;
                TxtUpdateStatus.Text = $"已是最新版本（v{result.CurrentVersion}）。";
                TxtUpdateStatus.Foreground = (Brush)FindResource("Brush.TextSecondary");
                BtnGoDownload.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            if (force)
                TxtUpdateStatus.Text = "检查更新时出错：" + ex.Message;
        }
        finally
        {
            BtnCheckUpdate.IsEnabled = true;
        }
    }

    private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        await CheckUpdateAsync(force: true);
    }

    private void BtnGoDownload_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl(_updateUrl ?? UpdateChecker.ReleasePageUrl);
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowMessage($"打开浏览器失败：\n{ex.Message}\n\n地址：{url}", "出错了", MessageBoxImage.Warning);
        }
    }

    // ==================================================================
    // 按钮事件
    // ==================================================================

    /// <summary>
    /// 弹出「最近打开」菜单，列出之前用过的博客目录。
    /// 这些路径一直在 settings.json 里维护，之前只有数据、没有入口，
    /// 用户想切回上一个博客只能重新走一遍文件夹选择器。
    /// </summary>
    private void BtnRecent_Click(object sender, RoutedEventArgs e)
    {
        var paths = BlogContext.Instance.RecentPaths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Where(p => !string.Equals(p, _currentPath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (paths.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this),
                "还没有其他历史目录。\n\n成功打开过一个博客之后，它会出现在这里。",
                "最近打开", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var menu = new ContextMenu
        {
            PlacementTarget = BtnRecent,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };

        foreach (string path in paths)
        {
            bool exists;
            try { exists = Directory.Exists(path); }
            catch { exists = false; }

            var item = new MenuItem
            {
                // 目录不在了也列出来，点一下会得到明确的校验失败提示，
                // 比让它凭空消失更好解释
                Header = exists ? path : path + "（目录已不存在）",
                ToolTip = path,
                Padding = new Thickness(10, 6, 16, 6)
            };

            item.Click += async (s, args) => await ValidateAsync(path, fromUser: true);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private async void BtnSelect_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // OpenFolderDialog 是 .NET 8 起 WPF 自带的现代文件夹选择器（IFileDialog），
            // 比老的 WinForms FolderBrowserDialog 更符合 Windows 交互习惯。
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "选择 Hexo 博客根目录（包含 _config.yml 的那一层）",
                Multiselect = false
            };

            if (!string.IsNullOrWhiteSpace(_currentPath) && Directory.Exists(_currentPath))
            {
                dialog.InitialDirectory = _currentPath;
            }
            else
            {
                string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (Directory.Exists(docs))
                    dialog.InitialDirectory = docs;
            }

            var owner = Window.GetWindow(this);
            bool? ok = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
            if (ok != true || string.IsNullOrWhiteSpace(dialog.FolderName))
                return;

            await ValidateAsync(dialog.FolderName, fromUser: true);
        }
        catch (Exception ex)
        {
            ShowMessage($"打开文件夹选择器时出错：\n{ex.Message}", "出错了", MessageBoxImage.Error);
        }
    }

    private async void BtnRecheck_Click(object sender, RoutedEventArgs e)
    {
        string? path = _currentPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowMessage("还没有选择目录，请先点击「选择博客文件夹」。", "提示", MessageBoxImage.Information);
            return;
        }

        await ValidateAsync(path, fromUser: true);
    }

    private void BtnOpen_Click(object sender, RoutedEventArgs e)
    {
        string? path = _currentPath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            ShowMessage("目录不存在，无法打开。\n\n可能目录已被移动或删除，请重新选择。",
                "提示", MessageBoxImage.Warning);
            return;
        }

        try
        {
            // 用 explorer.exe 打开，参数整体加引号，兼容带空格和中文的路径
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

    private async void BtnRecheckEnv_Click(object sender, RoutedEventArgs e)
    {
        StartEnvironmentProbe();

        var site = BlogContext.Instance.CurrentSite;
        if (site is not null)
            await RunBlogCommandProbeAsync(site.RootPath);
        else
            ResetBlogCommandLine("选择目录后检测");
    }

    // ==================================================================
    // 环境自检
    // ==================================================================

    private void StartEnvironmentProbe()
    {
        // 两个探测并行跑，各自更新自己那一行，互不阻塞
        _ = ProbeNodeLineAsync();
        _ = ProbeHexoLineAsync();
    }

    private async Task ProbeNodeLineAsync()
    {
        SetLinePending(DotNode, TxtNode, TxtNodeHint, "检测中…");
        try
        {
            var status = await _probe.ProbeNodeAsync();
            ApplyLine(DotNode, TxtNode, TxtNodeHint, status);
        }
        catch (Exception ex)
        {
            ApplyLine(DotNode, TxtNode, TxtNodeHint,
                new ToolStatus("Node.js", false, string.Empty, $"检测失败：{ex.Message}"));
        }
    }

    private async Task ProbeHexoLineAsync()
    {
        SetLinePending(DotHexo, TxtHexo, TxtHexoHint, "检测中…");
        try
        {
            var status = await _probe.ProbeHexoAsync();
            ApplyLine(DotHexo, TxtHexo, TxtHexoHint, status);
        }
        catch (Exception ex)
        {
            ApplyLine(DotHexo, TxtHexo, TxtHexoHint,
                new ToolStatus("hexo-cli", false, string.Empty, $"检测失败：{ex.Message}"));
        }
    }

    private async Task RunBlogCommandProbeAsync(string blogRoot)
    {
        SetLinePending(DotBlogCmd, TxtBlogCmd, TxtBlogCmdHint, "检测中…");
        try
        {
            var status = await _probe.ProbeHexoInBlogAsync(blogRoot);
            ApplyLine(DotBlogCmd, TxtBlogCmd, TxtBlogCmdHint, status);
        }
        catch (Exception ex)
        {
            ApplyLine(DotBlogCmd, TxtBlogCmd, TxtBlogCmdHint,
                new ToolStatus("博客命令", false, string.Empty, $"检测失败：{ex.Message}"));
        }
    }

    // ==================================================================
    // 界面小工具
    // ==================================================================

    private void SetBusy(bool busy, string? pillText)
    {
        _busy = busy;
        BtnSelect.IsEnabled = !busy;
        BtnRecheck.IsEnabled = !busy;
        BtnRecheckEnv.IsEnabled = !busy;
        Cursor = busy ? Cursors.Wait : Cursors.Arrow;

        if (busy && pillText is not null)
            SetPill(pillText, ColorNeutralBg, ColorNeutral);
    }

    private void SetPill(string text, Color background, Color foreground)
    {
        PillStatus.Background = new SolidColorBrush(background);
        TxtPillStatus.Foreground = new SolidColorBrush(foreground);
        TxtPillStatus.Text = text;
    }

    /// <summary>把某一行状态置为「检测中」。</summary>
    private void SetLinePending(Ellipse dot, TextBlock value, TextBlock hint, string text)
    {
        dot.Fill = new SolidColorBrush(ColorNeutral);
        value.Foreground = (Brush)FindResource("Brush.TextSecondary");
        value.Text = text;
        hint.Visibility = Visibility.Collapsed;
    }

    /// <summary>把探测结果写到某一行。</summary>
    private void ApplyLine(Ellipse dot, TextBlock value, TextBlock hint, ToolStatus status)
    {
        if (status.Available)
        {
            dot.Fill = new SolidColorBrush(ColorSuccess);
            value.Foreground = (Brush)FindResource("Brush.TextSecondary");
            value.Text = string.IsNullOrWhiteSpace(status.Version) ? "可用" : status.Version;
            hint.Visibility = Visibility.Collapsed;
        }
        else
        {
            dot.Fill = new SolidColorBrush(ColorDanger);
            value.Foreground = new SolidColorBrush(ColorDanger);
            value.Text = "不可用";

            if (string.IsNullOrWhiteSpace(status.Error))
            {
                hint.Visibility = Visibility.Collapsed;
            }
            else
            {
                hint.Text = status.Error;
                hint.Visibility = Visibility.Visible;
            }
        }
    }

    private void ResetBlogCommandLine(string text)
    {
        DotBlogCmd.Fill = new SolidColorBrush(ColorNeutral);
        TxtBlogCmd.Foreground = (Brush)FindResource("Brush.TextSecondary");
        TxtBlogCmd.Text = text;
        TxtBlogCmdHint.Visibility = Visibility.Collapsed;
    }

    private static string OrPlaceholder(string? value)
        => string.IsNullOrWhiteSpace(value) ? "（未设置）" : value;

    /// <summary>统一的弹窗入口：有父窗口时用父窗口做 owner，保证弹窗居中且置顶。</summary>
    private void ShowMessage(string text, string caption, MessageBoxImage icon)
    {
        var owner = Window.GetWindow(this);
        if (owner is not null)
            MessageBox.Show(owner, text, caption, MessageBoxButton.OK, icon);
        else
            MessageBox.Show(text, caption, MessageBoxButton.OK, icon);
    }
}
