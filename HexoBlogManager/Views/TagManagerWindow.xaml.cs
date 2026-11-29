using System.Windows;
using System.Windows.Controls;
using HexoBlogManager.Models;

namespace HexoBlogManager.Views;

/// <summary>
/// 标签管理窗口：列出标签及其使用数量，把一个标签批量改成另一个名字。
///
/// 只做「重命名」这一件事。合并标签可以用它完成（把 A 改成 B，若 B 已存在会自动去重），
/// 删除标签则用批量修改里的「移除标签」——两件事的入口分开，避免一次操作改太多东西。
/// </summary>
public partial class TagManagerWindow : Window
{
    private readonly List<PostMeta> _posts;

    /// <summary>用户确认重命名后，原始标签名。</summary>
    public string? RenameFrom { get; private set; }

    /// <summary>用户确认重命名后，新标签名。</summary>
    public string RenameTo { get; private set; } = string.Empty;

    public TagManagerWindow(List<PostMeta> posts, PostKind kind)
    {
        InitializeComponent();

        _posts = posts ?? new List<PostMeta>();

        TxtScope.Text = kind switch
        {
            PostKind.Draft => "当前范围：草稿。重命名会改写 source/_drafts 下所有使用该标签的文件。",
            PostKind.Page => "当前范围：独立页面（页面通常不含标签）。",
            _ => "当前范围：文章。重命名会改写 source/_posts 下所有使用该标签的文件。"
        };

        LoadTags();
    }

    private void LoadTags()
    {
        // 标签统计要在「忽略大小写」下合并：Hexo 里 Hexo 和 hexo 是同一个标签
        var usages = _posts
            .SelectMany(p => p.Tags)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(t => t, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new TagUsage { Name = g.Key, Count = g.Count() })
            .OrderByDescending(u => u.Count)
            .ThenBy(u => u.Name, StringComparer.CurrentCulture)
            .ToList();

        TagList.ItemsSource = usages;

        if (usages.Count == 0)
        {
            TxtEmptyTags.Visibility = Visibility.Visible;
            return;
        }

        TxtEmptyTags.Visibility = Visibility.Collapsed;
        TagList.SelectedIndex = 0;
    }

    private void TagList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TagList.SelectedItem is not TagUsage usage)
        {
            TxtSelectedTag.Text = "—";
            NewNameBox.Text = string.Empty;
            NewNameBox.IsEnabled = false;
            BtnRename.IsEnabled = false;
            TxtPreview.Text = "先在左侧选一个标签。";
            return;
        }

        TxtSelectedTag.Text = usage.Name;
        NewNameBox.Text = usage.Name;
        NewNameBox.IsEnabled = true;
        BtnRename.IsEnabled = true;
        NewNameBox.Focus();
        NewNameBox.SelectAll();

        TxtPreview.Text = $"将影响 {usage.Count} 个内容的 front-matter。" +
                          "\n改写前会为每个文件留一份历史备份。";
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void BtnRename_Click(object sender, RoutedEventArgs e)
    {
        if (TagList.SelectedItem is not TagUsage usage)
        {
            MessageBox.Show(this, "请先在左侧选一个标签。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string newName = (NewNameBox.Text ?? string.Empty).Trim();

        if (newName.Length == 0)
        {
            MessageBox.Show(this, "新标签名不能为空。\n\n如果想去掉这个标签，请用列表页的「批量 → 移除标签」。",
                "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            NewNameBox.Focus();
            return;
        }

        if (string.Equals(newName, usage.Name, StringComparison.CurrentCulture))
        {
            MessageBox.Show(this, "新旧名称相同，没有需要修改的内容。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 目标名称已存在 = 合并操作，要说清楚后果
        bool merging = _posts
            .SelectMany(p => p.Tags)
            .Any(t => string.Equals(t, newName, StringComparison.CurrentCultureIgnoreCase));

        string message = merging
            ? $"「{usage.Name}」将合并到已存在的「{newName}」。\n\n" +
              $"影响 {usage.Count} 个内容。同一个内容里如果两个标签都有，会去重成一个。\n\n确定继续吗？"
            : $"把标签「{usage.Name}」重命名为「{newName}」？\n\n" +
              $"影响 {usage.Count} 个内容，改写前会自动留历史备份。";

        var result = MessageBox.Show(this, message, merging ? "合并标签确认" : "重命名确认",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

        if (result != MessageBoxResult.Yes)
            return;

        RenameFrom = usage.Name;
        RenameTo = newName;
        DialogResult = true;
    }
}
