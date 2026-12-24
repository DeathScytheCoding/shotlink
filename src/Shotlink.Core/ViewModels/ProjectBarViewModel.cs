using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Projects;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Core-only command surface for project lifecycle actions (New/Open/Save/Save-As/Close/Exit and
/// recent-project reopening). This view model owns no UI framework dependency and hosts no dialogs;
/// it only coordinates <see cref="IProjectService"/> and reports user-facing messages through the
/// shared bottom-center status bar. The Desktop layer supplies the New/Open/Save-As dialogs by
/// assigning <see cref="NewProjectHandler"/>, <see cref="OpenProjectHandler"/>, and
/// <see cref="SaveAsProjectHandler"/>.
/// </summary>
public partial class ProjectBarViewModel : BaseViewModel
{
    private readonly IProjectService _projectService;
    private readonly ILogger<ProjectBarViewModel> _logger;

    /// <summary>
    /// Records the latest project message and raises it so the window's status bar shows it.
    /// </summary>
    public void ShowTransientStatus(string message, StatusBarSeverity severity = StatusBarSeverity.Normal)
    {
        StatusBarMessage = message;
        RaiseStatus(message, severity);
    }

    private void ShowResult(IProjectResult result, string fallback = "") =>
        ShowTransientStatus(result.Message ?? fallback,
            result.Success || result.Error is OperationCanceledException
                ? StatusBarSeverity.Normal : StatusBarSeverity.Error);

    /// <summary>Saves, exports and imports that must be cancelled or awaited on close and exit.</summary>
    public OperationTracker Operations { get; } = new();

    /// <summary>Reports whether a media scan is still writing to the active project.</summary>
    public Func<bool>? IsMediaScanRunning { get; set; }

    /// <summary>
    /// Runs a save while the Desktop layer blocks editing and offers a Cancel button. Edits made
    /// during the copy would otherwise stay in the old file. Null runs the save directly.
    /// </summary>
    public Func<Func<CancellationToken, Task<IProjectResult>>, Task<IProjectResult>>? RunSaveHandler { get; set; }

    /// <summary>
    /// Gets or sets the window title. This is the native OS title and the text shown in the custom
    /// title bar; it contains only the active project name (or a concise fallback).
    /// </summary>
    [ObservableProperty]
    private string _title = "ShotLink";

    /// <summary>
    /// Gets or sets the active project's display name, shown in the window title.
    /// </summary>
    [ObservableProperty]
    private string _activeProjectName = string.Empty;

    /// <summary>
    /// Gets or sets the active project's directory, used as the base for resolving media relative
    /// hints. Null/empty means no project is open; scans then resolve against the media's absolute
    /// path only and cannot populate a portable relative hint.
    /// </summary>
    [ObservableProperty]
    private string? _projectRoot;

    /// <summary>
    /// Gets or sets the consolidated transient status bar message shown at bottom-center.
    /// Starts empty; the Desktop layer auto-clears it after 10 seconds of inactivity and
    /// restarts the timer on each new message.
    /// </summary>
    [ObservableProperty]
    private string _statusBarMessage = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether a project is currently open. Drives the enabled state
    /// of Save/Save-As/Close Project.
    /// </summary>
    [ObservableProperty]
    private bool _isProjectOpen;

    /// <summary>
    /// Gets or sets a value indicating whether the active project has unsaved changes. Drives the
    /// enabled state of the Save command.
    /// </summary>
    [ObservableProperty]
    private bool _isDirty;

    /// <summary>
    /// Gets or sets a value indicating whether a project-switch operation is in progress. While true
    /// the UI should disable project commands and keep the previous project loadable.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Gets or sets a value indicating whether the recent-project submenu currently has any items to
    /// display. Bound to the "Open Recent" menu item's IsEnabled state.
    /// </summary>
    [ObservableProperty]
    private bool _hasRecentProjects;

    /// <summary>
    /// Raised when the Exit command is invoked. The Desktop layer handles closing the window.
    /// </summary>
    public event Action? ExitRequested;

    /// <summary>
    /// Gets or sets the handler that opens the New Project dialog and returns the path of the project
    /// to open, or <c>null</c> when cancelled. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? NewProjectHandler { get; set; }

    /// <summary>
    /// Gets or sets the handler that opens the Open Project dialog and returns the path of the
    /// project to open, or <c>null</c> when cancelled. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? OpenProjectHandler { get; set; }

    /// <summary>
    /// Gets or sets the handler that opens the Save-As dialog and returns the destination path to save
    /// to, or <c>null</c> when cancelled. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? SaveAsProjectHandler { get; set; }

    /// <summary>
    /// Gets or sets the handler that opens the Open Recent dialog and returns the path of the project
    /// to open, or <c>null</c> when the user cancels. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? OpenRecentProjectHandler { get; set; }

    /// <summary>
    /// Gets or sets the handler that surfaces the one-time informational warning shown before
    /// opening a legacy project (a store that predates this app's migration system). The Desktop
    /// layer hosts the modal dialog and returns <c>true</c> to proceed, or <c>false</c> to cancel
    /// (which reverts to the previous project). Assigned by the Desktop layer.
    /// </summary>
    public Func<IProjectResult, Task<bool>>? ShowLegacyProjectWarning { get; set; }

    /// <summary>UI hook that reviews media folders stored in a newly opened project.</summary>
    public Func<IReadOnlyList<string>, Task<IReadOnlyList<string>?>>? ReviewMediaRootsAsync { get; set; }

    /// <summary>Applies the user's media-root choices after project activation.</summary>
    public Func<IReadOnlyList<string>, string?, Guid?, Task>? ApplyMediaRootApprovalsAsync { get; set; }

    /// <summary>
    /// Gets or sets the handler that surfaces a persistent, non-auto-clearing error dialog when an
    /// operation fails in a way the transient status bar should not carry (for example, the project
    /// file was moved or deleted). Assigned by the Desktop layer. The Desktop layer hosts the modal
    /// dialog; this Core view model only needs the handler to be wired.
    /// </summary>
    public Func<Task>? ShowProjectNotFoundDialog { get; set; }

    /// <summary>
    /// Gets or sets the handler that surfaces a persistent, non-auto-clearing error dialog when a
    /// new project cannot be created because a project with the same name already exists at the
    /// chosen location. It is routed through here rather than the transient status bar because that
    /// bar auto-clears after 10 seconds, so the duplicate-name warning would be unreadable. Assigned
    /// by the Desktop layer.
    /// </summary>
    public Func<Task>? ShowDuplicateProjectNameDialog { get; set; }

    /// <summary>
    /// Gets or sets the handler that opens the About dialog. Assigned by the Desktop layer.
    /// </summary>
    public Action? ShowAboutHandler { get; set; }

    /// <summary>
    /// Gets the recent-project history displayed in the "Open Recent" submenu. Populated by
    /// <see cref="LoadRecentAsync"/>; the Desktop layer binds the submenu to this collection.
    /// </summary>
    public ObservableCollection<RecentProject> RecentProjects { get; } = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectBarViewModel"/> class.
    /// </summary>
    public ProjectBarViewModel(IProjectService projectService, ILogger<ProjectBarViewModel> logger)
    {
        _projectService = projectService;
        _logger = logger;

        // Keep the project bar pointed at the active project's store and refresh the title.
        _projectService.ProjectChanged += OnProjectChanged;
        _projectService.DirtyChanged += OnDirtyChanged;
        OnProjectChanged(_projectService.ActiveProject);
    }

    private void OnProjectChanged(IProjectSession? session)
    {
        // Media access ends with the project, so a copy, export or import cannot finish correctly.
        Operations.CancelProjectWork();
        ActiveProjectName = session?.Name ?? string.Empty;
        // The native window title and custom title bar show only the active project name; the
        // file path and app prefix are no longer exposed in the title.
        Title = session?.Name ?? "ShotLink";
        ProjectRoot = session?.ProjectRoot;
        IsProjectOpen = session is not null;
        IsDirty = session?.IsDirty ?? false;
        IsBusy = false;
    }

    private void OnDirtyChanged()
    {
        IsDirty = _projectService.ActiveProject?.IsDirty ?? false;
    }

    /// <summary>
    /// Whether the New command can run: a Desktop handler must be registered.
    /// </summary>
    public bool CanNewProject() => NewProjectHandler is not null;

    /// <summary>
    /// Opens the New Project dialog (Desktop), creates the project at the chosen location, and opens
    /// the resulting project.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanNewProject))]
    public async Task NewProject()
    {
        if (NewProjectHandler is null)
        {
            ShowTransientStatus("Creating a new project is not available in this build.");
            return;
        }

        var path = await NewProjectHandler();
        if (string.IsNullOrWhiteSpace(path))
            return;

        // The New dialog returns a .shotlink destination path (which does not exist yet); derive
        // the name and directory so CreateAsync can create the store at that location.
        var directory = Path.GetDirectoryName(path);
        var name = Path.GetFileNameWithoutExtension(path);

        IsBusy = true;
        try
        {
            var result = await _projectService.CreateAsync(name, directory);
            if (!result.Success)
            {
                // The duplicate-name failure is routed to a persistent dialog instead of the
                // transient status bar (which auto-clears after 10s), so the warning stays
                // visible until the user acknowledges it.
                if (result.Message == DuplicateProjectNameMessage)
                {
                    await HandleDuplicateProjectNameAsync(result.Message);
                    return;
                }

                ShowResult(result, "Could not create the project.");
                return;
            }

            // OpenAsync validates the freshly created store before making it the active project.
            var createdPath = result.Session?.ProjectPath;
            if (string.IsNullOrWhiteSpace(createdPath))
                return;

            await OpenProjectInternal(createdPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Create command failed for {Path}.", path);
            ShowTransientStatus("Error creating project.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Whether the Open command can run: a Desktop handler must be registered.
    /// </summary>
    public bool CanOpenProject() => OpenProjectHandler is not null;

    /// <summary>
    /// Opens the Open Project dialog (Desktop) and opens the chosen project.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenProject))]
    public async Task OpenProject()
    {
        if (OpenProjectHandler is null)
        {
            ShowTransientStatus("Opening a project is not available in this build.");
            return;
        }

        var path = await OpenProjectHandler();
        if (string.IsNullOrWhiteSpace(path))
            return;

        await OpenProjectInternal(path);
    }

    /// <summary>
    /// Whether Save can run: a project must be open.
    /// </summary>
    public bool CanSave() => IsProjectOpen;

    /// <summary>
    /// Saves the active project.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task Save()
    {
        ShowResult(await _projectService.SaveAsync());
    }

    /// <summary>
    /// Whether Save-As can run: a project must be open.
    /// </summary>
    public bool CanSaveAs() => IsProjectOpen;

    /// <summary>
    /// Opens the Save-As dialog (Desktop) and saves an independent copy at the chosen path.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSaveAs))]
    public async Task SaveAs()
    {
        _logger.LogInformation("SaveAs invoked. IsProjectOpen={IsProjectOpen}, HandlerSet={HandlerSet}", IsProjectOpen, SaveAsProjectHandler is not null);
        if (SaveAsProjectHandler is null)
        {
            ShowTransientStatus("Saving a project as is not available in this build.");
            return;
        }

        if (ReportUnfinishedProjectWork())
            return;

        IsBusy = true;
        try
        {
            var path = await SaveAsProjectHandler();
            if (string.IsNullOrWhiteSpace(path) || ReportUnfinishedProjectWork())
                return;

            Task<IProjectResult> SaveAsync(CancellationToken token) => Operations.RunAsync(
                saveToken => _projectService.SaveAsAsync(path, saveToken), belongsToProject: false, token);
            ShowResult(RunSaveHandler is null
                ? await SaveAsync(CancellationToken.None)
                : await RunSaveHandler(SaveAsync));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save As command failed.");
            ShowTransientStatus("Error saving project.", StatusBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // Save As switches to the copy, which would miss rows a scan or import has yet to write and
    // would cancel a running delivery.
    private bool ReportUnfinishedProjectWork()
    {
        if (!Operations.HasProjectWork && IsMediaScanRunning?.Invoke() != true)
            return false;

        ShowTransientStatus("Wait for the current import, export or media scan to finish, or cancel it, before using Save As.",
            StatusBarSeverity.Warning);
        return true;
    }

    /// <summary>
    /// Whether Close Project can run: a project must be open.
    /// </summary>
    public bool CanCloseProject() => IsProjectOpen;

    /// <summary>
    /// Closes the active project.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCloseProject))]
    public async Task CloseProject()
    {
        IsBusy = true;
        try
        {
            await _projectService.CloseAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Whether Reload can run: a project must be open.
    /// </summary>
    public bool CanReload() => IsProjectOpen;

    /// <summary>
    /// Reloads the currently active project. Used when a project file is changed externally.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanReload))]
    public async Task Reload()
    {
        var path = _projectService.ActiveProject!.ProjectPath;
        if (string.IsNullOrWhiteSpace(path))
            return;

        await OpenProjectInternal(path);
    }

    /// <summary>
    /// Whether Open Recent can run: a Desktop handler must be registered.
    /// </summary>
    public bool CanOpenRecent() => OpenRecentProjectHandler is not null;

    /// <summary>
    /// Loads the recent-project history into the submenu collection and updates the enabled state.
    /// </summary>
    public async Task LoadRecentAsync()
    {
        try
        {
            var recent = await _projectService.LoadRecentAsync();
            RecentProjects.Clear();
            foreach (var project in recent)
                RecentProjects.Add(project);

            HasRecentProjects = RecentProjects.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load recent projects.");
            ShowTransientStatus("Could not load recent projects.");
        }
    }

    /// <summary>
    /// Whether a recent item has a stored path. The menu binding does not touch the filesystem;
    /// actual validation happens when the user requests the open operation.
    /// </summary>
    public bool CanOpenRecentProject(RecentProject? project)
        => project is not null && !string.IsNullOrWhiteSpace(project.Path);

    /// <summary>
    /// Opens the project at the given recent path and reports the outcome through the status bar.
    /// </summary>
    [RelayCommand]
    public async Task OpenRecentProject(RecentProject? project)
    {
        if (project is null)
            return;

        await OpenProjectInternal(project.Path);
    }

    /// <summary>
    /// Opens a project path through the same legacy-project warning and upgrade flow used by
    /// Open Project and File > Open Recent.
    /// </summary>
    public Task<bool> OpenProjectFromPathAsync(string path) => OpenProjectInternal(path);

    /// <summary>
    /// Requests application exit. The Desktop layer handles closing the window.
    /// </summary>
    [RelayCommand]
    public void Exit()
    {
        ExitRequested?.Invoke();
    }

    /// <summary>
    /// Shows the About dialog. The Core view model only needs the Desktop layer to host it.
    /// </summary>
    [RelayCommand]
    public void ShowAbout()
    {
        ShowAboutHandler?.Invoke();
    }

    /// <summary>
    /// Opens the project at <paramref name="path"/> and reports the outcome through the status bar.
    /// </summary>
    private async Task<bool> OpenProjectInternal(string path)
    {
        IsBusy = true;
        var mediaReviewFailed = false;
        IReadOnlyList<string>? legacyMediaRoots = null;
        try
        {
            var result = await _projectService.OpenAsync(path);

            if (result.Success && result.IsLegacyStore)
            {
                var warning = ShowLegacyProjectWarning;
                var proceed = warning is not null && await warning(result);
                if (!proceed)
                {
                    _projectService.RevertToPrevious();
                    ShowTransientStatus("Open cancelled.");
                    return false;
                }

                try
                {
                    legacyMediaRoots = await SelectProjectMediaRootsAsync(result.Session);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Could not review legacy-project media folders before upgrade.");
                    mediaReviewFailed = true;
                    legacyMediaRoots = Array.Empty<string>();
                }

                result = await Operations.RunAsync(_ => _projectService.UpgradeAsync(), belongsToProject: false);
            }

            // The project file was moved or deleted: OpenAsync can succeed while the store's media
            // is unreachable. Surface a persistent OK dialog so the message survives after the
            // transient status bar clears, instead of a message the user cannot see.
            if (!result.Success && !File.Exists(path))
            {
                await HandleProjectNotFoundAsync(path);
                return false;
            }

            if (result.Success)
            {
                await LoadRecentAsync();

                try
                {
                    if (legacyMediaRoots is not null)
                        await ApplyProjectMediaRootsAsync(_projectService.ActiveProject, legacyMediaRoots);
                    else
                        await ReviewProjectMediaRootsAsync(_projectService.ActiveProject);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Could not review media folders for the opened project.");
                    mediaReviewFailed = true;
                }
            }

            ShowTransientStatus(mediaReviewFailed
                ? $"{result.Message} Media access remains blocked until you choose folders in the Media tab."
                : result.Message ?? string.Empty,
                result.Success ? StatusBarSeverity.Normal : StatusBarSeverity.Error);
            return result.Success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open Project command failed for {Path}.", path);
            ShowTransientStatus($"Error opening project: {ex.Message}", StatusBarSeverity.Error);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReviewProjectMediaRootsAsync(IProjectSession? session)
    {
        var selectedRoots = await SelectProjectMediaRootsAsync(session);
        await ApplyProjectMediaRootsAsync(session, selectedRoots);
    }

    private async Task<IReadOnlyList<string>> SelectProjectMediaRootsAsync(IProjectSession? session)
    {
        var roots = await _projectService.GetStoredMediaRootsAsync(session);
        if (roots.Count == 0 || ReviewMediaRootsAsync is null)
            return Array.Empty<string>();

        return await ReviewMediaRootsAsync(roots) ?? Array.Empty<string>();
    }

    private async Task ApplyProjectMediaRootsAsync(IProjectSession? session,
        IReadOnlyList<string> selectedRoots)
    {
        if (ApplyMediaRootApprovalsAsync is not null)
            await ApplyMediaRootApprovalsAsync(selectedRoots, session?.ProjectRoot, session?.ProjectId);
    }

    /// <summary>
    /// Shows the persistent project-not-found dialog. When the Desktop layer has registered a
    /// handler it is used; otherwise the transient status bar carries the message as a fallback.
    /// </summary>
    private async Task HandleProjectNotFoundAsync(string path)
    {
        ShowTransientStatus(string.Empty);
        if (ShowProjectNotFoundDialog is not null)
        {
            await ShowProjectNotFoundDialog();
        }
        else
        {
            ShowTransientStatus("This project has been moved or deleted.");
        }
    }

    /// <summary>
    /// The exact failure message <see cref="ProjectService.CreateAsync"/> returns when a project
    /// with the same name already exists at the chosen location. Used to detect the duplicate-name
    /// case without duplicating the detection logic.
    /// </summary>
    public const string DuplicateProjectNameMessage =
        "A project with that name already exists at the chosen location.";

    /// <summary>
    /// Shows the persistent duplicate-project-name dialog. When the Desktop layer has registered a
    /// handler it is used; otherwise the transient status bar carries the message as a fallback.
    /// </summary>
    private async Task HandleDuplicateProjectNameAsync(string message)
    {
        ShowTransientStatus(string.Empty);
        if (ShowDuplicateProjectNameDialog is not null)
        {
            await ShowDuplicateProjectNameDialog();
        }
        else
        {
            ShowTransientStatus(message);
        }
    }
}
