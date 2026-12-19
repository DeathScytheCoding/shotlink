using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Generic modal confirmation dialog for destructive actions. Returns <c>true</c> when confirmed.
/// </summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
        CancelButton.Click += (_, _) => Close(false);
        ConfirmButton.Click += (_, _) => Close(true);
    }

    public ConfirmDialog(string title, string message, string confirmLabel) : this()
    {
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;
    }

    /// <summary>Shows the dialog over <paramref name="owner"/> and returns whether the user confirmed.</summary>
    public static async System.Threading.Tasks.Task<bool> ShowAsync(Window owner, string title, string message, string confirmLabel)
        => await new ConfirmDialog(title, message, confirmLabel).ShowDialog<bool>(owner);
}
