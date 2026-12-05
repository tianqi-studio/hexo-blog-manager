using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using HexoBlogManager.Models;
using HexoBlogManager.Services;

namespace HexoBlogManager.Views;

/// <summary>
/// 说说编辑窗口。
///
/// 左侧写内容，右侧实时预览（防抖 300ms）。
/// 内容会经过 Hexo 的渲染管线，所以 Markdown 与 HTML 都能写，预览也按 Markdown 渲染。
///
/// 两种用法：
/// new ShuoshuoEditorWindow(blogRoot, null, author, avatar)      → 新建
/// new ShuoshuoEditorWindow(blogRoot, existing, author, avatar)  → 编辑
/// </summary>
public partial class ShuoshuoEditorWindow : Window
{
    private readonly string _blogRoot;
    private readonly ShuoshuoItem _item;
    private readonly bool _isNew;
    private readonly DispatcherTimer _previewTimer;

    private bool _loading;
    private bool _saving;

    /// <summary>保存后的结果（新建或编辑后的对象）。</summary>
    public ShuoshuoItem Result => _item;

    public ShuoshuoEditorWindow(string blogRoot, ShuoshuoItem? existing, string defaultAuthor, string defaultAvatar)
    {
        InitializeComponent();

        _blogRoot = blogRoot;
        _isNew = existing is null;

        // 编辑时用副本：用户点「取消」不应该把改动留在原对象上
        _item = existing?.Clone() ?? new ShuoshuoItem
        {
            Author = defaultAuthor,
            Avatar = defaultAvatar,
            Date = DateTime.Now
        };

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            UpdatePreview();
        };

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;

        DateBox.TextChanged += (_, _) => UpdateWordCount();
        TagsBox.TextChanged += (_, _) => UpdateWordCount();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loading = true;

        try
        {
            Title = _isNew ? "新建说说" : "编辑说说";
            TxtHeader.Text = _isNew ? "新建说说" : "编辑说说 · " + _item.Date.ToString("yyyy-MM-dd HH:mm");

            DateBox.Text = (_item.Date == default ? DateTime.Now : _item.Date)
                .ToString("yyyy-MM-dd HH:mm:ss");
            AuthorBox.Text = _item.Author;
            AvatarBox.Text = _item.Avatar;
            TagsBox.Text = string.Join(", ", _item.Tags);
            ContentBox.Text = _item.Content;

            UpdateWordCount();
        }
        finally
        {
            _loading = false;
        }

        UpdatePreview();

        ContentBox.Focus();
        ContentBox.CaretIndex = ContentBox.Text.Length;
    }

    // ==================================================================
    // 快捷键
    // ==================================================================

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;

        if (ctrl && e.Key == Key.S)
        {
            e.Handled = true;
            Save();
            return;
        }

        if (ctrl && (e.Key == Key.Enter || e.Key == Key.Return))
        {
            e.Handled = true;
            Save();
            return;
        }

        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            DialogResult = false;
        }
    }

    // ==================================================================
    // 预览与字数
    // ==================================================================

    private void ContentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;

        UpdateWordCount();

        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void UpdateWordCount()
    {
        var (words, _) = PostMeta.CountWords(ContentBox.Text);
        int tagCount = BatchEditRequest.SplitInput(TagsBox.Text).Count;

        string text = words == 0 ? "空内容" : $"{words} 字";
        if (tagCount > 0)
            text += $" · {tagCount} 个标签";

        TxtStatus.Text = text;
    }

    private void UpdatePreview()
    {
        try
        {
            // 图片的相对路径按 source 目录解析，和站点上的行为一致
            string baseDir = Path.Combine(_blogRoot, "source");
            Preview.Document = MarkdownRenderer.Render(ContentBox.Text, baseDir, _blogRoot);
        }
        catch (Exception ex)
        {
            var doc = new FlowDocument();
            doc.Blocks.Add(new Paragraph(new Run("预览渲染失败：" + ex.Message)));
            Preview.Document = doc;
        }
    }

    // ==================================================================
    // 保存
    // ==================================================================

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void BtnSave_Click(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        if (_saving)
            return;

        string content = ContentBox.Text ?? string.Empty;

        if (content.Trim().Length == 0)
        {
            MessageBox.Show(this, "内容不能为空。\n\n说说至少要有一句话。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            ContentBox.Focus();
            return;
        }

        DateTime? date = PostMeta.ParseDate(DateBox.Text);

        if (date is null)
        {
            MessageBox.Show(this,
                "时间格式无法识别。\n\n请使用：yyyy-MM-dd HH:mm:ss\n例如：2026-12-05 16:30:00",
                "时间格式错误", MessageBoxButton.OK, MessageBoxImage.Warning);
            DateBox.Focus();
            DateBox.SelectAll();
            return;
        }

        _saving = true;

        try
        {
            _item.Date = date.Value;
            _item.DateText = PostMeta.FormatDate(date.Value);
            _item.Author = (AuthorBox.Text ?? string.Empty).Trim();
            _item.Avatar = (AvatarBox.Text ?? string.Empty).Trim();
            _item.Tags = BatchEditRequest.SplitInput(TagsBox.Text);
            _item.Content = content.TrimEnd();

            DialogResult = true;
        }
        finally
        {
            _saving = false;
        }
    }
}
