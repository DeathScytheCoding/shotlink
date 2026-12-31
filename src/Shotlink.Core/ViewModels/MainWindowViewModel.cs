using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Core.VideoPreview;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// The active application page. This enum is UI-agnostic and is consumed by the Desktop layer's
/// page-navigation <c>TabControl</c>.
/// </summary>
public enum AppPage { Shot = 0, Link = 1, Transfer = 2, Media = 3 }

/// <summary>
/// ViewModel for the main application window.
/// Composes the shot list and folder browser panels and coordinates clip-to-shot linking.
/// </summary>
public partial class MainWindowViewModel : BaseViewModel, IDisposable, IActivePlayer
{
    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly IProjectService _projectService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly Projects.PathResolver _pathResolver;
    private bool _disposed;

    /// <summary>
    /// Gets or sets the active project's display name, shown in the window title.
    /// </summary>
    [ObservableProperty]
    private string _activeProjectName = string.Empty;

    /// <summary>
    /// Gets or sets the window title. This is the native OS title and the text shown in the custom
    /// title bar; it contains only the active project name (or a concise fallback).
    /// </summary>
    [ObservableProperty]
    private string _title = "ShotLink";

     /// <summary>
     /// Gets or sets the active project's directory, used as the base for resolving media relative
     /// hints. Null/empty means no project is open; scans then resolve against the media's absolute
     /// path only and cannot populate a portable relative hint.
     /// </summary>
    [ObservableProperty]
    private string? _projectRoot;

     /// <summary>
     /// Gets the shot list panel view model.
     /// </summary>
      public ShotListViewModel ShotList { get; }

      /// <summary>
      /// Gets the folder browser panel view model.
      /// </summary>
      public FolderBrowserViewModel FolderBrowser { get; }

      /// <summary>Gets the Media tab's folder browser (V1-32).</summary>
      public MediaBrowserViewModel MediaBrowser { get; }

      /// <summary>
      /// Gets the project bar view model that owns the project lifecycle commands (New/Open/Save/
      /// Save-As/Close/Exit). The window delegates project-derived state (title, dirty, open state)
      /// to this view model so there is a single source of truth.
      /// </summary>
      public ProjectBarViewModel ProjectBar { get; }

      /// <summary>
      /// Gets the transfer page's right-pane view model that lists the clips linked to the selected
      /// shot. Composed here like the other panels so it follows the active project's store.
      /// </summary>
      public TransferPaneViewModel TransferPane { get; }

      /// <summary>
      /// Gets or sets a Desktop-layer handler that opens the "Copy to Folders" dialog and invokes the
      /// Core <see cref="Projects.ClipFolderExporter"/>. Core cannot reference Avalonia, so the dialog
      /// entry point is supplied by the Desktop layer via this delegate. Null when the command cannot
      /// run (no Desktop wiring), in which case <see cref="CopyToFoldersAsync"/> reports "Not available."
      /// </summary>
      public Func<Task<Projects.ClipExportResult>>? CopyToFoldersHandler { get; set; }

      /// <summary>
      /// Gets or sets a Desktop-layer handler that toggles the video player window open and closed.
      /// Core cannot reference Avalonia, so the window entry point is supplied by the Desktop layer
      /// via this delegate. Null when no Desktop wiring exists, in which case the toggle is a no-op.
      /// </summary>
      public Action? TogglePlayerHandler { get; set; }

      /// <summary>
      /// Gets or sets a value indicating whether the video player window is currently open. This is
      /// the single source of truth for the "Player" View-menu checkmark (FR-2).
      /// </summary>
      [ObservableProperty]
      private bool _isPlayerOpen;

      /// <summary>
      /// Gets or sets a value indicating whether a project is currently open.
      /// </summary>
      [ObservableProperty]
      private bool _isProjectOpen;

      /// <summary>
      /// Gets or sets a value indicating whether the active project has unsaved changes. Drives the
      /// Save command state.
      /// </summary>
      [ObservableProperty]
      private bool _isDirty;

    /// <summary>
    /// Gets or sets the consolidated transient status bar message shown at bottom-center.
    /// Starts empty; the Desktop layer auto-clears it after 10 seconds of inactivity and
    /// restarts the timer on each new message.
    /// </summary>
    [ObservableProperty]
    private string _statusBarMessage = string.Empty;

