using Avalonia;
using Avalonia.Animation;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop.Views.Dialogs;
using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Shotlink.Desktop;

public partial class MainWindow : Window
{
    // --- Transient status bar auto-clear (UI-specific, must live in the Desktop layer) ---

    private readonly DispatcherTimer _statusAutoClearTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime? _lastStatusShownAt;
    private CancellationTokenSource? _csvImportCts;

    /// <summary>Public parameterless constructor required by Avalonia's runtime XAML loader.</summary>
    public MainWindow() : this(NullLogger<MainWindow>.Instance)
    {
    }

    public MainWindow(ILogger<MainWindow> logger)
    {
        InitializeComponent();

        // Build the caption button glyphs as Segoe MDL2 Assets icon fonts. These glyphs are drawn
        // for the title-bar chrome so they stay centered, unlike the raw Unicode used before.
        MinimizeButton.Content = CaptionGlyph("\uE921"); // ChromeMinimize
        MaximizeButton.Content = CaptionGlyph("\uE922"); // ChromeMaximize
        CloseButton.Content = CaptionGlyph("\uE894");    // ChromeClose

        // Keep the maximize/restore caption button glyph in sync with the window state.
        PropertyChanged += OnWindowPropertyChanged;

        // Route the whole-window drag through a tunneling handler on PointerPressedEvent so every
        // region of the custom title bar moves the window, even where caption-button children would
        // otherwise swallow the bubbling PointerPressed before it reaches the border. Avalonia has no
        // separate Preview event, so subscribe with AddHandler + RoutingStrategies.Tunnel.
        AddHandler(PointerPressedEvent, OnTitleBarPointerPressed, RoutingStrategies.Tunnel);
    }

    // --- Transfer-page reveal ---

    // The Transfer page's clip list lives inside a lazily-realized TabItem (the Transfer tab is not
    // the default page), so a window-load fade-in fires before that content exists and leaves the
    // pane stuck at Opacity 0. Instead we fade the clip list in when the Transfer tab is selected, so
    // the animation runs against realized content. Only Opacity is animated, which is cheap and keeps
    // the backdrop blur itself from animating. TabItem has no SelectionChanged event, so we subscribe
    // to the parent TabControl and gate on the Transfer tab being selected.
    private void OnTabControlSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // The TabControl raises SelectionChanged during its own initialization, before the x:Name
        // fields are assigned, so TransferNavItem can still be null then. Guard against that and
        // against a programmatic re-entrance so the fade-in runs only on a real user selection.
        if (TransferNavItem is null)
            return;

