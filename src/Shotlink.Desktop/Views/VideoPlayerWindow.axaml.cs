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
        // Register AFTER InitializeComponent(): AddHandler on a Window only attaches when the element
        // is materialized, so subscribing at construction time leaves the handler unattached and
        // the window would not drag. MainWindow registers its handler the same way, after load.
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
            LogPlayerSurfaceState("before immediate player assignment", view);
            view.MediaPlayer = _coordinator?.MediaPlayer;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => LogPlayerSurfaceState("after immediate player assignment", view),
                Avalonia.Threading.DispatcherPriority.Background);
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

    // Airspace fix: the native LibVLC window is a separate floating Win32 window that renders
    // above Avalonia content and captures input before routed events fire. If its screen
    // rectangle extends above the window top (into the title-bar region), press there and the
    // native host swallows them, so the window never drags. Reposition the native surface to sit
    // exactly over the video area (Row 1) and raise it above Avalonia content.
    if (view is not null)
    {
        LogPlayerSurfaceState("before loaded player assignment", view);
        view.MediaPlayer = _coordinator?.MediaPlayer;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => LogPlayerSurfaceState("after loaded player assignment", view),
            Avalonia.Threading.DispatcherPriority.Background);
    }
}

private void LogPlayerSurfaceState(string stage, VideoView view)
{
    var hwnd = _coordinator?.MediaPlayer?.Hwnd ?? IntPtr.Zero;
    _logger.LogInformation(
        "Player surface {Stage}: windowPosition={WindowPosition}; windowBounds={WindowBounds}; videoBounds={VideoBounds}; videoPoint={VideoPoint}; playerHwnd=0x{Hwnd:X8}.",
        stage, Position, Bounds, view.Bounds, view.TranslatePoint(new Point(0, 0), this), hwnd.ToInt64());

    if (hwnd != IntPtr.Zero)
        RepositionNativeSurface(view);
}

/// <summary>
/// Aligns the native LibVLC window to the video area and raises it above Avalonia content so
/// the title bar stays drag-able. The native LibVLC window is a separate floating Win32 window
/// that renders above Avalonia content; when its screen rectangle drifts above the window top
/// it covers the title bar and swallows presses there, so the window never drags.
/// </summary>
private void RepositionNativeSurface(VideoView view)
{
    var hwnd = _coordinator?.MediaPlayer?.Hwnd ?? IntPtr.Zero;
    if (hwnd == IntPtr.Zero)
    {
        _logger.LogDebug("RepositionNativeSurface; no native surface yet (Hwnd=Zero).");
        return;
    }

    // Report where the native LibVLC window actually is, so we can see whether its airspace covers
    // the title bar (Row 0) and swallows presses there.
    GetWindowRect(hwnd, out var nativeRect);
    _logger.LogInformation(
        "RepositionNativeSurface; nativeHwnd=0x{Hwnd:X8}; nativeScreenRect=(L={L},T={T},R={R},B={B}); w={W},h={H}.",
        hwnd.ToInt32(), nativeRect.Left, nativeRect.Top, nativeRect.Right, nativeRect.Bottom,
        nativeRect.Right - nativeRect.Left, nativeRect.Bottom - nativeRect.Top);

    // Translate the VideoView's window-relative bounds into screen coordinates, then pin the
    // native surface to that rectangle.
    var topLeft = view.TranslatePoint(new Point(0, 0), this);
    var bottomRight = view.TranslatePoint(new Point(view.Bounds.Width, view.Bounds.Height), this);
    var left = (int)(topLeft?.X ?? 0);
    var top = (int)(topLeft?.Y ?? 0);
    var right = (int)(bottomRight?.X ?? left);
    var bottom = (int)(bottomRight?.Y ?? top);
    var screenLeft = this.Position.X + left;
    var screenTop = this.Position.Y + top;
    var screenRight = this.Position.X + right;
    var screenBottom = this.Position.Y + bottom;

    _logger.LogInformation(
        "RepositionNativeSurface; videoScreenRect=(L={L},T={T},R={R},B={B}).",
        screenLeft, screenTop, screenRight, screenBottom);

    SetWindowPos(hwnd, HWND_TOPMOST, screenLeft, screenTop,
        screenRight - screenLeft, screenBottom - screenTop, SWP_SHOWWINDOW);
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
        DataContext = new VideoPlayerViewModel(null!);
    }
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
private static extern bool SetWindowPos(IntPtr hwnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

private struct RECT
{
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}

private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
private const uint SWP_SHOWWINDOW = 0x0040;
}
