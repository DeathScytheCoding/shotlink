using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Shotlink.Core.Projects;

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

    /// <summary>Sets the metadata-only estimate displayed before the copy is confirmed.</summary>
    public void SetPlan(ClipExportPlan plan)
    {
        EstimateText.Text = $"About {FormatBytes(plan.EstimatedBytes)} across {plan.LinkedClipCount:N0} linked clip(s). " +
                            "Estimate uses saved file sizes; missing or changed media can make the actual copy smaller or larger.";
        LargeCopyWarning.IsVisible = plan.EstimatedBytes >= 1024L * 1024 * 1024;
    }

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

        if (string.IsNullOrWhiteSpace(WindowsFileName.Sanitize(title)))
        {
            ErrorMessage.Text = "Enter a title that contains at least one letter or number.";
            ErrorMessage.IsVisible = true;
            return;
        }

        Result = (WindowsFileName.Sanitize(title), folder);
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

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:N1} {units[unit]}";
    }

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
            && !string.IsNullOrWhiteSpace(WindowsFileName.Sanitize(TitleBox.Text.Trim()));
    }
}