        // Fade in only once: the fade-in settles the pane at Opacity 1 (see FadeInTransferClipsAsync),
        // so once it has run the pane is no longer at its base Opacity 0 and later selections (e.g.
        // picking a different shot) must not re-trigger it.
        if (TransferNavItem.IsSelected && TransferClipsPane.Opacity < 1d)
            _ = FadeInTransferClipsAsync(TransferClipsPane);
    }

    private static async Task FadeInTransferClipsAsync(Control pane)
    {
        var animation = new Animation
        {
            Delay = TimeSpan.FromMilliseconds(120),
            Duration = TimeSpan.FromMilliseconds(350),
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0),
                    Setters = { new Setter { Property = OpacityProperty, Value = 0d } },
                },
                new KeyFrame
                {
                    Cue = new Cue(1),
                    Setters = { new Setter { Property = OpacityProperty, Value = 1d } },
                },
            },
        };
        await animation.RunAsync(pane);
        // An animation releases its hold on the property when it completes, so without this the
        // pane reverts to its base Opacity="0" from the XAML. Force the final value to settle it.
        pane.Opacity = 1d;
    }

    // Returns a Segoe MDL2 Assets icon font for the given glyph code point, sized to the caption
    // bar. Uses a TextBlock with an explicit FontFamily so the glyph renders centered against the
    // button's Foreground (white).
    private static TextBlock CaptionGlyph(string glyph) => new()
    {
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        Text = glyph,
        FontSize = 12,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Frosted-Prism theme switch (Phase 11). Toggles the app's ThemeVariant, which flips every
    // DynamicResource-bound glass surface in App.axaml at runtime. Desktop-only glue; the Core
    // layer is untouched.
    private void OnThemeLightClicked(object? sender, RoutedEventArgs e) => App.SetThemeVariant(ThemeVariant.Light);

    private void OnThemeDarkClicked(object? sender, RoutedEventArgs e) => App.SetThemeVariant(ThemeVariant.Dark);

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        // Swap the maximize/restore glyph whenever the window state flips. The button's base content
        // is a Segoe MDL2 Assets icon font; this only swaps the glyph code point so the icon stays
        // centered in the title bar.
        MaximizeButton.Content = CaptionGlyph(WindowState == WindowState.Maximized ? "\uE923" : "\uE922");
    }

    // Wires the Core ProjectBarViewModel's project commands to the Desktop dialogs. Called by
    // App after the window's DataContext is assigned. The Core view model owns all command logic
    // and reporting; this only supplies the dialog entry points.
    public void WireProjectDialogs(IDesktopProjectDialogService dialogService)
    {
        var vm = DataContext as MainWindowViewModel;
        if (vm?.ProjectBar is null)
            return;

        vm.ShotList.RevealFile = path =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                vm.ShowTransientStatus($"Could not open Explorer: {ex.Message}", StatusBarSeverity.Error);
            }
        };
        vm.ShowRelinkPreviewAsync = proposals => new RelinkDialog(proposals).ShowDialog<IReadOnlyDictionary<Guid, string>?>(this);
        vm.ConfirmAsync = (title, message, label) => ConfirmDialog.ShowAsync(this, title, message, label);
        vm.ProjectBar.NewProjectHandler = () => dialogService.ShowNewProjectDialogAsync(this);
        vm.ProjectBar.OpenProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(this);
        vm.ProjectBar.SaveAsProjectHandler = () => dialogService.ShowSaveAsDialogAsync(this);
        vm.ProjectBar.RunSaveHandler = save => RunBlockingAsync("Saving project...", save);
        vm.ProjectBar.ShowLegacyProjectWarning = OnLegacyProjectWarningAsync;
        vm.ProjectBar.ReviewMediaRootsAsync = roots =>
            new Views.Dialogs.MediaRootsApprovalDialog(roots, vm.IsMediaRootApproved)
                .ShowDialog<IReadOnlyList<string>?>(this);
        vm.ProjectBar.ApplyMediaRootApprovalsAsync = vm.ApplyMediaRootApprovalsAsync;
        // Open Recent uses the same file picker as Open Project; it is populated via
        // ProjectBar.LoadRecentAsync() so the submenu is enabled when there are recent projects.
        vm.ProjectBar.OpenRecentProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(this);
    }

    // Surfaces the D14 older-project warning before opening a legacy store. Returns true when
    // the user chooses to open anyway (the project opens), or false when they cancel (the
    // ViewModel reverts to the previous project). Runs on the UI thread.
    private async Task<bool> OnLegacyProjectWarningAsync(IProjectResult result)
    {
        var modal = new OlderProjectWarningModal();
        var accepted = await modal.ShowDialog<bool>(this);
        return accepted;
    }

    // Wires up the 10-second transient status bar auto-clear. Called by App after the window's
    // DataContext is assigned, since the ViewModel is created via DI there.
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

        // Warnings and errors can name a recovery file, so give the user longer to read them.
        var visibleFor = TimeSpan.FromSeconds(vm.StatusBarSeverityValue == StatusBarSeverity.Normal ? 10 : 30);
        if (DateTime.UtcNow - lastShown < visibleFor)
            return;

        // Clearing goes through the same funnel and does not re-arm the timer.
        vm.ShowTransientStatus(string.Empty);
    }

    // --- Copy to Folders (UI-specific: requires the dialog, which lives in the Desktop layer) ---

    // Opens the "Copy to Folders" dialog and, when confirmed, invokes the Core
    // <see cref="Shotlink.Core.Projects.ClipFolderExporter"/> against the active project's store.
    // Returns null when the user cancels; the Core command turns that into a no-op.
    public async Task<Shotlink.Core.Projects.ClipExportResult> RunCopyToFoldersAsync(
        Shotlink.Core.Projects.ClipFolderExporter exporter, MainWindowViewModel vm)
    {
        var dialog = new Views.Dialogs.CopyToFoldersDialog();
        var plan = await exporter.GetPlanAsync(vm.TransferPane.DbOptions);
        dialog.SetPlan(plan);
        await dialog.ShowDialog(this);
        if (dialog.Result is not { } choice)
            return null!;
        var (title, folder) = choice;

        var progressDialog = new Views.Dialogs.CopyToFoldersProgressDialog();
        var progress = new Progress<int>(percent => progressDialog.ReportProgress(percent));

        // Run the copy off the UI thread. The Core exporter uses synchronous EF Core queries and
        // file operations, so running it here keeps the UI responsive and lets the progress dialog
        // update as each clip is copied. Progress<int> captures the UI SynchronizationContext, so
        // ReportProgress runs on the UI thread even though the export runs on a background thread.
        // The options and token are read here because the dialog may close, and the project may
        // change, before the background work starts.
        var projectOptions = vm.TransferPane.DbOptions;
        var exportTask = vm.ProjectBar.Operations.RunAsync(
            token => Task.Run(() => exporter.ExportAsync(projectOptions, folder, title, token, progress), token),
            belongsToProject: true, progressDialog.CancellationToken);

        // Show the progress dialog without blocking the UI thread, so progress reports can be
        // marshalled back and displayed while the copy runs.
        progressDialog.Show(this);

        ClipExportResult? result = null;
        try
        {
            result = await exportTask;
        }
        catch (ClipExportCanceledException ex)
        {
            result = ex.PartialResult;
        }
        catch (OperationCanceledException)
        {
            // Cancelled before the first file; the Core command treats null as a no-op.
            vm.ShowTransientStatus("Copy cancelled; nothing was copied.");
            return null!;
        }
        finally
        {
            // Close the dialog as soon as the copy finishes (or is cancelled).
            progressDialog.Close();
        }

        return result!;
    }

    // --- Project format export (UI-specific: the dropdown menu items live on the Transfer page;
    // the SaveFileDialog/FolderPicker logic lives here, in the Desktop layer, so Core stays UI-free) ---

    // Chooses the destination for the given exporter (a save-file dialog for file formats, a folder
    // picker for the folder tree), then runs the Core TransferPaneViewModel.ExportAsync against the
    // active project's store. The Core view model loads the shots and delegates to the selected
    // IProjectFormatExporter. Reports success/failure through the transient status bar.
    private async Task ExportWithFormatAsync(MainWindowViewModel vm, IProjectFormatExporter exporter,
        ManifestPrivacyMode? manifestPrivacyMode = null)
    {
        var projectOptions = vm.TransferPane.DbOptions;
        string? destination = null;
        try
        {
            if (exporter.SupportsSaveDialog)
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null) return;
                var picker = new FilePickerSaveOptions
                {
                    Title = $"Export to {exporter.Name}",
                    DefaultExtension = exporter.DefaultExtension.TrimStart('.'),
                    SuggestedFileName = "Export" + exporter.DefaultExtension,
                    ShowOverwritePrompt = true,
                };
                var saved = await topLevel.StorageProvider.SaveFilePickerAsync(picker);
                if (saved is null)
                    return; // user cancelled
                destination = saved.Path.LocalPath;
            }
            else
            {
                var topLevel = TopLevel.GetTopLevel(this);
                if (topLevel is null) return;
                var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
                    new FolderPickerOpenOptions { AllowMultiple = false, Title = $"Export {exporter.Name} to" });
                if (folders is not { Count: > 0 })
                    return; // user cancelled
                destination = folders[0].Path.LocalPath;
            }
        }
        catch (OperationCanceledException)
        {
            return; // picker dismissed
        }
        catch (Exception ex)
        {
            vm.ShowTransientStatus($"Could not choose export location: {ex.Message}", StatusBarSeverity.Error);
            return;
        }

        if (destination is null)
            return;

        if (!ReferenceEquals(projectOptions, vm.TransferPane.DbOptions))
        {
            vm.ShowTransientStatus("The project changed before the export began.", StatusBarSeverity.Warning);
            return;
        }

        try
        {
            await RunBlockingAsync("Exporting...", token => vm.ProjectBar.Operations.RunAsync(async exportToken =>
            {
                await vm.TransferPane.ExportAsync(exporter, destination, exportToken, manifestPrivacyMode);
                return true;
            }, belongsToProject: true, token));
            if (!ReferenceEquals(projectOptions, vm.TransferPane.DbOptions))
                return;
            var summary = vm.TransferPane.ExportSummary;
            if (!string.IsNullOrWhiteSpace(summary))
            {
                var severity = summary.StartsWith("Export failed:", StringComparison.Ordinal)
                    ? StatusBarSeverity.Error
                    : StatusBarSeverity.Normal;
                vm.ShowTransientStatus(summary, severity);
            }
        }
        catch (Exception ex)
        {
            vm.ShowTransientStatus($"Export failed: {ex.Message}", StatusBarSeverity.Error);
        }
    }

    // Runs work that must not overlap with editing. The window is disabled at once; a dialog with a
    // Cancel button appears only when the work takes long enough to notice.
    internal async Task<T> RunBlockingAsync<T>(string title, Func<CancellationToken, Task<T>> operation)
    {
        using var cancellation = new CancellationTokenSource();
        IsEnabled = false;
        Views.Dialogs.OperationProgressDialog? dialog = null;
        try
        {
            var running = operation(cancellation.Token);
            if (await Task.WhenAny(running, Task.Delay(TimeSpan.FromMilliseconds(400))) != running && IsVisible)
            {
                dialog = new Views.Dialogs.OperationProgressDialog(title, cancellation.Cancel);
                _ = dialog.ShowDialog(this);
            }

            return await running;
        }
        finally
        {
            dialog?.Finish();
            IsEnabled = true;
        }
    }

    // Export to Shotlink Bin Manifest (.json). File format, so a save-file dialog is shown.
    private async void OnExportShotlinkBinClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var exporter = vm.TransferPane.AvailableFormats.FirstOrDefault(e => e is ShotlinkBinManifestExporter);
        if (exporter is null)
        {
            vm.ShowTransientStatus("Shotlink Bin Manifest export is not available.");
            return;
        }
        var privacyDialog = new ManifestPrivacyDialog();
        var privacyMode = await privacyDialog.ShowDialog<ManifestPrivacyMode?>(this);
        if (privacyMode is null)
            return;
        await ExportWithFormatAsync(vm, exporter, privacyMode);
    }

    // --- Media file picker (UI-specific: requires the top-level StorageProvider) ---

    private async void OnRelinkMissingMediaClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the folder that now contains the missing media",
            AllowMultiple = false,
        });

        if (folders.Count > 0)
            await vm.RelinkMissingMediaAsync(folders[0].Path.LocalPath);
    }

    // --- Media browser tab (V1-32) ---

    private async void OnMediaBrowseClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose a folder to browse",
            AllowMultiple = false,
        });

        if (folders.Count > 0)
        {
            var folder = folders[0].Path.LocalPath;
            await vm.ApproveMediaRootAsync(folder);
            vm.MediaBrowser.NavigateTo(folder);
        }
    }

    private void OnMediaUpClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.MediaBrowser.GoUp();
    }

    private void OnMediaItemDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
            vm.MediaBrowser.OpenSelectedFolder();
    }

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

    // --- Window dragging ---

    // The custom title bar replaces the native title bar (WindowDecorations="BorderOnly"), so the
    // OS no longer moves the window when the title bar region is dragged. This handler restores drag
    // behavior by invoking BeginMoveDrag on any left button press over the title-bar border.
    //
    // It subscribes with RoutingStrategies.Tunnel on PointerPressedEvent, so it runs on the tunneling
    // (top-down) phase of the routed event rather than the border's own bubbling PointerPressed.
    // The caption buttons and other children swallow the bubbling event (they mark it Handled) before
    // it reaches the border, so presses on the empty space beside/between controls were never handled
    // and the window would not drag. A tunneling event reaches the window ancestor BEFORE any child can
    // mark Handled, so every region of the bar now drags uniformly.
    //
    // The Menu and the caption buttons both live inside this border, so a press on either a menu
    // item or a caption button (minimize/maximize/restore/close) would otherwise start a window-move
    // drag that cancels the button's click. Skip the drag when the press originates inside a MenuItem
    // or a caption button (or any nested control).
    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Other buttons pass through; only the left mouse button starts a window move.
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        // Skip presses that must route to their own control: a caption button (minimize/maximize/
        // restore/close) or a menu item. Starting a window-move drag over either would swallow that
        // control's click, so we bail for those before we look at position.
        if (IsInsideCaptionChrome(e.Source))
            return;

        if (IsOverInteractiveControl(e.Source))
            return;

        // Gate the move on the press position relative to the title-bar border itself, not on the
        // control that happens to sit under the pointer. The caption buttons, the title-text label,
        // and the empty band between them all live inside this border, but a press can originate in a
        // control layered over the band that is a sibling of the border rather than a descendant of
        // it. Measuring against the border's own bounds keeps those presses draggable while still
        // rejecting presses below the band (panes, footer).
        if (TitleBar is null)
            return;

        var relative = e.GetCurrentPoint(TitleBar);
        if (relative.Position.X < 0
            || relative.Position.Y < 0
            || relative.Position.X > TitleBar.Bounds.Width
            || relative.Position.Y > TitleBar.Bounds.Height)
            return;

        BeginMoveDrag(e);
    }

    // True when the pressed element is a control that needs its own routed input: a caption or menu
    // item, or any interactive widget such as a button, tab, text box, slider, checkbox, combo box,
    // list item, or scrollbar thumb. Starting a window drag over any of these would swallow its
    // events, so we skip the drag for all of them.
    private static bool IsOverInteractiveControl(object? source)
    {
        var element = source as Avalonia.Visual;
        while (element is not null)
        {
            // Match the clickable children but not the Menu container itself: the Menu spans the whole
            // left title-bar column, so a bare ItemsControl match would swallow the drag for that
            // entire region. Only its actual clickable children (MenuItem) need their events routed.
            if (element is Button
                || element is MenuItem
                || element is TabItem
                || element is TabStrip
                || element is TextBox
                || element is Slider
                || element is CheckBox
                || element is RadioButton
                || element is ToggleButton
                || element is ComboBox
                || element is ScrollViewer
                || element is Thumb)
                return true;

            element = element.GetVisualParent();
        }
        return false;
    }

    // True when the pressed element is part of the custom title-bar chrome that must never start a
    // window drag: a caption button (minimize/maximize/restore/close) or a menu item. The pressed
    // element's source may be the glyph TextBlock inside a caption button, so walk the visual tree
    // and bail out when we reach a Button carrying the Caption class or any nested MenuItem.
    private static bool IsInsideCaptionChrome(object? source)
    {
        // Walk the visual tree from the pressed element up to the window. Start from Visual
        // (not Control) because the caption glyph is a TextBlock, which is not a Control and would
        // otherwise slip through and start a window drag instead of clicking the caption button.
        var element = source as Avalonia.Visual;
        while (element is not null)
        {
            if (element is MenuItem)
                return true;

            if (element is Button button && button.Classes.Contains("Caption"))
                return true;

            element = element.GetVisualParent();
        }
        return false;
    }

    // --- Caption buttons (minimize, maximize/restore, close) ---

    private void OnCaptionButtonClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        switch (button)
        {
            case Button _ when ReferenceEquals(button, MinimizeButton):
                WindowState = WindowState.Minimized;
                break;
            case Button _ when ReferenceEquals(button, MaximizeButton):
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
                break;
            case Button _ when ReferenceEquals(button, CloseButton):
                Close();
                break;
        }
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

    private async void OnImportCsvClicked(object? sender, RoutedEventArgs e)
    {
        if (_csvImportCts is not null) return;
        if (DataContext is not MainWindowViewModel mainVm) return;

        // Guard: a project must be open.
        if (mainVm.ProjectBar.IsProjectOpen is false)
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Shots from CSV",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("CSV Files")
                {
                    Patterns = new[] { "*.csv" },
                },
            },
        });

        if (files.Count == 0) return;

        if (_csvImportCts is not null) return;
        using var cancellation = new CancellationTokenSource();
        _csvImportCts = cancellation;
        CancelCsvImportMenuItem.IsEnabled = true;
        ImportCsvMenuItem.IsEnabled = false;
        try
        {
            var (success, message) = await mainVm.ProjectBar.Operations.RunAsync(
                token => mainVm.ShotList.ImportShotsFromCsvAsync(files[0].Path.LocalPath, token),
                belongsToProject: true, cancellation.Token);
            if (success || cancellation.IsCancellationRequested)
                mainVm.StatusBarMessage = message;
            else
                mainVm.ShowTransientStatus(message, StatusBarSeverity.Error);
        }
        finally
        {
            _csvImportCts = null;
            CancelCsvImportMenuItem.IsEnabled = false;
            ImportCsvMenuItem.IsEnabled = true;
        }
    }

    private void OnCancelCsvImportClicked(object? sender, RoutedEventArgs e) => _csvImportCts?.Cancel();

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

    private void OnUnlinkPointerEntered(object? sender, RoutedEventArgs e)
    {
        var brush = FindUnlinkMark(sender as Button);
        if (brush is not null)
            brush.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.Parse("#D8B4FE")));
    }

    private void OnUnlinkPointerExited(object? sender, RoutedEventArgs e)
    {
        var brush = FindUnlinkMark(sender as Button);
        if (brush is not null)
            brush.SetValue(Shape.StrokeProperty, new SolidColorBrush(Colors.White));
    }

    private static Path? FindUnlinkMark(Button? button)
    {
        return button?.Content as Path;
    }
}
