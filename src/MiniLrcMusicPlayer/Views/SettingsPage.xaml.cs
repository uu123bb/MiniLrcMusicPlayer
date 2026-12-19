using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using MiniLrcMusicPlayer.Services;
using MiniLrcMusicPlayer.ViewModels;

namespace MiniLrcMusicPlayer.Views;

public partial class SettingsPage : UserControl
{
    private readonly UpdateService _update;

    public SettingsPage(AppServices services)
    {
        InitializeComponent();
        DataContext = services.Main.Settings;
        _update = services.Update;
    }

    private void ProviderMoveUp_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ProviderOrderItemViewModel item)
        {
            item.MoveUp();
        }
    }

    private void ProviderMoveDown_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ProviderOrderItemViewModel item)
        {
            item.MoveDown();
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        await _update.CheckAsync();
    }

    private async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (!_update.CanInstall)
        {
            return;
        }

        var modeDescription = AppInfo.PackageKind == MiniLrcMusicPlayer.Core.Services.Updates.PackageKind.SingleFile
            ? "当前为单文件版：将下载新的 exe 并替换当前程序文件。"
            : "当前为文件夹版（zip）：将下载新的压缩包并覆盖当前解压目录。";
        var confirm = MessageBox.Show(
            $"发现新版本 {_update.LatestVersionText}（当前版本 {AppInfo.Version}）。\n\n{modeDescription}\n\n更新完成后应用会自动退出并重新启动。是否继续？",
            "下载并安装更新",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (await _update.DownloadAndInstallAsync())
        {
            // 更新脚本已启动并在等待本进程退出，关闭应用后由脚本替换文件并重新启动。
            Application.Current.Shutdown();
        }
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        _update.OpenReleasePage();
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
