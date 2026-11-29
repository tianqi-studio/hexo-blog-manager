using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace HexoBlogManager.Views;

/// <summary>
/// 内容编辑器窗口（文章 / 草稿 / 页面共用）。
///
/// 左侧写 Markdown，右侧实时预览（防抖 350ms），顶部编辑 front-matter 字段。
/// 拖入图片或截屏后 Ctrl+V 都会自动转存到 source/images/yyyy/MM/ 并插入链接。
///
/// 用法：
/// new PostEditorWindow(blogRoot)                       → 新建文章
/// new PostEditorWindow(blogRoot, existing)             → 编辑已有内容（类型取 existing.Kind）
/// new PostEditorWindow(blogRoot, null, PostKind.Draft) → 新建草稿
/// new PostEditorWindow(blogRoot, null, PostKind.Page)  → 新建独立页面
///
/// 快捷键：
/// Ctrl+S     保存（不关窗）
/// Ctrl+Enter 保存并关闭
/// Esc        关闭（有未保存修改会先确认）
/// Ctrl+V     剪贴板是图片时转存并插入
/// </summary>
public partial class PostEditorWindow : Window
{
    private readonly string _blogRoot;
    private readonly PostService _postService;
    private readonly DispatcherTimer _previewTimer;
    private readonly PostKind _kind;

    /// <summary>
    /// 当前编辑对象。
    /// 新建保存成功后会由 null 变为刚创建的对象——否则用户再按一次 Ctrl+S
    /// 会把它当成「新建」又写一个文件出来。
    /// </summary>
    private PostMeta? _existingPost;

    private bool _loading;              // 初始化填充阶段，忽略脏标记
    private bool _dirty;                // 是否有未保存修改
    private bool _saving;               // 保存进行中，防止连按快捷键重入
    private bool _fileNameTouched;      // 用户是否手动改过文件名

    /// <summary>保存成功后的文件名，供列表页显示提示。</summary>
    public string SavedFileName { get; private set; } = string.Empty;

    /// <summary>调试用：启动后自动打开「历史版本」窗口（配合 --screenshot 验证界面）。</summary>
    public static bool DebugOpenHistory { get; set; }

    // ------------------------------------------------------------------

    public PostEditorWindow(string blogRoot) : this(blogRoot, null, PostKind.Post) { }

    public PostEditorWindow(string blogRoot, PostMeta? existingPost)
        : this(blogRoot, existingPost, existingPost?.Kind ?? PostKind.Post) { }

    public PostEditorWindow(string blogRoot, PostMeta? existingPost, PostKind kind)
    {
        InitializeComponent();

        _blogRoot = blogRoot;
        _existingPost = existingPost;
        _kind = existingPost?.Kind ?? kind;
        _postService = new PostService(blogRoot);

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };

        Loaded += OnLoaded;
        Closing += OnClosing;

        // 窗口级按键：先于文本框处理，Ctrl+S 无论在哪个输入框里都能生效
        PreviewKeyDown += OnPreviewKeyDown;

        // 文件名联动：新建时标题变化自动生成文件名，除非用户自己改过
        TitleBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            MarkDirty();

