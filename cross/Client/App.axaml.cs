using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace HaiDaoChuan.Client;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var view = new MainView();
            using var stream = AssetLoader.Open(new Uri("avares://HaiDaoChuan.Client/Assets/App.ico"));
            desktop.MainWindow = new Window
            {
                Title = "海盗传", Icon = new WindowIcon(stream),
                Width = 990, Height = 700, MinWidth = 360, MinHeight = 510,
                WindowStartupLocation = WindowStartupLocation.CenterScreen, Content = view
            };
            desktop.MainWindow.Closed += (_, _) => view.Dispose();
            desktop.Exit += (_, _) => view.Dispose();
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime mobile)
            mobile.MainViewFactory = () => new MainView();
        base.OnFrameworkInitializationCompleted();
    }
}