    /// <summary>
    /// Severity of the currently displayed status bar message. The Desktop layer binds the status
    /// bar's appearance to this and holds warnings/errors longer than normal messages.
    /// </summary>
    [ObservableProperty]
    private StatusBarSeverity _statusBarSeverityValue = StatusBarSeverity.Normal;

    /// <summary>
    /// Gets or sets a value indicating whether both panels have a selection,
    /// i.e. a clip can currently be linked to a shot. Drives the Link Clip button state.
    /// </summary>
    [ObservableProperty]
    private bool _canLinkClip;

    /// <summary>
    /// Gets or sets a value indicating whether a shot is currently selected in the shot list.
    /// Drives the Edit Shot button state.
    /// </summary>
    [ObservableProperty]
    private bool _canEditShot;

    /// <summary>
    /// Gets or sets the application version string, shown in the Help menu.
    /// </summary>
    [ObservableProperty]
    private string _version = "1.0.0";

    /// <summary>
    /// Gets or sets a value indicating whether the media-files pane is visible. Bound to the
    /// "Show Media Files" View-menu toggle and used by the Reset Layout command.
    /// </summary>
    [ObservableProperty]
    private bool _showMediaFiles = true;

    /// <summary>
    /// Gets or sets a value indicating whether the shots pane is visible. Bound to the "Show Shots"
    /// View-menu toggle and used by the Reset Layout command.
    /// </summary>
    [ObservableProperty]
    private bool _showShots = true;

    /// <summary>
    /// Gets or sets a value indicating whether the recent-project submenu currently has any items to
    /// display. Bound to the "Open Recent" menu item's IsEnabled state.
    /// </summary>
    [ObservableProperty]
    private bool _hasRecentProjects;

    /// <summary>
    /// The active application page. Bound by the bottom-left navigation in the Desktop layer. Defaults
    /// to Link, which is the existing media/shot linking screen.
    /// </summary>
    [ObservableProperty]
    private AppPage _selectedPage = AppPage.Link;

    /// <summary>
    /// The active application page. Exposed by <see cref="IActivePlayer"/> so the Desktop layer can
    /// detect the Shot and Transfer pages and stop/clear playback (FR-6, FR-7).
    /// </summary>
    public object ActivePage => SelectedPage;

    /// <summary>
    /// Raised when the selected clip on the Link page changes. The Desktop layer observes this to
    /// drive playback. Payload is the selected <see cref="Entities.FileEntry"/> and the active
    /// project root so the media path can be resolved.
    /// </summary>
    public event SelectedClipChangedHandler? SelectedClipChanged;