            if (_existingPost is null && !_fileNameTouched)
            {
                _loading = true;
                FileNameBox.Text = PostService.SanitizeFileName(TitleBox.Text);
                _loading = false;
            }
        };

        FileNameBox.TextChanged += (_, _) =>
        {
            if (_loading || _existingPost is not null) return;
            _fileNameTouched = true;
            MarkDirty();
        };

        DateBox.TextChanged += (_, _) => MarkDirty();
        TagsBox.TextChanged += (_, _) => MarkDirty();
        CategoriesBox.TextChanged += (_, _) => MarkDirty();
        TopCheck.Checked += (_, _) => MarkDirty();
        TopCheck.Unchecked += (_, _) => MarkDirty();
        CommentsCheck.Checked += (_, _) => MarkDirty();
        CommentsCheck.Unchecked += (_, _) => MarkDirty();
    }

    /// <summary>当前内容类型的中文名。</summary>
    private string KindWord => _kind switch
    {
        PostKind.Draft => "草稿",
        PostKind.Page => "页面",
        _ => "文章"
    };

    // ==================================================================
    // 初始化
    // ==================================================================

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;

        try
        {
            ApplyKindLayout();

            if (_existingPost is not null)
            {
                Title = $"编辑{KindWord} · {_existingPost.FileName}";
                TxtHeader.Text = $"编辑{KindWord} · {_existingPost.RelativePath}";

                TitleBox.Text = _existingPost.Title;
                DateBox.Text = (_existingPost.Date ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");

                FileNameBox.Text = _existingPost.FileName;
                FileNameBox.IsReadOnly = true;
                FileNameBox.ToolTip = "编辑已有内容时不修改文件名，避免已有链接失效。如需改名，请重命名文件后重新打开。";

                TagsBox.Text = string.Join(", ", _existingPost.Tags);
                CategoriesBox.Text = string.Join(", ", _existingPost.Categories);

                TopCheck.IsChecked = _existingPost.Top;
                CommentsCheck.IsChecked = _existingPost.Comments;

                Editor.Text = _existingPost.Body.TrimStart('\n');

                // 只有已有内容才有历史可看，新建时隐藏这个按钮
                BtnHistory.Visibility = Visibility.Visible;
            }
            else
            {
                Title = "新建" + KindWord;
                TxtHeader.Text = BuildNewHeader();

                DateBox.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                CommentsCheck.IsChecked = true;
                TopCheck.IsChecked = false;

                Editor.Text = string.Empty;
            }

            UpdateWordCount();
        }
        finally
        {
            _loading = false;
            _dirty = false;
        }

        UpdatePreview();

        TitleBox.Focus();
        TitleBox.SelectAll();

        // 调试用：等布局完成后再弹历史窗口，否则截出来的窗口尺寸可能不对
        if (DebugOpenHistory && _existingPost is not null)
        {
            _ = Dispatcher.BeginInvoke(new Action(() => BtnHistory_Click(this, new RoutedEventArgs())),
                DispatcherPriority.Background);
        }
    }

    private string BuildNewHeader() => _kind switch
    {
        PostKind.Draft => "新建草稿 · 将保存到 source/_drafts（站点上不会显示，发布后才移到 _posts）",
        PostKind.Page => "新建页面 · 将保存到 source/{文件名}/index.md，访问地址形如 /{文件名}/",
        _ => "新建文章 · 将保存到 source/_posts"
    };

    /// <summary>
    /// 按类型调整表单：
    /// 独立页面写 tags / categories / top 没有语义（Hexo 不会用它们做归档），
    /// 与其让用户填了以为生效，不如直接藏起来。
    /// </summary>
    private void ApplyKindLayout()
    {
        bool isPage = _kind == PostKind.Page;
        var visibility = isPage ? Visibility.Collapsed : Visibility.Visible;

        LblTags.Visibility = visibility;
        TagsBox.Visibility = visibility;
        LblCategories.Visibility = visibility;
        CategoriesBox.Visibility = visibility;
        TopCheck.Visibility = visibility;
        CommentsCheck.Visibility = visibility;
        TxtMetaHint.Visibility = visibility;
    }

    // ==================================================================
    // 快捷键
    // ==================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        // Ctrl+S：保存但留在当前窗口，方便边写边存
        if (ctrl && e.Key == Key.S)
        {
            e.Handled = true;
            Save(closeAfter: false);
            return;
        }

        // Ctrl+Enter：保存并关闭，行为与「保存」按钮一致
        if (ctrl && (e.Key == Key.Enter || e.Key == Key.Return))
        {
            e.Handled = true;
            Save(closeAfter: true);
            return;
        }

        // Esc：关闭。有未保存修改时 OnClosing 会拦一次
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Close();
            return;
        }

        // Ctrl+V：只在「焦点在正文里 + 剪贴板确实是图片」时接管；
        // 其余情况一律放行，否则会把正常的文字粘贴吃掉
        if (ctrl && e.Key == Key.V && Editor.IsKeyboardFocusWithin)
        {
            if (TryPasteImage())
                e.Handled = true;
        }
    }

    // ==================================================================
    // 历史版本
    // ==================================================================

    private void BtnHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_existingPost is null)
            return;

        var dialog = new PostHistoryWindow(_postService, _existingPost) { Owner = this };

        if (dialog.ShowDialog() == true && dialog.Restored)
        {
            ReloadFromDisk();

            ShowMessage("已恢复到选中的版本。\n\n如果恢复得不合适，再打开「历史版本」还能退回刚才那一份。",
                "已恢复", MessageBoxImage.Information);
        }
    }

    /// <summary>
    /// 从磁盘重新读取当前内容并刷新界面。
    /// 恢复历史版本之后必须走这一步：文件已经被替换，界面里还是旧内容，
    /// 此时再点保存会把恢复的内容又覆盖回去。
    /// </summary>
    private void ReloadFromDisk()
    {
        if (_existingPost is null)
            return;

        PostMeta fresh;

        try
        {
            fresh = _postService.ReadPost(_existingPost.FilePath, _kind);
        }
        catch (Exception ex)
        {
            ShowMessage($"重新读取文件失败：\n{ex.Message}", "读取失败", MessageBoxImage.Error);
            return;
        }

        // 同步到当前对象，保证后续保存基于最新读到的 front-matter，
        // 而不是恢复之前的那一份
        _existingPost.Title = fresh.Title;
        _existingPost.DateText = fresh.DateText;
        _existingPost.Date = fresh.Date;
        _existingPost.Updated = fresh.Updated;
        _existingPost.Tags = fresh.Tags;
        _existingPost.Categories = fresh.Categories;
        _existingPost.Top = fresh.Top;
        _existingPost.Comments = fresh.Comments;
        _existingPost.Body = fresh.Body;
        _existingPost.FrontMatter = fresh.FrontMatter;

        _loading = true;

        try
        {
            TitleBox.Text = fresh.Title;
            DateBox.Text = (fresh.Date ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
            TagsBox.Text = string.Join(", ", fresh.Tags);
            CategoriesBox.Text = string.Join(", ", fresh.Categories);
            TopCheck.IsChecked = fresh.Top;
            CommentsCheck.IsChecked = fresh.Comments;

            Editor.Text = fresh.Body.TrimStart('\n');
            UpdateWordCount();
        }
        finally
        {
            _loading = false;
            _dirty = false;   // 界面内容与磁盘一致，不再算「未保存」
        }

        UpdatePreview();
    }

    // ==================================================================
    // 保存
    // ==================================================================

    private void BtnSave_Click(object sender, RoutedEventArgs e) => Save(closeAfter: true);

    /// <summary>
    /// 保存。<paramref name="closeAfter"/> 为 true 时保存后关闭窗口（Ctrl+Enter / 「保存」按钮），
    /// 为 false 时留在窗口（Ctrl+S）。
    /// </summary>
    private void Save(bool closeAfter)
    {
        if (_saving)
            return;

        string title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            ShowMessage("标题不能为空。", "提示", MessageBoxImage.Warning);
            TitleBox.Focus();
            return;
        }

        DateTime? date = PostMeta.ParseDate(DateBox.Text);
        if (date is null)
        {
            ShowMessage("日期格式无法识别。\n\n请使用：yyyy-MM-dd HH:mm:ss\n例如：2026-11-20 20:30:00",
                "日期格式错误", MessageBoxImage.Warning);
            DateBox.Focus();
            DateBox.SelectAll();
            return;
        }

        _saving = true;

        try
        {
            if (_existingPost is null)
                SaveAsNew(title, date.Value);
            else
                SaveExisting(title, date.Value);
        }
        catch (UnauthorizedAccessException ex)
        {
            ShowMessage($"没有写入权限，保存失败：\n{ex.Message}", "保存失败", MessageBoxImage.Error);
            return;
        }
        catch (IOException ex)
        {
            ShowMessage($"写入文件失败：\n{ex.Message}\n\n可能文件正被编辑器占用，请关闭后再试。",
                "保存失败", MessageBoxImage.Error);
            return;
        }
        catch (Exception ex)
        {
            ShowMessage($"保存时出错：\n{ex.Message}", "保存失败", MessageBoxImage.Error);
            return;
        }
        finally
        {
            _saving = false;
        }

        _dirty = false;

        if (closeAfter)
        {
            DialogResult = true;
            return;
        }

        // 不关窗时给一条明确反馈，否则用户按了 Ctrl+S 却看不出有没有生效
        var (words, minutes) = PostMeta.CountWords(Editor.Text);
        TxtStatus.Text = words == 0
            ? $"已保存：{SavedFileName}"
            : $"已保存：{SavedFileName} · {words} 字 · 约 {minutes} 分钟读完";
    }

    private void SaveAsNew(string title, DateTime date)
    {
        string rawName = FileNameBox.Text.Trim();
        if (rawName.Length == 0)
            rawName = PostService.SanitizeFileName(title);
        if (rawName.Length == 0)
            rawName = DateTime.Now.ToString("yyyyMMddHHmmss");

        // 页面按目录名建站内路径，取文件名部分即可（用户可能顺手输入 a.md）
        string nameWithoutExt = Path.GetFileNameWithoutExtension(rawName);

        var meta = new PostMeta
        {
            Kind = _kind,
            Title = title,
            Date = date,
            DateText = PostMeta.FormatDate(date),
            Updated = date,                       // 新内容的 updated 与 date 一致
            Tags = SplitList(TagsBox.Text),
            Categories = SplitList(CategoriesBox.Text),
            Top = TopCheck.IsChecked == true,
            Comments = CommentsCheck.IsChecked == true
        };

        string path = _postService.CreateNew(nameWithoutExt, meta, Editor.Text, _kind);
        SavedFileName = Path.GetFileName(path);

        // 关键：立刻切换到「编辑已有」状态。
        // 否则再按一次 Ctrl+S 会把它当新建，同内容又多出一个文件。
        try
        {
            var created = _postService.ReadPost(path, _kind);
            _existingPost = created;

            FileNameBox.Text = created.FileName;
            FileNameBox.IsReadOnly = true;
            BtnHistory.Visibility = Visibility.Visible;

            Title = $"编辑{KindWord} · {created.FileName}";
            TxtHeader.Text = $"编辑{KindWord} · {created.RelativePath}";

            if (_kind == PostKind.Page)
                TxtHeader.Text += "（访问地址：/" + Path.GetFileName(Path.GetDirectoryName(path)) + "/）";
        }
        catch (Exception ex)
        {
            // 文件已经写成功了，只是没切到编辑态；不影响这次保存的结果
            LogService.Warn($"新建内容后回读失败：{path}（{ex.Message}）");
        }
    }

    private void SaveExisting(string title, DateTime date)
    {
        var meta = _existingPost!;

        meta.Title = title;
        meta.Date = date;
        meta.DateText = PostMeta.FormatDate(date);
        meta.Updated = DateTime.Now;              // 编辑已有内容，updated 记为当前时间
        meta.Tags = SplitList(TagsBox.Text);
        meta.Categories = SplitList(CategoriesBox.Text);
        meta.Top = TopCheck.IsChecked == true;
        meta.Comments = CommentsCheck.IsChecked == true;

        _postService.Save(meta, Editor.Text);
        SavedFileName = meta.FileName;
    }

    /// <summary>标签/分类输入：支持中英文逗号、分号、换行分隔。</summary>
    private static List<string> SplitList(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new List<string>();

        return text
            .Split(new[] { ',', '，', ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ==================================================================
    // 预览
    // ==================================================================

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;

        UpdateWordCount();
        MarkDirty();

        // 防抖：停止输入 350ms 后才重新渲染，避免每个按键都重建 FlowDocument
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void UpdateWordCount()
    {
        var (words, minutes) = PostMeta.CountWords(Editor.Text);
        TxtStatus.Text = words == 0
            ? "空文章"
            : $"{words} 字 · 约 {minutes} 分钟读完";
    }

    private void UpdatePreview()
    {
        try
        {
            string baseDir = _existingPost is not null
                ? Path.GetDirectoryName(_existingPost.FilePath) ?? _postService.PostsDirectory
                : _postService.GetRootDirectory(_kind);

            Preview.Document = MarkdownRenderer.Render(Editor.Text, baseDir, _blogRoot);
        }
        catch (Exception ex)
        {
            var doc = new FlowDocument();
            doc.Blocks.Add(new Paragraph(new Run("预览渲染失败：" + ex.Message)));
            Preview.Document = doc;
        }
    }

    // ==================================================================
    // 图片：拖拽 + 粘贴
    // ==================================================================

    private void Editor_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Editor_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
            return;

        var images = files
            .Where(f => File.Exists(f) && PostService.IsImageExtension(Path.GetExtension(f)))
            .ToList();

        if (images.Count == 0)
        {
            ShowMessage("只支持拖入图片文件：png / jpg / jpeg / gif / webp / bmp / svg / avif。",
                "文件类型不支持", MessageBoxImage.Information);
            return;
        }

        // 插入到鼠标释放的位置；取不到就用当前光标位置
        int index = Editor.GetCharacterIndexFromPoint(e.GetPosition(Editor), true);
        if (index < 0) index = Editor.CaretIndex;

        var sb = new StringBuilder();
        var failures = new List<string>();

        foreach (string image in images)
        {
            try
            {
                sb.Append(_postService.ImportImage(image)).Append('\n');
            }
            catch (Exception ex)
            {
                failures.Add($"{Path.GetFileName(image)}：{ex.Message}");
            }
        }

        if (sb.Length > 0)
            InsertMarkdown(sb.ToString(), index);

        if (failures.Count > 0)
        {
            ShowMessage("以下图片转存失败：\n\n" + string.Join("\n", failures),
                "部分图片未插入", MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// 把剪贴板里的图片转存并插入链接。
    /// 返回 false 表示剪贴板里没有图片，调用方应放行默认的粘贴行为。
    /// </summary>
    private bool TryPasteImage()
    {
        BitmapSource? image;

        try
        {
            if (!Clipboard.ContainsImage())
                return false;

            image = Clipboard.GetImage();
        }
        catch
        {
            // 剪贴板被别的程序占用时读取会抛异常，这种情况按「没有图片」处理
            return false;
        }

        if (image is null)
            return false;

        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));

            byte[] png;
            using (var ms = new MemoryStream())
            {
                encoder.Save(ms);
                png = ms.ToArray();
            }

            string markdown = _postService.ImportClipboardImage(png);
            InsertMarkdown(markdown + "\n", Editor.CaretIndex);
            return true;
        }
        catch (Exception ex)
        {
            ShowMessage($"粘贴图片失败：\n{ex.Message}", "粘贴失败", MessageBoxImage.Warning);
            return true;   // 已经提示过了，别再让默认粘贴往下走
        }
    }

    /// <summary>在指定位置插入 Markdown 片段，并保证不黏在上一行文字末尾。</summary>
    private void InsertMarkdown(string markdown, int index)
    {
        string text = Editor.Text;

        if (index < 0 || index > text.Length)
            index = Editor.CaretIndex;

        if (index < 0 || index > text.Length)
            index = text.Length;

        // 保证图片链接不会黏在上一行文字末尾
        string prefix = index > 0 && text[index - 1] != '\n' ? "\n" : string.Empty;
        string insert = prefix + markdown;

        Editor.Text = text.Insert(index, insert);
        Editor.CaretIndex = index + insert.Length;
        Editor.Focus();

        MarkDirty();
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    // ==================================================================
    // 关闭确认
    // ==================================================================

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_dirty)
            return;

        var result = MessageBox.Show(this,
            "当前修改还没有保存，确定要关闭吗？\n\n关闭后本次修改会丢失。",
            "有未保存的修改", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
            e.Cancel = true;
    }

    private void MarkDirty()
    {
        if (_loading) return;
        _dirty = true;
    }

    private void ShowMessage(string text, string caption, MessageBoxImage icon)
    {
        MessageBox.Show(this, text, caption, MessageBoxButton.OK, icon);
    }
}
