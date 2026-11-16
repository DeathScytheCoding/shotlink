using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using LibVLCSharp.Avalonia;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
    private readonly ILogger _logger;
    private VideoPlayerViewModel? _vm;
    private VideoPlayerCoordinator? _coordinator;
    // Set by the coordinator before it calls Close() so OnClosed knows the close is already in
    // progress and must not re-enter _coordinator.Close() (which would recurse).
    private bool _closingFromCoordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerWindow"/> class.
    /// </summary>
    public VideoPlayerWindow(ILogger? logger = null)
    {
        _logger = logger ?? NullLogger.Instance;
        InitializeComponent();
        SetDesignTimeViewModel();

        // WindowDecorations="BorderOnly" removes the native title bar, so the OS no longer moves
        // the window on a title-bar drag. Restore dragging here (see OnTitleBarPointerPressed).
        AddHandler(PointerPressedEvent, OnTitleBarPointerPressed, RoutingStrategies.Tunnel);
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
        // VideoView lives inside the Window.Template ControlTemplate, so FindControl (which searches
        // the current namescope) cannot reach it — it returns null. Resolve it by traversing the
        // visual tree, which spans namescopes.
        var view = IsLoaded ? FindVideoView() : null;

        // LibVLCSharp sets MediaPlayer.Hwnd = the VideoView's native host handle only when that host
        // exists (attached + initialized). If MediaPlayer is assigned before the host exists, libvlc
        // renders into its own top-level "vlc (Direct3D11 output)" window and the video floats. Assign
        // the player after the window is loaded (so the native host exists); if it is already loaded,
        // assign immediately.
        if (view is not null)
        {
            view.MediaPlayer = _coordinator?.MediaPlayer;
        }
        else
        {
            Loaded += OnLoaded;
        }

        Closed += OnClosed;
    }
/// <summary>
/// Assigns the coordinator's shared <see cref="LibVLCSharp.Shared.MediaPlayer"/> to the
/// <c>VideoView</c> once the window (and its native rendering host) is loaded, so the native
/// surface is parented inside this window instead of floating separately.
/// </summary>
private void OnLoaded(object? sender, RoutedEventArgs e)
{
    Loaded -= OnLoaded;
    var view = FindVideoView();
    _logger.LogInformation("Loaded; VideoView found: {Found}. Assigning shared MediaPlayer.", view is not null);
    view?.MediaPlayer = _coordinator?.MediaPlayer;
}

/// <summary>
/// Traverses the window's visual tree (which spans ControlTemplate namescopes) to locate the
/// <see cref="VideoView"/>. <see cref="FindControl"/> searches only the current namescope and
/// returns null for controls declared inside the window's ControlTemplate, so a tree walk is used.
/// </summary>
private VideoView? FindVideoView()
    => this.GetSelfAndVisualDescendants().OfType<VideoView>().FirstOrDefault();

    /// <inheritdoc/>
    public MediaPlayer? Player
    {
        get
        {
            var view = FindVideoView();
            _logger.LogDebug("Player.get; VideoView={Found}.", view is not null);
            return view?.MediaPlayer;
        }
        set
        {
            var view = FindVideoView();
            _logger.LogDebug("Player.set={Value}; VideoView={Found}.", value is not null, view is not null);
            view?.MediaPlayer = value;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        var view = FindVideoView();
        _logger.LogDebug("OnClosed; VideoView={Found}; closingFromCoordinator={Guard}.", view is not null, _closingFromCoordinator);
        // Releasing the player from the surface lets the coordinator fully dispose it on Close.
        view?.MediaPlayer = null;

        // The coordinator calls window.Close() to close the window, then nulls its _window field
        // and sets IsPlayerOpen=false. If OnClosed ran because of that, the coordinator is already
        // tearing down its own state; don't call _coordinator.Close() again (it would re-enter).
        if (_closingFromCoordinator)
            return;

        _coordinator?.Close();
    }

    /// <summary>
    /// Caption buttons (minimize, maximize/restore, close) for the custom title bar. Mirrors the
    /// <see cref="MainWindow.OnCaptionButtonClicked"/> pattern: the Fluent theme's Caption class keeps
    /// native colors, so no custom hover styling is needed here.
    ///
    /// The buttons live inside the window's Window.Template ControlTemplate, so they are not compiled
    /// fields on this window. The clicked button is the sender itself, so identify it by its
    /// AutomationProperties.Name (set in the XAML) rather than resolving it by name.
    /// </summary>
    private void OnCaptionButtonClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;

        var name = AutomationProperties.GetName(button);

        switch (name)
        {
            case "Minimize":
                WindowState = WindowState.Minimized;
                break;
            case "Maximize":
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                break;
            case "Close":
                // Route through the coordinator so the shared player is torn down and IsPlayerOpen
                // re-syncs to the View > Player checkmark. The coordinator owns the window now.
                _coordinator?.Close();
                break;
        }
    }

    /// <summary>
    /// Closes the window for the coordinator. Sets the recursion guard first so the window's own
    /// <see cref="OnClosed"/> handler does not re-enter <see cref="VideoPlayerCoordinator.Close"/>.
    /// </summary>
    public void CloseFromCoordinator()
    {
        _closingFromCoordinator = true;
        Close();
    }

    /// <summary>
    /// Restores window dragging on the custom title-bar region. Mirrors the MainWindow pattern:
    /// WindowDecorations="BorderOnly" removes the native title bar, so the OS no longer moves the
    /// window on a drag. This handler runs on the tunneling phase of PointerPressed so it reaches the
    /// window before any child can mark the event Handled.
    /// </summary>
    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        // A press on a caption button must route to that button, not start a window-move drag.
        var element = e.Source as Avalonia.Visual;
        while (element is not null)
        {
            if (element is Button b &&
                b.GetValue(WindowDecorationProperties.ElementRoleProperty) is WindowDecorationsElementRole role &&
                _captionRoles.Contains(role))
                return;
            element = element.GetVisualParent();
        }

        // Skip presses on interactive controls (scrubber slider, transport buttons, volume slider,
        // etc.) so their own input isn't hijacked into a window move.
        var interactive = e.Source as Avalonia.Visual;
        while (interactive is not null)
        {
            if (interactive is Button
                || interactive is Slider
                || interactive is TextBox
                || interactive is CheckBox)
                return;
            interactive = interactive.GetVisualParent();
        }

        BeginMoveDrag(e);
    }

    private static readonly HashSet<WindowDecorationsElementRole> _captionRoles = new()
    {
        WindowDecorationsElementRole.MinimizeButton,
        WindowDecorationsElementRole.MaximizeButton,
        WindowDecorationsElementRole.CloseButton,
    };

    private void SetDesignTimeViewModel()
    {
        // Design-time preview. The coordinator replaces this at runtime via SetViewModel; construct a
        // view model with a null coordinator so the VS designer does not touch the native LibVLC engine.
        DataContext = new VideoPlayerViewModel(null!);
    }
}
