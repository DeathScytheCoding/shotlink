using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal shown before opening a project whose store predates this app's migration system (a
/// legacy project). It warns that upgrading makes the file unavailable to older ShotLink versions.
/// Returning <c>true</c> upgrades the store in place (the project stays open); <c>false</c> cancels
/// and reverts to the previous project.
/// </summary>
public partial class OlderProjectWarningModal : Window
{
    public OlderProjectWarningModal()
    {
        InitializeComponent();
        UpgradeButton.Click += OnUpgradeClicked;
        CancelButton.Click += OnCancelClicked;
    }

    private void OnUpgradeClicked(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
