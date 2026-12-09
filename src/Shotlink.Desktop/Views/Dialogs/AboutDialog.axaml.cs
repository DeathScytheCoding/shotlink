using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal About dialog shown from the Help menu. Returns <c>true</c> when the user dismisses it.
/// </summary>
public partial class AboutDialog : Window
{
    public AboutDialog()
    {
        InitializeComponent();

        CloseButton.Click += OnCloseClicked;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        var informational = typeof(AboutDialog).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion;
        // Strip build metadata (the "+commit" suffix) so only the release version is shown.
        var version = informational?.Split('+')[0] ?? typeof(AboutDialog).Assembly.GetName().Version?.ToString(3) ?? "?";
        VersionText.Text = $"Version {version}";
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }
}
