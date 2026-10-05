using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Database;
using Shotlink.Core.DependencyInjection;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop;

public partial class App : Application
{
    /// <summary>
    /// Gets the application's service provider for resolving ViewModels and services.
    /// </summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Initialize the database before the window is shown
        DatabaseService.InitializeAsync().GetAwaiter().GetResult();

        // Build the DI container with core services registered.
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddDebug());
        services.AddShotlinkCore();
        Services = services.BuildServiceProvider();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindow = new MainWindow();
            // Resolve the ViewModel from DI so dependencies are injected.
            var vm = new MainWindowViewModel(
                Services.GetRequiredService<Microsoft.EntityFrameworkCore.DbContextOptions<Shotlink.Core.Entities.ProductionContext>>(),
                Services.GetRequiredService<Shotlink.Core.Services.IFileScannerService>());
            mainWindow.DataContext = vm;
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
