using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Database;
using Shotlink.Core.DependencyInjection;
using Shotlink.Core.Entities;
using Shotlink.Core.Logging;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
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
        // Build the DI container with core services registered.
        // Log output goes to the Debug provider and to a timestamped file inside a
        // logs folder next to the executable (one file per application run).
        var logFilePath = Shotlink.Core.Logging.LoggingBuilderExtensions.DefaultLogFilePath();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddDebug().AddFileLogger(logFilePath));
        services.AddShotlinkCore();

        // Register the Desktop project dialog service after the core services so the Core view
        // models can be resolved first.
        services.AddSingleton<IDesktopProjectDialogService, DesktopProjectDialogService>();

        Services = services.BuildServiceProvider();

        var logger = Services.GetRequiredService<ILogger<App>>();

        // Always write a startup record so the log file exists and is useful even when
        // the run produces no errors.
        logger.LogInformation("Shotlink started.");
        logger.LogInformation(".NET runtime {DotNetVersion}", Environment.Version);
        logger.LogInformation("OS: {OS}", Environment.OSVersion);
        logger.LogInformation("Log file: {LogFilePath}", logFilePath);

        // Initialize the database before the window is shown.
        Exception? databaseInitializationException = null;
        try
        {
            DatabaseService.InitializeAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to initialize the database.");
            databaseInitializationException = ex;
        }

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Last-resort error handlers: anything that escapes the UI is logged to the file.
            Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            if (databaseInitializationException is not null)
            {
                // Keep the failed application from exposing features that require a
                // working database. Closing this window exits the application.
                desktop.MainWindow = CreateDatabaseInitializationErrorWindow(databaseInitializationException);
            }
            else
            {
                var mainWindow = new MainWindow();
                // Resolve the ViewModel from DI so dependencies are injected.
                var vm = new MainWindowViewModel(
                    Services.GetRequiredService<DbContextOptions<ProductionContext>>(),
                    Services.GetRequiredService<IFileScannerService>(),
                    Services.GetRequiredService<IProjectService>(),
                    Services.GetRequiredService<ILogger<MainWindowViewModel>>(),
                    Services.GetRequiredService<ILogger<ShotListViewModel>>(),
                    Services.GetRequiredService<ILogger<FolderBrowserViewModel>>(),
                    Services.GetRequiredService<ILogger<ProjectBarViewModel>>());
                mainWindow.DataContext = vm;
                // Wire the Core project commands to the Desktop dialogs (New/Open/Save-As).
                mainWindow.WireProjectDialogs(
                    Services.GetRequiredService<IDesktopProjectDialogService>());
                // Wire up the Desktop-side transient status bar auto-clear (10 seconds).
                mainWindow.StartStatusBarAutoClear(vm);
                // Load the persisted shots at startup so the list is populated immediately
                // after the window is shown, addressing the "data not retained across
                // restarts" UX gap. Any failure is surfaced through the shot list's status bar.
                _ = vm.InitializeAsync();
                desktop.MainWindow = mainWindow;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Window CreateDatabaseInitializationErrorWindow(Exception exception)
    {
        var closeButton = new Button
        {
            Content = "Close",
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            IsDefault = true
        };
        var window = new Window
        {
            Title = "Database initialization failed",
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Shotlink could not initialize its database, so the application cannot continue. Close this window and check the log for details before restarting.",
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = exception.Message,
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap
                    },
                    closeButton
                }
            }
        };

        closeButton.Click += (_, _) => window.Close();

        return window;
    }

    /// <summary>
    /// Handles exceptions that escape the UI dispatcher. Logs the full exception
    /// and shows a dialog instead of letting the application crash silently.
    /// </summary>
    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var logger = Services.GetRequiredService<ILogger<App>>();
        logger.LogError(e.Exception, "Unhandled exception on the UI dispatcher.");

        e.Handled = true;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } mainWindow })
        {
            var closeButton = new Button
            {
                Content = "Close",
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                IsDefault = true
            };
            var errorDialog = new Window
            {
                Title = "Unexpected error",
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Spacing = 16,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "An unexpected error occurred. The application may not work correctly. Please save your work and restart Shotlink.",
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap
                        },
                        new TextBlock
                        {
                            Text = e.Exception.Message,
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap
                        },
                        closeButton
                    }
                }
            };

            closeButton.Click += (_, _) => errorDialog.Close();
            _ = errorDialog.ShowDialog(mainWindow);
        }
    }

    /// <summary>
    /// Handles unhandled exceptions on non-UI threads. The process may still terminate,
    /// but the exception is recorded in the log file first.
    /// </summary>
    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        var logger = Services.GetRequiredService<ILogger<App>>();
        logger.LogError(
            e.ExceptionObject as Exception,
            "Unhandled exception on a background thread. Process is terminating: {IsTerminating}.",
            e.IsTerminating);
    }

    /// <summary>
    /// Handles exceptions from tasks that are never observed. Logs them and marks
    /// them as observed so the process is not terminated.
    /// </summary>
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var logger = Services.GetRequiredService<ILogger<App>>();
        logger.LogError(e.Exception, "Unobserved task exception.");
        e.SetObserved();
    }
}
