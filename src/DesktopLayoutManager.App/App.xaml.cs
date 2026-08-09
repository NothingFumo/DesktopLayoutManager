using System.Windows;

namespace DesktopLayoutManager.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 提权实例：执行清理后退出
        if (e.Args.Contains("--clean-display-cache"))
        {
            var window = new MainWindow { Visibility = Visibility.Hidden };
            window.RunCleanDisplayCacheAndExit();
            return;
        }

        new MainWindow().Show();
    }
}