    /// <summary>
    /// Raised when the active application page changes. The Desktop layer observes this to stop and
    /// clear playback when the user leaves the Link page and to resume when they return.
    /// </summary>
    public event Action<AppPage>? PageChanged;

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindowViewModel"/> class.
    /// </summary>
    public MainWindowViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        IServiceProvider serviceProvider,
        IProjectService projectService,
        ILogger<MainWindowViewModel> logger,
        ILogger<ShotListViewModel> shotListLogger,
        ILogger<FolderBrowserViewModel> folderBrowserLogger,
        ILogger<ProjectBarViewModel> projectBarLogger,
        ILogger<TransferPaneViewModel> transferPaneLogger,
        Projects.PathResolver pathResolver)
    {
        _dbOptions = dbOptions;
        _projectService = projectService;
        _logger = logger;
        _pathResolver = pathResolver;
        MediaBrowser = new MediaBrowserViewModel(pathResolver);
        ShotList = new ShotListViewModel(dbOptions, shotListLogger, projectService, pathResolver);
        FolderBrowser = new FolderBrowserViewModel(serviceProvider, folderBrowserLogger);
        ProjectBar = new ProjectBarViewModel(projectService, projectBarLogger);
        TransferPane = new TransferPaneViewModel(dbOptions, transferPaneLogger, pathResolver, serviceProvider);
        TransferPane.ProjectRoot = _projectService.ActiveProject?.ProjectRoot;
        TransferPane.ProjectName = _projectService.ActiveProject?.Name ?? string.Empty;
        TransferPane.ProjectId = _projectService.ActiveProject?.ProjectId ?? Guid.Empty;

        // Keep the shot list pointed at the active project's store and refresh the title.
        _projectService.ProjectChanged += OnProjectChanged;
        _projectService.DirtyChanged += OnDirtyChanged;
        // Substitutes and partially configured hosts may expose a placeholder session whose
        // options are not initialized. A real session is only valid once its store options exist.
        var activeProject = _projectService.ActiveProject;
        if (activeProject?.Options is not null)
            OnProjectChanged(activeProject);

        // Funnel child status messages into the single transient bottom-center status bar.
        ShotList.StatusChanged += ShowTransientStatus;
        ShotList.LinksChanged += (_, _) => FolderBrowser.SetLinkedClipIds(ShotList.GetLinkedClipIds());
        MediaBrowser.StatusChanged += ShowTransientStatus;
        MediaBrowser.StatusSeverityChanged += ShowTransientStatus;
        MediaBrowser.PropertyChanged += OnMediaBrowserChanged;
        FolderBrowser.ScannedFiles.CollectionChanged += (_, _) => SyncMediaBrowserProjectPaths();
        FolderBrowser.StatusChanged += ShowTransientStatus;
        ProjectBar.StatusChanged += ShowTransientStatus;
        ProjectBar.StatusSeverityChanged += ShowTransientStatus;
        ProjectBar.IsMediaScanRunning = () => FolderBrowser.IsScanning;

        // Route child severity signals into the severity host. These do not set a message; they
        // only update the displayed severity so the Desktop auto-clear timer can hold warnings and
        // errors longer than normal messages.
        ShotList.StatusSeverityChanged += ShowTransientStatus;
        FolderBrowser.StatusSeverityChanged += ShowTransientStatus;

        // Refresh the Link Clip enabled state whenever either panel selection changes.
        ShotList.PropertyChanged += OnPanelSelectionChanged;
        FolderBrowser.PropertyChanged += OnPanelSelectionChanged;

        // Keep the transfer pane's clip list in sync when the selected shot changes.
        ShotList.PropertyChanged += OnShotListSelectionChanged;

        // Hide/show the per-shot linked clips on the shared shot list when the selected page
        // changes, so the transfer/shot pages hide them and the link page keeps them.
        ShotList.PropertyChanged += OnShotListSelectionChangedForPage;
        PropertyChanged += OnSelectedPageChangedForPage;

        // Notify the Desktop player layer when the active page changes so it can stop and clear
        // playback on Shot/Transfer and resume on Link (FR-6, FR-7, FR-8).
        PropertyChanged += OnSelectedPageChangedForPlayer;
    }

    /// <summary>
    /// Raises <see cref="VideoPreview.IActivePlayer.PageChanged"/> when the active page changes so
    /// the Desktop player can stop/clear playback when the user leaves the Link page.
    /// </summary>
    private void OnSelectedPageChangedForPlayer(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectedPage))
        {
            PageChanged?.Invoke(SelectedPage);

            // Link and Media both preview through the shared player but have separate selections;
            // announce the entered page's selection so the player never replays the other page's clip.
            if (SelectedPage == AppPage.Media)
                SelectedClipChanged?.Invoke(MediaBrowser.SelectedFile, ProjectRoot);
            else if (SelectedPage == AppPage.Link)
                SelectedClipChanged?.Invoke(FolderBrowser.SelectedFile, ProjectRoot);
        }
    }

    /// <summary>
    /// Releases the child view models and long-lived event subscriptions this view model owns.
    /// Disposing the <see cref="ShotList"/> disposes its shot rows, which unsubscribe from the
    /// parent <see cref="INotifyPropertyChanged.PropertyChanged"/> event and end the per-row leak.
    /// The project/dirty handlers live on the singleton <see cref="IProjectService"/> and must be
    /// detached so the singleton does not retain this (now transient) view model.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _projectService.ProjectChanged -= OnProjectChanged;
        _projectService.DirtyChanged -= OnDirtyChanged;
        ShotList.Dispose();

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Keeps the transfer pane's clip list in sync when the selected shot changes. Fire-and-forget
    /// async work (like <see cref="OnProjectChanged"/>) since the query is filtered to a single shot.
    /// </summary>
    private async void OnShotListSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShotList.SelectedShot))
        {
            await TransferPane.LoadForSelectedShotAsync(ShotList.SelectedShot, ProjectRoot);
        }
    }

    /// <summary>
    /// When the shot list's selected shot changes, re-evaluate whether the per-shot linked clips
    /// should be shown for the current page. Runs on the shot list's PropertyChanged so it also
    /// fires when the page itself changes (the page lives on this view model).
    /// </summary>
    private void OnShotListSelectionChangedForPage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShotList.SelectedShot))
            UpdateShowLinkedClips();
    }

    /// <summary>
    /// When this view model's selected page changes, re-evaluate whether the per-shot linked clips
    /// should be shown. The page lives on this view model, so the shot list's own PropertyChanged
    /// would not fire on a page switch — this subscription covers that case.
    /// </summary>
    private void OnSelectedPageChangedForPage(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.SelectedPage))
            UpdateShowLinkedClips();
    }

    /// <summary>
    /// Hides the per-shot linked clips on the transfer and shot pages (the transfer page owns the
    /// clip list on its right pane) but keeps them on the link page, where clips live in the shot
    /// list row.
    /// </summary>
    private void UpdateShowLinkedClips()
    {
        var showClips = SelectedPage == AppPage.Link;
        if (ShotList.ShowLinkedClips != showClips)
            ShotList.ShowLinkedClips = showClips;
    }

    /// <summary>
    /// Re-points the shot list at the active project's store and loads its shots. Called whenever
    /// the active project changes (including when it becomes <c>null</c>) so the shot list always
    /// reflects the current <c>.shotlink</c> file. When no project is open, the shot list is
    /// cleared rather than loading the production database's seed data.
    /// </summary>
    public async Task SetProjectSessionAsync(IProjectSession? session)
    {
        var options = session?.Options ?? _dbOptions;
        ShotList.DbOptions = options;
        ShotList.ProjectRoot = session?.ProjectRoot;
        TransferPane.DbOptions = options;
        TransferPane.ProjectRoot = session?.ProjectRoot;
        TransferPane.ProjectName = session?.Name ?? string.Empty;
        TransferPane.ProjectId = session?.ProjectId ?? Guid.Empty;

        if (session is null)
        {
            ShotList.ClearShots();
            FolderBrowser.ClearProjectFiles();
            await TransferPane.LoadForSelectedShotAsync(null, null);
            return;
        }

        if (session.Options is null)
            return;

        await Task.WhenAll(
            ShotList.LoadShotsAsync(),
            FolderBrowser.LoadProjectFilesAsync(session.Options, session.ProjectRoot));
    }

    private void OnDirtyChanged()
    {
        IsDirty = _projectService.ActiveProject?.IsDirty ?? false;
    }

    /// <summary>
    /// Shows a message in the consolidated bottom-center transient status bar.
    /// Called by this view model and by child ViewModels via their StatusChanged events.
    /// </summary>
    public void ShowTransientStatus(string message)
    {
        StatusBarMessage = message;
        // A routine message must not inherit the previous message's error color.
        StatusBarSeverityValue = StatusBarSeverity.Normal;
    }

    /// <summary>
    /// Cancels running saves, exports, imports and scans before exit and waits for their cleanup.
    /// Returns <c>false</c> when something did not stop within <paramref name="timeout"/>.
    /// </summary>
    public async Task<bool> StopRunningWorkAsync(TimeSpan timeout)
    {
        var operations = ProjectBar.Operations.StopAsync(timeout);
        try
        {
            await FolderBrowser.CancelScanAsync().WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            await operations;
            return false;
        }

        return await operations;
    }

    /// <summary>
    /// Shows a message in the consolidated bottom-center transient status bar with the given
    /// <see cref="StatusBarSeverity"/>. Warnings and errors are held on screen longer than normal
    /// messages by the Desktop layer's auto-clear timer.
    /// </summary>
    public void ShowTransientStatus(string message, StatusBarSeverity severity)
    {
        StatusBarMessage = message;
        ShowTransientStatus(severity);
    }

    /// <summary>
    /// Records the severity of the currently displayed status bar message so the Desktop layer's
    /// auto-clear timer can hold warnings and errors longer. A no-op when the bar is empty.
    /// </summary>
    public void ShowTransientStatus(StatusBarSeverity severity)
    {
        if (string.IsNullOrWhiteSpace(StatusBarMessage))
        {
            // Clearing the bar resets the severity too so the next message starts clean.
            if (StatusBarSeverityValue != severity)
                StatusBarSeverityValue = StatusBarSeverity.Normal;
            return;
        }

        StatusBarSeverityValue = severity;
    }

    /// <summary>
    /// Called after the window is shown to load initial data.
    /// </summary>
    public async Task InitializeAsync()
    {
        await ShotList.LoadShotsAsync();
    }

    private async void OnProjectChanged(IProjectSession? session)
    {
        ActiveProjectName = session?.Name ?? string.Empty;
        // The native window title and custom title bar show only the active project name; the
        // file path and app prefix are no longer exposed in the title.
        Title = session?.Name ?? "ShotLink";
        ProjectRoot = session?.ProjectRoot;
        MediaBrowser.ProjectRoot = session?.ProjectRoot;

        // Re-point the transfer pane at the active store so its clip list reflects the current
        // project, mirroring how the shot list re-points its store.
        ShotList.ClearShots();
        FolderBrowser.ClearProjectFiles();
        await TransferPane.LoadForSelectedShotAsync(null, null);
        await SetProjectSessionAsync(session);
        if (!ReferenceEquals(session, _projectService.ActiveProject))
            return;

        // Reflect the clips for the currently selected shot in the transfer pane. ProjectRoot was
        // assigned above, so the reload resolves relative media hints against the new project.
        await TransferPane.LoadForSelectedShotAsync(ShotList.SelectedShot, ProjectRoot);
    }

    /// <summary>
    /// The application version string, shown in the About dialog and Help menu.
    /// </summary>
    public string GetVersion() => Version;

    /// <summary>
    /// Links the currently selected media file (clip) to the currently selected shot.
    /// No-ops when either selection is missing; failures are logged and reported in the status bar.
    /// </summary>
    [RelayCommand]
    public async Task LinkClipAsync()
    {
        var shot = ShotList.SelectedShot;
        var fileEntry = FolderBrowser.SelectedFile;
        if (shot is null || fileEntry is null) return;

        try
        {
            var (_, message) = await ShotList.LinkClipToShotAsync(shot.ShotId, fileEntry.Id);
            ShowTransientStatus(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to link clip {ClipId} to shot {ShotId}.", fileEntry.Id, shot.ShotId);
            ShowTransientStatus($"Error linking clip: {ex.Message}");
        }
    }

    /// <summary>
    /// Copies the linked clips of every shot in the active project into a titled folder tree. The
    /// dialog entry point lives in the Desktop layer (Core cannot reference Avalonia), so the actual
    /// copy is delegated to the assigned <see cref="CopyToFoldersHandler"/>. Returns without action
    /// when no project is open or when the Desktop handler is not wired.
    /// </summary>
    [RelayCommand]
    private async Task CopyToFoldersAsync()
    {
        if (_projectService.ActiveProject?.Options is null)
        {
            ShowTransientStatus("Open a project before copying clips to folders.");
            return;
        }

        try
        {
            var result = CopyToFoldersHandler is null
                ? null
                : await CopyToFoldersHandler();
            if (result is null)
                return; // user cancelled

            var parts = new List<string>
            {
                $"Copied {result.CopiedCount} clip{(result.CopiedCount == 1 ? "" : "s")} to {result.DestinationFolder}.",
            };
            if (result.IsCancelled)
                parts.Add($"Copy cancelled; {result.CancelledCount} clip(s) were not copied.");
            if (result.MissingCount > 0)
                parts.Add($"{result.MissingCount} missing.");
            if (result.CollisionsCount > 0)
                parts.Add($"{result.CollisionsCount} clip(s) shared a name and were saved with a distinct name.");
            if (result.ErrorsCount > 0)
                parts.Add($"{result.ErrorsCount} failed.");
            ShowTransientStatus(string.Join(" ", parts));
            if (result.ErrorsCount > 0)
                ShowTransientStatus(string.Join("; ", result.Errors), StatusBarSeverity.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to copy clips to folders.");
            ShowTransientStatus($"Error copying clips to folders: {ex.Message}");
        }
    }

    /// <summary>
    /// Refreshes the Link Clip enabled state when a panel selection property changes.
    /// </summary>
    private void OnMediaBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Preview the selected file only while the Media tab is showing.
        if (e.PropertyName == nameof(MediaBrowser.SelectedItem) && SelectedPage == AppPage.Media)
            SelectedClipChanged?.Invoke(MediaBrowser.SelectedFile, ProjectRoot);
    }

    private void SyncMediaBrowserProjectPaths()
        => MediaBrowser.SetProjectPaths(FolderBrowser.ScannedFiles.Select(f => f.FilePath));

    /// <summary>
    /// Adds the media browser's selected file to the project's media (V1-32). The scanner matches by
    /// normalized path, so a file already in the project is reported rather than duplicated.
    /// </summary>
    [RelayCommand]
    public async Task AddSelectedBrowserFileAsync()
    {
        if (MediaBrowser.SelectedItem is not { IsFile: true } item)
            return;

        await AddVideoFilesAsync(new[] { item.FullPath });
        SyncMediaBrowserProjectPaths();
    }

    private void OnPanelSelectionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShotList.SelectedShot) or nameof(FolderBrowser.SelectedFile))
        {
            CanLinkClip = ShotList.SelectedShot is not null && FolderBrowser.SelectedFile is not null;
            CanEditShot = ShotList.SelectedShot is not null;
        }

        // Notify the Desktop player layer when the Link clip selection changes (FR-3). Runs on the
        // shot list's or folder browser's PropertyChanged, so it fires on both shot and clip changes.
        if (e.PropertyName == nameof(FolderBrowser.SelectedFile) && SelectedPage != AppPage.Media)
            SelectedClipChanged?.Invoke(FolderBrowser.SelectedFile, ProjectRoot);
    }

     /// <summary>Adds selected media files to the active project database.</summary>
    public Task AddVideoFilesAsync(IReadOnlyList<string> filePaths)
    {
        var project = _projectService.ActiveProject;
        if (project?.Options is null)
        {
            ShowTransientStatus("Open a project before adding media files.");
            return Task.CompletedTask;
        }

        return FolderBrowser.AddVideoFilesAsync(filePaths, project.ProjectRoot, project.Options);
    }

    /// <summary>
    /// Approves a folder selected by the user as a media location. Stored project paths remain
    /// blocked until an explicit folder selection grants access to their root.
    /// </summary>
    public async Task ApproveMediaRootAsync(string root)
    {
        var project = _projectService.ActiveProject;
        _pathResolver.AccessPolicy.ApproveRoot(root, project?.ProjectRoot);
        if (project?.Options is null)
            return;

        await FolderBrowser.LoadProjectFilesAsync(project.Options, project.ProjectRoot);
        await ShotList.LoadShotsAsync();
        await TransferPane.LoadForSelectedShotAsync(ShotList.SelectedShot, project.ProjectRoot);

        if (SelectedPage == AppPage.Link)
            SelectedClipChanged?.Invoke(FolderBrowser.SelectedFile, ProjectRoot);
        else if (SelectedPage == AppPage.Media)
            SelectedClipChanged?.Invoke(MediaBrowser.SelectedFile, ProjectRoot);
    }

    /// <summary>Reports whether a root is already approved for the active project.</summary>
    public bool IsMediaRootApproved(string root)
        => _pathResolver.AccessPolicy.IsApproved(root, _projectService.ActiveProject?.ProjectRoot);

    /// <summary>Replaces the active project's approvals with the roots selected in its review dialog.</summary>
    public async Task ApplyMediaRootApprovalsAsync(IReadOnlyList<string> roots, string? projectScope = null,
        Guid? projectId = null)
    {
        var project = _projectService.ActiveProject;
        var scope = projectScope ?? project?.ProjectRoot;
        if (project?.Options is null || !PathRootsEqual(project.ProjectRoot, scope)
            || (projectId is not null && project.ProjectId != projectId.Value))
            return;

        _pathResolver.AccessPolicy.Clear(scope);
        foreach (var root in roots)
            _pathResolver.AccessPolicy.ApproveRoot(root, scope);

        await FolderBrowser.LoadProjectFilesAsync(project.Options, project.ProjectRoot);
        if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
        await ShotList.LoadShotsAsync();
        if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
        await TransferPane.LoadForSelectedShotAsync(ShotList.SelectedShot, project.ProjectRoot);
        if (SelectedPage == AppPage.Link)
            SelectedClipChanged?.Invoke(FolderBrowser.SelectedFile, ProjectRoot);
    }

    private static bool PathRootsEqual(string? left, string? right)
        => string.Equals(left, right, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);

    /// <summary>
    /// Refreshes the stored media metadata for files already in the active project. The toolbar
    /// button invokes this after a scan; the active project's options are resolved here so the
    /// metadata is written to the opened project's .shotlink file.
    /// </summary>
    public Task RefreshMetadata()
    {
        var project = _projectService.ActiveProject;
        if (project?.Options is null)
        {
            ShowTransientStatus("Open a project before refreshing media metadata.");
            return Task.CompletedTask;
        }

        return FolderBrowser.RefreshMetadataAsync(project.ProjectRoot, project.Options);
    }

     /// <summary>
     /// Loads the recent-project history into the project bar's submenu. Called once after the
     /// window's project commands are wired up.
     /// </summary>
      public async Task LoadRecentAsync()
      {
          await ProjectBar.LoadRecentAsync();
      }

      /// <summary>
      /// Optional UI hook that asks the user to confirm a destructive action
      /// (title, message, confirm-button label). Returns true to proceed. Null = no prompt (tests).
      /// </summary>
      public Func<string, string, string, Task<bool>>? ConfirmAsync { get; set; }

      /// <summary>
      /// Deletes the currently selected shot. Maps to the Edit menu's "Delete Shot" command.
      /// </summary>
      [RelayCommand]
      public async Task DeleteShotAsync()
      {
          var shot = ShotList.SelectedShot;
          if (shot is null) return;

          // V1-26: destructive; ask first when the UI has supplied a confirmation callback.
          if (ConfirmAsync is not null
              && !await ConfirmAsync("Delete shot",
                  $"Delete shot '{shot.Name}' and its clip links? Media files are not deleted.", "Delete"))
              return;

          await ShotList.DeleteShotAsync(shot.ShotId);
      }

      /// <summary>
      /// UI hook that shows the relink preview and returns the user's choices (file id to new path),
      /// or null if cancelled (V1-11).
      /// </summary>
      public Func<IReadOnlyList<Projects.RelinkProposal>, Task<IReadOnlyDictionary<Guid, string>?>>? ShowRelinkPreviewAsync { get; set; }

      /// <summary>
      /// Relinks missing media found under <paramref name="searchFolder"/> (V1-10): previews matches,
      /// applies the user's choices in place (identity and shot links preserved), then reloads the
      /// media list and refreshes metadata for the relinked files (V1-12).
      /// </summary>
      public async Task RelinkMissingMediaAsync(string searchFolder)
      {
          var project = _projectService.ActiveProject;
          if (project?.Options is null)
          {
              ShowTransientStatus("Open a project before relinking media.");
              return;
          }

          try
          {
              var service = new Projects.RelinkService(_pathResolver);
              var proposals = await service.PreviewAsync(project.Options, project.ProjectRoot, searchFolder);
              if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
              if (proposals.Count == 0)
              {
                  ShowTransientStatus("No media files are missing.");
                  return;
              }

              if (ShowRelinkPreviewAsync is null)
                  return;
              var choices = await ShowRelinkPreviewAsync(proposals);
              if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
              if (choices is null || choices.Count == 0)
              {
                  ShowTransientStatus("Relink cancelled; nothing changed.");
                  return;
              }

              var applied = await service.ApplyAsync(project.Options, project.ProjectRoot, choices);
              if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
              if (applied.Count > 0)
                  _projectService.MarkDirty();

              await FolderBrowser.LoadProjectFilesAsync(project.Options, project.ProjectRoot);
              if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
              if (applied.Count > 0)
                  await FolderBrowser.RefreshMetadataAsync(project.ProjectRoot, project.Options, applied);
              if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
              await ShotList.LoadShotsAsync(); // refresh missing-media indicators
              ShowTransientStatus($"Relinked {applied.Count} of {proposals.Count} missing file(s).");
          }
          catch (Exception ex)
          {
              ShowTransientStatus($"Relink failed: {ex.Message}", StatusBarSeverity.Error);
          }
      }

      /// <summary>
      /// Removes the selected media file from the project (V1-31) after confirmation. Linked shot
      /// clips are deleted explicitly; the file on disk is never touched.
      /// </summary>
      [RelayCommand]
      public async Task RemoveSelectedMediaAsync()
      {
          var file = FolderBrowser.SelectedFile;
          var project = _projectService.ActiveProject;
          var options = project?.Options;
          if (file is null || options is null) return;

          if (ConfirmAsync is not null
              && !await ConfirmAsync("Remove media file",
                  file.IsLinked
                      ? $"Remove '{file.FileName}' from the project? It is linked to one or more shots; those links will be removed. The file on disk is not deleted."
                      : $"Remove '{file.FileName}' from the project? The file on disk is not deleted.",
                  "Remove"))
              return;

          if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
          var removedLinks = await FolderBrowser.RemoveFileAsync(file.Id, options);
          if (!ReferenceEquals(project, _projectService.ActiveProject)) return;
          if (removedLinks < 0)
          {
              ShowTransientStatus("Media file not found.");
              return;
          }

          _projectService.MarkDirty();
          await ShotList.LoadShotsAsync(); // refresh clip counts / statuses
          ShowTransientStatus(removedLinks > 0
              ? $"Removed '{file.FileName}' and {removedLinks} shot link(s)."
              : $"Removed '{file.FileName}'.");
      }

      /// <summary>
      /// Unlinks the first clip linked to the currently selected shot. Maps to the Edit menu's
      /// "Unlink Clip" command.
      /// </summary>
      [RelayCommand]
      public async Task UnlinkClipAsync()
      {
          var shot = ShotList.SelectedShot;
          if (shot is null || shot.LinkedClips.Count == 0) return;

          var clip = shot.LinkedClips[0];
          await ShotList.UnlinkClipFromShotAsync(shot.ShotId, clip.ClipId);
      }

      /// <summary>
      /// Selects all items in whichever pane currently has focus. No-op when neither pane has items.
      /// </summary>
      [RelayCommand]
      public void SelectAll()
      {
          // With compiled bindings there is no direct way to target the focused pane's selection from
          // the view model; the Desktop code-behind forwards the Select All shortcut to whichever pane
          // currently has keyboard focus. This Core command exists so the menu item binds to a command.
          ShowTransientStatus("Focus a list to select all.");
      }

      /// <summary>
      /// Toggles the media-files pane. Maps to the View menu's "Show Media Files" toggle.
      /// </summary>
      [RelayCommand]
      public void ToggleShowMediaFiles() => ShowMediaFiles = !ShowMediaFiles;

      /// <summary>
      /// Toggles the shots pane. Maps to the View menu's "Show Shots" toggle.
      /// </summary>
      [RelayCommand]
      public void ToggleShowShots() => ShowShots = !ShowShots;

      /// <summary>
      /// Resets both panes to their default (visible) layout. Maps to the View menu's "Reset Layout"
      /// command.
      /// </summary>
      [RelayCommand]
      public void ResetLayout()
      {
          ShowMediaFiles = true;
          ShowShots = true;
      }

      /// <summary
      /// Toggles the video player window open and closed. Maps to the View menu's "Player" toggle.
      /// Delegates the actual window open/close to the Desktop layer via <see cref="TogglePlayerHandler"/>
      /// and syncs <see cref="IsPlayerOpen"/> back to the menu checkmark (FR-1, FR-2).
      /// </summary>
      [RelayCommand]
      public void TogglePlayer()
      {
          if (TogglePlayerHandler is null)
          {
              ShowTransientStatus("The video player is not available.");
              return;
          }

          // Let the coordinator decide and write IsPlayerOpen. Flipping it here first inverts the
          // coordinator's Open/Close decision (it reads IsPlayerOpen to pick a branch), which is why
          // clicking Player always logged "Closing" and opened nothing. See VideoPlayerCoordinator.Toggle().
          TogglePlayerHandler();
      }
  }
