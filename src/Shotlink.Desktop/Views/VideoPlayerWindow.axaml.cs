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
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Desktop.Helpers;

namespace Shotlink.Desktop.Views;

/// <summary>
/// Standalone, modeless video preview window (FR-9). A "dumb host": the
/// <see cref="VideoPlayerCoordinator"/> owns the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>
/// and hands it to <see cref="EmbeddedVideoView"/> via <see cref="SetViewModel"/>; this window never constructs
/// or disposes the player. Closing the window posts <see cref="VideoPlayerCoordinator.Close"/> so the
/// coordinator disposes its resources and re-syncs <c>IsPlayerOpen</c> to the View > Player checkmark
/// (FR-2).
///
/// The LibVLC render window is embedded inside this window via <see cref="EmbeddedVideoView"/> (an
/// <see cref="Avalonia.Controls.NativeControlHost"/> subclass), so it is a genuine child of the Avalonia
/// surface and does not float as a separate <c>vlc (Direct3D11 output)</c> window. The obsolete Win32
/// <c>SetWindowPos</c> reposition mitigation that pinned a floating window to the video area is removed.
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
    /// Caches the <see cref="EmbeddedVideoView"/> located by <see cref="FindVideoView"/> so repeated
    /// player/log/dispose accesses do not re-traverse the window's visual tree on every call.
    /// Invalidated on <see cref="Window.Unloaded"/> when the ControlTemplate content may be rebuilt.
    /// </summary>
    private EmbeddedVideoView? _cachedVideoView;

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
        // Register AFTER InitializeComponent(): AddHandler on a Window only attaches when the element
        // is materialized, so subscribing at construction time leaves the handler unattached and
        // the window would not drag. MainWindow registers its handler the same way, after load.
        AddHandler(PointerPressedEvent, OnTitleBarPointerPressed, RoutingStrategies.Tunnel);
        // Invalidate the cached EmbeddedVideoView when the window unloads; the ControlTemplate content can be
        // rebuilt on reload, so the cached reference may no longer be the live one.
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// Binds this window to the view model and coordinator. The coordinator's shared
    /// <see cref="LibVLCSharp.Shared.MediaPlayer"/> is surfaced on <see cref="EmbeddedVideoView"/> so the window
    /// renders it. The <see cref="Closed"/> event is wired to the coordinator's
    /// <see cref="VideoPlayerCoordinator.Close"/>.
    /// </summary>
    public void SetViewModel(VideoPlayerViewModel viewModel, VideoPlayerCoordinator coordinator)
    {
        _vm = viewModel;
        _coordinator = coordinator;
        DataContext = viewModel;

        // EmbeddedVideoView attaches the LibVLC render window to the Avalonia-allocated native handle
        // when the control first attaches to the visual tree, so assigning the player here (or once
        // loaded) embeds it as a child of this window without any manual repositioning. Defer to Load
        // so the EmbeddedVideoView reference is actually in the tree.
        Loaded += OnLoaded;

        Closed += OnClosed;
    }

    /// <summary>
    /// Assigns the coordinator's shared <see cref="LibVLCSharp.Shared.MediaPlayer"/> to the
    /// <see cref="EmbeddedVideoView"/> once the window (and its native rendering host) is loaded, so the
    /// LibVLC render window is embedded inside this window as a child of the Avalonia surface.
    /// </summary>
    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        FindVideoView()?.MediaPlayer = _coordinator?.MediaPlayer;
    }

    /// <summary>
    /// Invalidates the cached <see cref="EmbeddedVideoView"/> when the window unloads, since the
    /// ControlTemplate content can be rebuilt on reload and the cached reference may no longer be live.
    /// </summary>
    private void OnUnloaded(object? sender, RoutedEventArgs e) => _cachedVideoView = null;

    /// <summary>
    /// Traverses the window's visual tree (which spans ControlTemplate namescopes) to locate the
    /// <see cref="EmbeddedVideoView"/>. <see cref="FindControl"/> searches only the current namescope and
    /// returns null for controls declared inside the window's ControlTemplate, so a tree walk is used.
    /// The first successful result is cached and reused until the window unloads.
    /// </summary>
    private EmbeddedVideoView? FindVideoView()
    {
        if (_cachedVideoView is not null)
            return _cachedVideoView;
        _cachedVideoView = this.GetSelfAndVisualDescendants().OfType<EmbeddedVideoView>().FirstOrDefault();
        return _cachedVideoView;
    }

    /// <inheritdoc/>
    public MediaPlayer? Player
    {
        get
        {
            var view = FindVideoView();
            _logger.LogDebug("Player.get; EmbeddedVideoView={Found}.", view is not null);
            return view?.MediaPlayer;
        }
        set
        {
            var view = FindVideoView();
            _logger.LogDebug("Player.set={Value}; EmbeddedVideoView={Found}.", value is not null, view is not null);
            // EmbeddedVideoView detaches the player from its native host when set to null, so the
            // coordinator can dispose it cleanly after this.
            view?.MediaPlayer = value;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Closed -= OnClosed;
        var view = FindVideoView();
        _logger.LogDebug("OnClosed; EmbeddedVideoView={Found}; closingFromCoordinator={Guard}.", view is not null, _closingFromCoordinator);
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
        _logger.LogInformation("Player drag handler: source={Source}; handled={Handled}; windowPoint={Point}; left={Left}.",
            e.Source?.GetType().Name, e.Handled, e.GetPosition(this), e.GetCurrentPoint(this).Properties.IsLeftButtonPressed);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || IsInsideCaptionChrome(e.Source)
            || IsOverInteractiveControl(e.Source)
            || TitleBar is null)
            return;

        var relative = e.GetCurrentPoint(TitleBar);
        if (relative.Position.X < 0
            || relative.Position.Y < 0
            || relative.Position.X > TitleBar.Bounds.Width
            || relative.Position.Y > TitleBar.Bounds.Height)
            return;

        BeginMoveDrag(e);
    }

    private static bool IsOverInteractiveControl(object? source)
    {
        var element = source as Visual;
        while (element is not null)
        {
            if (element is Button or Slider or TextBox or CheckBox)
                return true;
            element = element.GetVisualParent();
        }
        return false;
    }

    private static bool IsInsideCaptionChrome(object? source)
    {
        var element = source as Visual;
        while (element is not null)
        {
            if (element is Button button
                && button.GetValue(WindowDecorationProperties.ElementRoleProperty) is WindowDecorationsElementRole role
                && _captionRoles.Contains(role))
                return true;
            element = element.GetVisualParent();
        }
        return false;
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
        DataContext = new VideoPlayerViewModel(null);
    }
}
