using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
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
    private static App? _current;

    /// <summary>
    /// Gets the application's service provider for resolving ViewModels and services.
    /// </summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        _current = this;
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>
    /// Switches the Frosted-Prism theme at runtime between Dark and Light. The tokens in
    /// App.axaml are keyed by ThemeVariant, so posting to the UI dispatcher flips every
    /// DynamicResource-bound glass surface immediately. No rebuild required.
    /// </summary>
    public static void SetThemeVariant(ThemeVariant variant)
    {
        // Ensure the theme request is applied on the UI dispatcher thread.
        var app = _current;
        if (app != null)
        {
            Dispatcher.UIThread.Post(() => app.RequestedThemeVariant = variant);
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        // Build the DI container with core services registered.
        // Log output goes to the Debug provider and an optional, per-user LocalApplicationData file.
        var logFilePath = Shotlink.Core.Logging.LoggingBuilderExtensions.DefaultLogFilePath();
        // Read an optional --log-level <error|warning|info> flag so the verbosity is configurable
        // at startup. Unknown/missing values fall back to the default 'info' level.
        var logLevel = Shotlink.Core.Logging.LoggingBuilderExtensions.ParseLogLevel(
            ProgramArgs.GetValue(Environment.GetCommandLineArgs(), ProgramArgs.LogLevelFlag));
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.SetMinimumLevel(logLevel).AddDebug().AddFileLogger(logFilePath, logLevel));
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

        // Do NOT initialize the database at startup. The production SQLite database is created
        // lazily (via MigrateAsync) only when a project is actually created or opened through
        // ProjectService. This keeps a fresh first run from creating shotlink.db or seeding a
        // default project; the launcher is the first thing shown.

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Last-resort error handlers: anything that escapes the UI is logged to the file.
            Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            var mainWindow = new MainWindow(Services.GetRequiredService<ILogger<MainWindow>>());
            // Resolve the ViewModel from DI so dependencies are injected.
            var vm = new MainWindowViewModel(
                Services.GetRequiredService<DbContextOptions<ProductionContext>>(),
                Services,
                Services.GetRequiredService<IProjectService>(),
                Services.GetRequiredService<ILogger<MainWindowViewModel>>(),
                Services.GetRequiredService<ILogger<ShotListViewModel>>(),
                Services.GetRequiredService<ILogger<FolderBrowserViewModel>>(),
                Services.GetRequiredService<ILogger<ProjectBarViewModel>>(),
                Services.GetRequiredService<ILogger<TransferPaneViewModel>>(),
                Services.GetRequiredService<PathResolver>());
            mainWindow.DataContext = vm;
            // Wire the Core project commands to the Desktop dialogs (New/Open/Save-As).
            mainWindow.WireProjectDialogs(
                Services.GetRequiredService<IDesktopProjectDialogService>());
            // Wire the Core Show About command to the Desktop About dialog.
            vm.ProjectBar.ShowAboutHandler = () =>
                new Views.Dialogs.AboutDialog().ShowDialog(mainWindow);
     
            // Wire the Core project-not-found handler to the Desktop persistent modal. This is the dialog
            // the transient status bar falls back to when a project's file is missing.
            vm.ProjectBar.ShowProjectNotFoundDialog = () =>
                Services.GetRequiredService<IDesktopProjectDialogService>()
                    .ShowProjectNotFoundDialogAsync("This project has been moved or deleted.");
            // Wire the Core duplicate-project-name handler to the same persistent modal, so the
            // File > New Project failure stays visible instead of auto-clearing after 10s.
            vm.ProjectBar.ShowDuplicateProjectNameDialog = () =>
                Services.GetRequiredService<IDesktopProjectDialogService>()
                    .ShowDuplicateProjectNameDialogAsync(ProjectBarViewModel.DuplicateProjectNameMessage);
            // Populate the File -> Open Recent submenu once (reads recent projects and
            // enables the menu when there are any). Fire-and-forget; the view model updates
            // the bound submenu after it finishes.
            _ = vm.ProjectBar.LoadRecentAsync();

            // Wire the Core Exit command to closing the window. The command fires and raises
            // ExitRequested, but nothing handled it, so File > Exit did nothing.
            vm.ProjectBar.ExitRequested += () => mainWindow.Close();

            // Wire up the Desktop-side transient status bar auto-clear (10 seconds).
            mainWindow.StartStatusBarAutoClear(vm);

            // Wire the Core Copy to Folders command to the Desktop dialog. The Core command cannot
            // reference Avalonia, so the Desktop layer supplies the handler that opens the dialog
            // and invokes the Core ClipFolderExporter against the active project's store.
            vm.CopyToFoldersHandler = () => mainWindow.RunCopyToFoldersAsync(
                Services.GetRequiredService<Shotlink.Core.Projects.ClipFolderExporter>(), vm);

            // Wire the Core Toggle Player command to the Desktop video player coordinator. The Core
            // command cannot reference Avalonia, so the Desktop layer supplies the coordinator (which
            // owns the shared LibVLC engine) and hands it the IActivePlayer glue (the view model) so it
            // observes clip/page changes. Constructed here — never via DI — because its IActivePlayer
            // dependency must be this exact view model instance, and DI cannot bind an interface to a
            // manually-constructed singleton without creating a second MainWindowViewModel.
            var playerCoordinator = new VideoPlayerCoordinator(
                vm,
                new VideoMediaResolver(Services.GetRequiredService<PathResolver>()),
                Services.GetRequiredService<ILogger<VideoPlayerCoordinator>>(),
                vm.ShowTransientStatus);
            vm.TogglePlayerHandler = () => playerCoordinator.Toggle();

            desktop.MainWindow = mainWindow;
            // Keep the desktop lifetime alive until native player disposal has completed.
            // An async Closed handler cannot delay Avalonia's last-window shutdown.
            AsyncWindowShutdown.Attach(mainWindow, async () =>
            {
                try
                {
                    // Exiting mid-copy would otherwise leave a truncated file that looks complete.
                    if (!await vm.StopRunningWorkAsync(TimeSpan.FromSeconds(10)))
                        logger.LogWarning("Some work was still running when Shotlink closed.");
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error stopping running work during shutdown.");
                }

                try
                {
                    playerCoordinator.Close();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error closing the video window.");
                }

                try
                {
                    vm.Dispose();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error disposing the project view model.");
                }

                try
                {
                    await playerCoordinator.DisposeAsync();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error disposing the video player during shutdown.");
                }
            }, logger);
            mainWindow.Show();
            // Start only after the framework initialization callback has returned. Blocking
            // here with GetResult deadlocks Avalonia's UI dispatcher while ShowDialog waits
            // for its window to be opened, leaving the whole app unresponsive.
            var fileLoggingAvailable = Services.GetServices<ILoggerProvider>()
                .OfType<FileLoggerProvider>().All(provider => provider.IsAvailable);
            Dispatcher.UIThread.Post(async () =>
            {
                await ShowLauncherAsync(mainWindow, vm);
                if (!fileLoggingAvailable)
                    vm.ShowTransientStatus("File logging is unavailable. Check access to the local Shotlink logs folder.",
                        StatusBarSeverity.Warning);
            });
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
        var projectService = Services.GetRequiredService<IProjectService>();
        var launcher = new LauncherModal(Services.GetRequiredService<IRecentProjectStore>(), owner);
        launcher.NewProjectHandler = () => dialogService.ShowNewProjectDialogAsync(launcher);
        launcher.OpenProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(launcher);
        launcher.LoadProjectHandler = async result =>
        {
            try
            {
                if (result.Action == LauncherResult.LauncherAction.Open && !string.IsNullOrWhiteSpace(result.Path))
                    return await vm.ProjectBar.OpenProjectFromPathAsync(result.Path);

                var projectResult = result.Action switch
                {
                    LauncherResult.LauncherAction.Create when !string.IsNullOrWhiteSpace(result.Path) =>
                        await projectService.CreateAsync(
                            Path.GetFileNameWithoutExtension(result.Path),
                            Path.GetDirectoryName(result.Path)),
                    _ => null,
                };

                if (projectResult is null || !projectResult.Success)
                {
                    var message = projectResult?.Message ?? "Could not load the selected project.";
                    vm.ShowTransientStatus(message);
                    launcher.ShowError(message);
                    return false;
                }

                vm.ShowTransientStatus(projectResult.Message ?? "Project loaded.");
                return true;
            }
            catch (Exception ex)
            {
                Services.GetRequiredService<ILogger<App>>().LogError(ex, "Failed to load the selected project.");
                var message = $"Could not load the project: {ex.Message}";
                vm.ShowTransientStatus(message);
                launcher.ShowError(message);
                return false;
            }
        };

        try
        {
            await launcher.ShowDialog<LauncherResult>(owner);
        }
        catch (Exception ex)
        {
            Services.GetRequiredService<ILogger<App>>().LogError(ex, "Failed to show the launcher modal.");
        }
    }

    /// <summary>
    /// Handles exceptions that escape the UI dispatcher. Logs the exception type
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
