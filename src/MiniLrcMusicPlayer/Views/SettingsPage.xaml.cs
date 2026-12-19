using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Navigation;
using MiniLrcMusicPlayer.Services;

namespace MiniLrcMusicPlayer.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage(AppServices services)
    {
        InitializeComponent();
        DataContext = services.Main.Settings;
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // 忽略无法打开浏览器的情况
        }

        e.Handled = true;
    }
}
