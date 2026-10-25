using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Shotlink.Core.Projects;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// The launcher modal shown when the app starts with no project open. Presents the recent-project
/// history (most-recent first), plus <c>New Project</c>, <c>Open Project…</c>, and <c>Close</c>
/// actions. Returns the chosen <see cref="LauncherResult"/> to the caller.
/// </summary>
public partial class LauncherModal : Window
{
    private readonly IRecentProjectStore? _recentStore;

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
    /// Gets the recent-project entries shown in the list.
    /// </summary>
    public ObservableCollection<RecentProject> RecentProjects { get; } = new();

    /// <summary>
    /// Gets a value indicating whether there are recent projects to display (drives the list visibility).
    /// </summary>
    public bool HasRecentProjects => RecentProjects.Count > 0;

    /// <summary>
    /// Initializes a new instance of the <see cref="LauncherModal"/> class.
    /// </summary>
    public LauncherModal() : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="LauncherModal"/> class for the given recent store.
    /// </summary>
    /// <param name="recentStore">The recent-project store to read from, or <c>null</c> when unavailable.</param>
    public LauncherModal(IRecentProjectStore? recentStore)
    {
        InitializeComponent();
        DataContext = this;
        _recentStore = recentStore;
        NewProjectBtn.IsEnabled = false;
        OpenProjectBtn.IsEnabled = false;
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

            RefreshState();
        }
        catch (Exception ex)
        {
            ErrorMessage.Text = $"Could not load recent projects: {ex.Message}";
            ErrorMessage.IsVisible = true;
        }
    }

    /// <summary>
    /// Refreshes button enabled state based on whether a recent project is selected and exists.
    /// </summary>
    private void RefreshState()
    {
        var selected = RecentList.SelectedItem as RecentProject;
        OpenProjectBtn.IsEnabled = NewProjectHandler is not null && (selected is null || File.Exists(selected.Path));
        OpenProjectBtn.Content = selected is not null ? $"Open '{selected.Name}'" : "Open Project…";
    }

    private async void OnRecentSelected(object? sender, SelectionChangedEventArgs e)
    {
        RefreshState();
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
                Close(new LauncherResult(LauncherResult.LauncherAction.Create, path));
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

            var selected = RecentList.SelectedItem as RecentProject;
            string? path = null;

            if (selected is not null && File.Exists(selected.Path))
                path = selected.Path;
            else
                path = await OpenProjectHandler();

            if (!string.IsNullOrWhiteSpace(path))
                Close(new LauncherResult(LauncherResult.LauncherAction.Open, path));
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

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(LauncherResult.Cancel());
    }
}
