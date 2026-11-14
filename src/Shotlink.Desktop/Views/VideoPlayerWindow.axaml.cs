using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LibVLCSharp.Avalonia;
using LibVLCSharp.Shared;
using Avalonia.Controls.Chrome;
using Shotlink.Desktop.Helpers;

namespace Shotlink.Desktop.Views;

/// <summary>
/// Standalone, modeless video preview window (FR-9). A "dumb host": the
/// <see cref="VideoPlayerCoordinator"/> owns the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>
/// and hands it to <see cref="VideoView"/> via <see cref="SetViewModel"/>; this window never constructs
/// or disposes the player. Closing the window posts <see cref="VideoPlayerCoordinator.Close"/> so the
/// coordinator disposes its resources and re-syncs <c>IsPlayerOpen</c> to the View > Player checkmark
/// (FR-2).
/// </summary>
public partial class VideoPlayerWindow : Window, IPlayerSurface
{
    private VideoPlayerViewModel? _vm;
    private VideoPlayerCoordinator? _coordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerWindow"/> class.
    /// </summary>
    public VideoPlayerWindow()
    {
        InitializeComponent();
        SetDesignTimeViewModel();
    }

    /// <summary>
    /// Binds this window to the view model and coordinator. The coordinator's shared
    /// <see cref="LibVLCSharp.Shared.MediaPlayer"/> is surfaced on <see cref="VideoView"/> so the window
    /// renders it, and the <see cref="Closed"/> event is wired to the coordinator's
    /// <see cref="VideoPlayerCoordinator.Close"/>.
    /// </summary>
    public void SetViewModel(VideoPlayerViewModel viewModel, VideoPlayerCoordinator coordinator)
    {
        _vm = viewModel;
        _coordinator = coordinator;
        DataContext = viewModel;

        // The coordinator owns the shared player; the surface only receives it for rendering.
        // VideoView lives inside a ControlTemplate, so it is resolved from the visual tree.
        var view = this.FindControl<VideoView>("VideoView");
        view?.MediaPlayer = coordinator.MediaPlayer;

        Closed += OnClosed;
    }

    /// <inheritdoc/>
    public MediaPlayer? Player
    {
        get => this.FindControl<VideoView>("VideoView")?.MediaPlayer;
        set => this.FindControl<VideoView>("VideoView")?.MediaPlayer = value;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        // Releasing the player from the surface lets the coordinator fully dispose it on Close.
        this.FindControl<VideoView>("VideoView")?.MediaPlayer = null;
        _coordinator?.Close();
    }

    /// <summary>
    /// Caption buttons (minimize, maximize/restore, close) for the custom title bar. Mirrors the
    /// <see cref="MainWindow.OnCaptionButtonClicked"/> pattern: the Fluent theme's Caption class keeps
    /// native colors, so no custom hover styling is needed here.
    ///
    /// The buttons live inside the window's ControlTemplate, so they are not compiled fields; resolve
    /// them by name from the realized template.
    /// </summary>
    private void OnCaptionButtonClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        var minimize = this.FindControl<Button>("MinimizeButton");
        var maximize = this.FindControl<Button>("MaximizeButton");
        var close = this.FindControl<Button>("CloseButton");

        if (ReferenceEquals(button, minimize))
        {
            WindowState = WindowState.Minimized;
        }
        else if (ReferenceEquals(button, maximize))
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        else if (ReferenceEquals(button, close))
        {
            Close();
        }
    }

    private void SetDesignTimeViewModel()
    {
        // Design-time preview. The coordinator replaces this at runtime via SetViewModel; construct a
        // view model with a null coordinator so the VS designer does not touch the native LibVLC engine.
        DataContext = new VideoPlayerViewModel(null!);
    }
}
