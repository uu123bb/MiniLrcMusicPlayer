using System.Windows;
using System.Windows.Threading;
using MiniLrcMusicPlayer.Core.Models;
using MiniLrcMusicPlayer.Core.Services;
using MiniLrcMusicPlayer.Core.Services.Lyrics;
using MiniLrcMusicPlayer.Core.Services.Playback;
using MiniLrcMusicPlayer.Services;
using MiniLrcMusicPlayer.ViewModels;
using MiniLrcMusicPlayer.Views;
using Wpf.Ui.Appearance;
using WindowBackdropType = Wpf.Ui.Controls.WindowBackdropType;

namespace MiniLrcMusicPlayer;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("未观察到的任务异常", args.Exception);
            args.SetObserved();
        };

        try
        {
            FontCatalog.Initialize();
            Services = new AppServices();

            Resources["NotoSansSC"] = FontCatalog.Sc;
            Resources["NotoSansJP"] = FontCatalog.Jp;

            ApplyTheme(Services.Settings.Settings.Theme);

            var window = new MainWindow(Services);
            MainWindow = window;
            window.Show();
            Log.Info("主窗口已显示");

            if (Services.Settings.Settings.AutoCheckUpdates)
            {
                _ = Services.Update.AutoCheckAsync();
            }
        }
        catch (Exception ex)
        {
            Log.Error("启动失败", ex);
            MessageBox.Show("启动失败：" + ex.Message, "MiniLrcMusicPlayer", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    public static void ApplyTheme(string themeName)
    {
        ApplicationTheme theme;
        if (themeName == "Dark")
        {
            theme = ApplicationTheme.Dark;
        }
        else if (themeName == "Light")
        {
            theme = ApplicationTheme.Light;
        }
        else
        {
            theme = ApplicationThemeManager.GetSystemTheme() == SystemTheme.Light
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark;
        }

        try
        {
            ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica, true);
            Log.Info($"主题已应用：{themeName} → {theme}");
        }
        catch (Exception ex)
        {
            Log.Warn("应用主题失败：" + ex.Message);
        }
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("界面线程未处理异常", e.Exception);
        e.Handled = true;
        MessageBox.Show("发生了一个错误，已记录到日志：\n" + e.Exception.Message, "MiniLrcMusicPlayer", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Services?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn("退出清理失败：" + ex.Message);
        }

        base.OnExit(e);
    }
}
