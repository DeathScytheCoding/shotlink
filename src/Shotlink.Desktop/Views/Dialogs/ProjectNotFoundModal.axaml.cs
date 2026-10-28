using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Persistent single-button modal that surfaces an operational failure the user must acknowledge
/// (for example, a project whose file has been moved or deleted, or a duplicate project name).
/// Unlike the transient status bar, it does not auto-clear: it blocks until the user clicks OK, so
/// the message stays visible after the transient status clears.
/// </summary>
public partial class ProjectNotFoundModal : Window
{
    public ProjectNotFoundModal()
    {
        InitializeComponent();
        OkButton.Click += OnOkClicked;
    }

    /// <summary>
    /// Shows the dialog with the supplied message. Returns a task that completes when the user
    /// dismisses it by clicking OK.
    /// </summary>
    /// <param name="message">The user-facing message to display.</param>
    public Task ShowAsync(string message) => ShowAsync(message, "Project Not Found");

    /// <summary>
    /// Shows the dialog with the supplied message and a configurable title. Returns a task that
    /// completes when the user dismisses it by clicking OK.
    /// </summary>
    /// <param name="message">The user-facing message to display.</param>
    /// <param name="title">The dialog title. Defaults to "Project Not Found" but is overridable so
    /// the same modal can surface other operational failures (for example, the duplicate-project
    /// name warning).</param>
    public Task ShowAsync(string message, string title)
    {
        MessageText.Text = message;
        Title = title;
        return ShowDialog(null!);
    }

    private void OnOkClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
