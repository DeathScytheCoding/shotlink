using Avalonia;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Shotlink.Core.Projects;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop.Views.Dialogs;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace Shotlink.Desktop;

public partial class MainWindow : Window
{
    // --- Transient status bar auto-clear (UI-specific, must live in the Desktop layer) ---

    private readonly DispatcherTimer _statusAutoClearTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime? _lastStatusShownAt;

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Wires the Core ProjectBarViewModel's project commands to the Desktop dialogs. Called by
    /// <see cref="App"/> after the window's <see cref="DataContext"/> is assigned. The Core view model
    /// owns all command logic and reporting; this only supplies the dialog entry points.
    /// </summary>
    public void WireProjectDialogs(IDesktopProjectDialogService dialogService)
    {
        var vm = DataContext as MainWindowViewModel;
        if (vm?.ProjectBar is null)
            return;

        vm.ProjectBar.NewProjectHandler = () => dialogService.ShowNewProjectDialogAsync(this);
        vm.ProjectBar.OpenProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(this);
        vm.ProjectBar.SaveAsProjectHandler = () => dialogService.ShowSaveAsDialogAsync(this);
        vm.ProjectBar.ShowLegacyProjectWarning = OnLegacyProjectWarningAsync;
        // Open Recent uses the same file picker as Open Project; it is populated via
        // ProjectBar.LoadRecentAsync() so the submenu is enabled when there are recent projects.
        vm.ProjectBar.OpenRecentProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(this);
    }

    /// <summary>
    /// Surfaces the D14 older-project warning before opening a legacy store. Returns <c>true</c>
    /// when the user chooses to open anyway (the project opens), or <c>false</c> when they cancel
    /// (the ViewModel reverts to the previous project). Runs on the UI thread.
    /// </summary>
    private async Task<bool> OnLegacyProjectWarningAsync(IProjectResult result)
    {
        var modal = new OlderProjectWarningModal();
        var accepted = await modal.ShowDialog<bool>(this);
        return accepted;
    }

    /// <summary>
    /// Wires up the 10-second transient status bar auto-clear. Called by App after the
    /// window's DataContext is assigned, since the ViewModel is created via DI there.
    /// </summary>
    public void StartStatusBarAutoClear(MainWindowViewModel vm)
    {
        vm.PropertyChanged += OnStatusBarMessageChanged;
        _statusAutoClearTimer.Tick += OnStatusAutoClearTick;
        _statusAutoClearTimer.Start();
    }

    private void OnStatusBarMessageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not MainWindowViewModel vm || e.PropertyName != nameof(MainWindowViewModel.StatusBarMessage))
            return;

        // Only record a timestamp when a message actually appears, so the auto-clear
        // itself does not re-arm the 10-second window.
        _lastStatusShownAt = !string.IsNullOrWhiteSpace(vm.StatusBarMessage) ? DateTime.UtcNow : null;
    }

    private void OnStatusAutoClearTick(object? sender, EventArgs e)
    {
        var vm = DataContext as MainWindowViewModel;
        if (vm is null || string.IsNullOrWhiteSpace(vm.StatusBarMessage))
            return;

        if (_lastStatusShownAt is not { } lastShown)
            return;

        if (DateTime.UtcNow - lastShown < TimeSpan.FromSeconds(10))
            return;

        // Clearing goes through the same funnel and does not re-arm the timer.
        vm.ShowTransientStatus(string.Empty);
    }

    // --- Media file picker (UI-specific: requires the top-level StorageProvider) ---

    private async void OnAddVideoFilesClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm)
            return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add Video Files to Project",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Video Files")
                {
                    Patterns = new[] { "*.mp4", "*.mov", "*.mxf", "*.avi", "*.mkv", "*.webm", "*.m4v" },
                },
            },
        });

        if (files.Count > 0)
            await vm.AddVideoFilesAsync(files.Select(file => file.Path.LocalPath).ToArray());
    }

    private async void OnRefreshMetadataClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        await vm.RefreshMetadata();
    }

    // --- Add Shot dialog (UI-specific: modal window) ---

    private async void OnAddShotClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel mainVm) return;

        var dialog = new Views.Dialogs.AddShotDialog(mainVm.ShotList);
        var result = await dialog.ShowDialog<bool>(this);

        if (result == true)
        {
            mainVm.StatusBarMessage = "Shot created.";
        }
    }

    // --- Edit Shot dialog (UI-specific: modal window) ---

    private async void OnEditShotClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel mainVm) return;

        var shot = mainVm.ShotList.SelectedShot;
        if (shot is null)
        {
            return;
        }

        var dialog = new Views.Dialogs.EditShotDialog(mainVm.ShotList, shot);
        var result = await dialog.ShowDialog<bool>(this);

        if (result == true)
        {
            mainVm.StatusBarMessage = "Shot updated.";
        }
    }

    // --- Per-clip unlink (nested DataTemplate can't resolve parent VM at compile time) ---

    private async void OnUnlinkClipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        var linkedClip = btn.DataContext as LinkedClip;
        if (linkedClip is null) return;

        // Walk up the visual tree to find the enclosing ShotItemViewModel.
        var element = btn.GetVisualParent();
        while (element is Avalonia.Controls.Control control)
        {
            if (control.DataContext is ShotItemViewModel itemVm)
            {
                await itemVm.UnlinkClipAsync(linkedClip.ClipId);
                return;
            }
            element = control.GetVisualParent();
        }
    }
}
