using System;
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
        VersionText.Text = "Version 1.0.0";
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }
}
