using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace MiniLrcMusicPlayer.Views;

public partial class TextInputDialog : FluentWindow
{
    public string? Result { get; private set; }

    public TextInputDialog(string title, string prompt, string initialText, string confirmText = "确定")
    {
        InitializeComponent();
        Bar.Title = title;
        Title = title;
        PromptText.Text = prompt;
        InputBox.Text = initialText;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Confirm();

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void InputBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Confirm();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private void Confirm()
    {
        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        Result = text;
        DialogResult = true;
    }

    public static string? Show(Window owner, string title, string prompt, string initialText)
    {
        var dialog = new TextInputDialog(title, prompt, initialText) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Result : null;
    }
}
