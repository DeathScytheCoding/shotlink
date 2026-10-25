using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal shown before opening a project whose store predates this app's migration system (a
/// legacy project). It is advisory only: the user can still open the project or cancel. Returns
/// <c>true</c> when the user chooses to open it, <c>false</c> when they cancel.
/// </summary>
public partial class OlderProjectWarningModal : Window
{
    public OlderProjectWarningModal()
    {
        InitializeComponent();
        OpenAnywayButton.Click += OnOpenAnywayClicked;
        CancelButton.Click += OnCancelClicked;
    }

    private void OnOpenAnywayClicked(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
