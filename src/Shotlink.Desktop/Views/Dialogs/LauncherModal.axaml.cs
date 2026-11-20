using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Shotlink.Core.Projects;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// The launcher modal shown when the app starts with no project open. Presents the recent-project
/// history (most-recent first), plus <c>New Project</c>, <c>Open Project…</c>, and <c>Close</c>
/// actions. Returns the chosen <see cref="LauncherResult"/> to the caller.
/// </summary>
public partial class LauncherModal : Window, INotifyPropertyChanged
{
    private readonly IRecentProjectStore? _recentStore;
    private bool _completingWithProject;
    // Records whether the launcher has already requested application shutdown, so a re-entrant
    // Closing raised by Shutdown()'s force-close of the launcher does not call Shutdown() again.
    private bool _shutdownRequested;

    /// <summary>
    /// Gets the handler that opens the New Project dialog and returns the destination path, or
    /// <c>null</c> when the user cancels. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? NewProjectHandler { get; set; }

    /// <summary>
    /// Gets the handler that opens the Open Project dialog and returns the chosen path, or
    /// <c>null</c> when the user cancels. Assigned by the Desktop layer.
    /// </summary>
    public Func<Task<string?>>? OpenProjectHandler { get; set; }

    /// <summary>
    /// Gets the handler that loads the selected project. The launcher closes only when it returns true.
    /// </summary>
    public Func<LauncherResult, Task<bool>>? LoadProjectHandler { get; set; }

    /// <summary>
    /// Gets the recent-project entries shown in the list.
    /// </summary>
    public ObservableCollection<RecentProject> RecentProjects { get; } = new();

    /// <summary>
    /// Gets a value indicating whether there are recent projects to display (drives the list visibility).
    /// </summary>
    public bool HasRecentProjects => RecentProjects.Count > 0;

    /// <inheritdoc />
    private event PropertyChangedEventHandler? LauncherPropertyChanged;

    event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
    {
        add => LauncherPropertyChanged += value;
        remove => LauncherPropertyChanged -= value;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LauncherModal"/> class.
    /// </summary>
    public LauncherModal() : this(null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LauncherModal"/> class for the given recent
    /// store and optional owning window.
    /// </summary>
    /// <param name="recentStore">The recent-project store to read from, or <c>null</c> when unavailable.</param>
    /// <param name="owner">The main window that owns this modal dialog.</param>
    public LauncherModal(IRecentProjectStore? recentStore, Window? owner)
    {
        InitializeComponent();
        Closing += (_, e) =>
        {
            // The launcher can be force-closed by Avalonia's Shutdown() (CloseCore runs with
            // ignoreCancel = true, so e.Cancel is ignored). When that happens the launcher's own
            // Closing fires again; if we still call Shutdown() we recurse forever and stack overflow.
            // Two guards:
            //   * _completingWithProject is true only when the launcher is closing normally because
            //     the user picked a project — no shutdown is needed in that case.
            //   * _shutdownRequested is set the first time we shut down, so every re-entrant Closing
            //     that follows is a no-op and shutdown fires exactly once.
            if (_completingWithProject)
                return;

            if (_shutdownRequested)
                return;

            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                _shutdownRequested = true;
                desktop.Shutdown();
            }
        };
        DataContext = this;
        _recentStore = recentStore;
        NewProjectBtn.IsEnabled = false;
        OpenProjectBtn.IsEnabled = false;
        EmptyState.IsVisible = true;
        _ = LoadRecentAsync();
    }

    /// <summary>
    /// Loads the recent-project history into the list on construction.
    /// </summary>
    private async Task LoadRecentAsync()
    {
        try
        {
            if (_recentStore is null)
                return;

            var items = await _recentStore.GetAsync();
            RecentProjects.Clear();
            foreach (var project in items)
                RecentProjects.Add(project);

            EmptyState.IsVisible = RecentProjects.Count == 0;
            LauncherPropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasRecentProjects)));
            RefreshState();
        }
        catch (Exception ex)
        {
            ErrorMessage.Text = $"Could not load recent projects: {ex.Message}";
            ErrorMessage.IsVisible = true;
        }
    }

    /// <summary>
    /// Refreshes action button state based on whether handlers are available.
    /// </summary>
    private void RefreshState()
    {
        NewProjectBtn.IsEnabled = NewProjectHandler is not null;
        OpenProjectBtn.IsEnabled = OpenProjectHandler is not null;
    }

    /// <summary>
    /// Displays a project loading error inside the launcher so the user can retry.
    /// </summary>
    public void ShowError(string message)
    {
        ErrorMessage.Text = message;
        ErrorMessage.IsVisible = true;
    }

    private async void OnRecentDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RecentList.SelectedItem is RecentProject project)
            await LoadAndCloseAsync(new LauncherResult(LauncherResult.LauncherAction.Open, project.Path));
    }

    private async void OnNewProjectClicked(object? sender, RoutedEventArgs e)
    {
        NewProjectBtn.IsEnabled = false;
        try
        {
            if (NewProjectHandler is null)
            {
                ErrorMessage.Text = "Creating a new project is not available in this build.";
                ErrorMessage.IsVisible = true;
                return;
            }

            var path = await NewProjectHandler();
            if (!string.IsNullOrWhiteSpace(path))
                await LoadAndCloseAsync(new LauncherResult(LauncherResult.LauncherAction.Create, path));
            else
                ErrorMessage.Text = "A project name is required to create a new project.";
        }
        catch (Exception ex)
        {
            ErrorMessage.Text = $"Could not open the New Project dialog: {ex.Message}";
            ErrorMessage.IsVisible = true;
        }
        finally
        {
            NewProjectBtn.IsEnabled = true;
            RefreshState();
        }
    }

    private async void OnOpenProjectClicked(object? sender, RoutedEventArgs e)
    {
        OpenProjectBtn.IsEnabled = false;
        try
        {
            if (OpenProjectHandler is null)
            {
                ErrorMessage.Text = "Opening a project is not available in this build.";
                ErrorMessage.IsVisible = true;
                return;
            }

            var path = await OpenProjectHandler();

            if (!string.IsNullOrWhiteSpace(path))
                await LoadAndCloseAsync(new LauncherResult(LauncherResult.LauncherAction.Open, path));
        }
        catch (Exception ex)
        {
            ErrorMessage.Text = $"Could not open the Open Project dialog: {ex.Message}";
            ErrorMessage.IsVisible = true;
        }
        finally
        {
            OpenProjectBtn.IsEnabled = true;
            RefreshState();
        }
    }

    private async Task LoadAndCloseAsync(LauncherResult result)
    {
        if (LoadProjectHandler is null)
        {
            ErrorMessage.Text = "Loading a project is not available in this build.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (await LoadProjectHandler(result))
        {
            _completingWithProject = true;
            Close(result);
        }
    }

}
