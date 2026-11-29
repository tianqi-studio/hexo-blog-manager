using System.Windows;

namespace HexoBlogManager.Views;

/// <summary>
/// 通用单行输入对话框。
/// WPF 没有内置的 InputBox，而给档案改名这种场景又不值得引入 WinForms 依赖，
/// 所以做一个最小实现：标题 + 提示 + 一个输入框 + 可选的校验回调。
/// </summary>
public partial class PromptWindow : Window
{
    private readonly Func<string, string?>? _validate;

    /// <summary>用户点击「确定」后输入的内容（已 Trim）。</summary>
    public string Value { get; private set; } = string.Empty;

    /// <param name="title">窗口标题。</param>
    /// <param name="hint">输入框上方的说明文字。</param>
    /// <param name="initial">初始值，并全选，方便直接覆盖。</param>
    /// <param name="validate">校验回调：返回 null 表示通过，返回字符串表示错误原因。</param>
    public PromptWindow(string title, string hint, string initial = "", Func<string, string?>? validate = null)
    {
        InitializeComponent();

        Title = title;
        TxtTitle.Text = title;
        TxtHint.Text = hint;
        InputBox.Text = initial;
        _validate = validate;

        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        string value = (InputBox.Text ?? string.Empty).Trim();

        if (_validate is not null)
        {
            string? error = _validate(value);

            if (error is not null)
            {
                TxtError.Text = error;
                TxtError.Visibility = Visibility.Visible;
                InputBox.Focus();
                InputBox.SelectAll();
                return;
            }
        }

        Value = value;
        DialogResult = true;
    }

    /// <summary>便捷调用：返回 null 表示用户取消。</summary>
    public static string? Ask(Window? owner, string title, string hint, string initial = "",
        Func<string, string?>? validate = null)
    {
        var dialog = new PromptWindow(title, hint, initial, validate) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }
}
