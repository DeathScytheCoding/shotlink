using System;
using System.IO;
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
using Shotlink.Desktop.Views.Dialogs;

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
                // Wire the Core Show About command to the Desktop About dialog.
                vm.ProjectBar.ShowAboutHandler = () =>
                    new Views.Dialogs.AboutDialog().ShowDialog(mainWindow);
                // Populate the File -> Open Recent submenu once (reads recent projects and
                // enables the menu when there are any). Fire-and-forget; the view model updates
                // the bound submenu after it finishes.
                _ = vm.ProjectBar.LoadRecentAsync();

                // Wire up the Desktop-side transient status bar auto-clear (10 seconds).
                mainWindow.StartStatusBarAutoClear(vm);

                // Show the launcher modal. No project is loaded at startup: the launcher always
                // appears first and only opens a project once the user chooses New/Open. Once a
                // project is chosen it is made the active session, which triggers
                // SetProjectSessionAsync to repoint the shot list and load its shots.
                ShowLauncherAsync(mainWindow, vm).GetAwaiter().GetResult();
                desktop.MainWindow = mainWindow;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Shows the launcher modal on the given window. The launcher returns a <see cref="LauncherResult"/>
    /// describing whether the user wants to create a new project, open an existing one, or cancel.
    /// On create, the project is created and made active; on open, it is opened and made active; on
    /// cancel the app simply shows the main window with no project loaded.
    /// </summary>
    private static async Task ShowLauncherAsync(Window owner, MainWindowViewModel vm)
    {
        var dialogService = Services.GetRequiredService<IDesktopProjectDialogService>();
        var launcher = new LauncherModal(Services.GetRequiredService<IRecentProjectStore>());
        launcher.NewProjectHandler = () => dialogService.ShowNewProjectDialogAsync(launcher);
        launcher.OpenProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(launcher);

        LauncherResult result;
        try
        {
            result = await launcher.ShowDialog<LauncherResult>(owner);
        }
        catch (Exception ex)
        {
            var logger = Services.GetRequiredService<ILogger<App>>();
            logger.LogError(ex, "Failed to show the launcher modal.");
            return;
        }

        var projectService = Services.GetRequiredService<IProjectService>();

        switch (result.Action)
        {
            case LauncherResult.LauncherAction.Create:
                if (string.IsNullOrWhiteSpace(result.Path))
                    break;

                var directory = Path.GetDirectoryName(result.Path);
                var name = Path.GetFileNameWithoutExtension(result.Path);
                var created = await projectService.CreateAsync(name, directory);
                if (!created.Success)
                {
                    vm.ShowTransientStatus(created.Message ?? "Could not create the project.");
                    return;
                }

                // CreateAsync fires ProjectChanged, which repoints the shot list via
                // SetProjectSessionAsync.
                vm.ShowTransientStatus(created.Message ?? "Project created.");
                break;

            case LauncherResult.LauncherAction.Open:
                if (string.IsNullOrWhiteSpace(result.Path))
                    break;

                var opened = await projectService.OpenAsync(result.Path);
                if (!opened.Success)
                {
                    vm.ShowTransientStatus(opened.Message ?? "Could not open the project.");
                    return;
                }

                // OpenAsync fires ProjectChanged, which repoints the shot list via
                // SetProjectSessionAsync.
                vm.ShowTransientStatus(opened.Message ?? "Project opened.");
                break;

            case LauncherResult.LauncherAction.Cancel:
            default:
                // No project loaded; the main window is simply shown empty.
                break;
        }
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
