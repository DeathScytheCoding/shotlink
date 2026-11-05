using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal dialog for copying linked clips into folders. The user enters a title for the export and
/// chooses a destination folder; the dialog only collects those two values. The actual copy work is
/// performed by the Core <c>Shotlink.Core.Projects.ClipFolderExporter</c> service, which the Desktop
/// layer invokes after the dialog returns. The dialog exposes the chosen <c>(title, folder)</c> pair
/// via <see cref="Result"/>; <c>null</c> when cancelled.
/// </summary>
public partial class CopyToFoldersDialog : Window
{
    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public CopyToFoldersDialog()
    {
        InitializeComponent();
        TitleBox.Focus();
        TitleBox.TextChanged += OnTextChanged;
        LocationBox.TextChanged += OnTextChanged;
        BrowseBtn.Click += OnBrowseClicked;
        CopyBtn.Click += OnCopyClicked;
        CancelBtn.Click += OnCancelClicked;
        RefreshDefaultLocation();
        RefreshCopyButtonState();
    }

    /// <summary>
    /// Gets the chosen export title and destination folder, or <c>null</c> when the dialog was
    /// cancelled before a selection was confirmed.
    /// </summary>
    public (string Title, string Folder)? Result { get; private set; }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshCopyButtonState();
        ErrorMessage.IsVisible = false;
    }

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        await ShowFolderPickerAsync();
    }

    private void OnCopyClicked(object? sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text?.Trim() ?? string.Empty;
        var folder = LocationBox.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(title))
        {
            ErrorMessage.Text = "Enter a title for the export.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(folder))
        {
            ErrorMessage.Text = "Choose a destination folder.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(Sanitize(title)))
        {
            ErrorMessage.Text = "Enter a title that contains at least one letter or number.";
            ErrorMessage.IsVisible = true;
            return;
        }

        Result = (Sanitize(title), folder);
        Close();
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private async Task ShowFolderPickerAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { AllowMultiple = false, Title = "Choose Export Location" });

        if (folders is { Count: > 0 })
        {
            var path = NormalizePath(folders[0].Path.LocalPath);
            LocationBox.Text = path;
            RefreshCopyButtonState();
            ErrorMessage.IsVisible = false;
        }
    }

    private static string NormalizePath(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private void RefreshDefaultLocation()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var location = Path.Combine(appData, "Shotlink", "CopyToFolders");
        LocationBox.Text = location;
    }

    private void RefreshCopyButtonState()
    {
        CopyBtn.IsEnabled = !string.IsNullOrWhiteSpace(TitleBox.Text)
            && !string.IsNullOrWhiteSpace(LocationBox.Text)
            && !string.IsNullOrWhiteSpace(Sanitize(TitleBox.Text.Trim()));
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim('.', ' ');
    }
}
