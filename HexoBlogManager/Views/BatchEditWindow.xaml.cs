using System.Windows;
using HexoBlogManager.Models;

namespace HexoBlogManager.Views;

/// <summary>
/// 批量修改对话框。
///
/// 只负责收集用户想改什么，不碰文件——
/// 真正的写入、备份、失败汇总都在列表页统一处理，
/// 避免「窗口里写一半失败」这种难以收拾的中间状态。
/// </summary>
public partial class BatchEditWindow : Window
{
    private readonly int _targetCount;

    /// <summary>点击「应用」后填充的修改请求；取消时为一份空请求。</summary>
    public BatchEditRequest Request { get; } = new();

    public BatchEditWindow(int targetCount)
    {
        InitializeComponent();

        _targetCount = targetCount;

        TxtSummary.Text = $"将同时修改选中的 {targetCount} 个内容。留空的项不会被改动。";
        TxtHeader.Text = $"批量修改 {targetCount} 个内容";

        Loaded += (_, _) => AddTagsBox.Focus();
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void BtnApply_Click(object sender, RoutedEventArgs e)
    {
        var addTags = BatchEditRequest.SplitInput(AddTagsBox.Text);
        var removeTags = BatchEditRequest.SplitInput(RemoveTagsBox.Text);
        var addCategories = BatchEditRequest.SplitInput(AddCategoriesBox.Text);
        var removeCategories = BatchEditRequest.SplitInput(RemoveCategoriesBox.Text);

        // 同一个词既在「添加」又在「移除」里，用户大概率是填错了。
        // 这里直接拦下来，而不是按某个顺序悄悄执行一半。
        var conflict = addTags
            .Intersect(removeTags, StringComparer.CurrentCultureIgnoreCase)
            .Concat(addCategories.Intersect(removeCategories, StringComparer.CurrentCultureIgnoreCase))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (conflict.Count > 0)
        {
            MessageBox.Show(this,
                "同一个名称不能既添加又移除：\n\n" + string.Join("\n", conflict),
                "填写有冲突", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Request.AddTags.AddRange(addTags);
        Request.RemoveTags.AddRange(removeTags);
        Request.AddCategories.AddRange(addCategories);
        Request.RemoveCategories.AddRange(removeCategories);

        if (TopCombo.SelectedIndex == 1) Request.SetTop = true;
        else if (TopCombo.SelectedIndex == 2) Request.SetTop = false;

        if (CommentsCombo.SelectedIndex == 1) Request.SetComments = true;
        else if (CommentsCombo.SelectedIndex == 2) Request.SetComments = false;

        if (Request.IsEmpty)
        {
            MessageBox.Show(this,
                "还没有填写任何要修改的内容。\n\n如果只是想关掉这个窗口，点「取消」即可。",
                "没有可执行的修改", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 影响面再确认一次：批量操作最容易发生在「以为只改了一篇」的时候
        if (_targetCount >= 5)
        {
            var result = MessageBox.Show(this,
                $"即将修改 {_targetCount} 个内容，确定继续吗？",
                "批量修改确认", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

            if (result != MessageBoxResult.Yes)
                return;
        }

        DialogResult = true;
    }
}
