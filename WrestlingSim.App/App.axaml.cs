using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using WrestlingSim.App.ViewModels;
using WrestlingSim.App.Views;

namespace WrestlingSim.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainViewModel(GameData.TryLoad(), () => desktop.Shutdown());
            desktop.MainWindow = new MainWindow { DataContext = main };
            // An unexpected error shows a message instead of closing the game.
            Dispatcher.UIThread.UnhandledException += (_, e) => { main.Report(e.Exception); e.Handled = true; };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
