using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal dialog for creating a new project: the user enters a project name and chooses where the
/// <c>.shotlink</c> file will live. The dialog only collects the name and target location; the
/// project itself is created by the Desktop project dialog service so that the save location and
/// project lifecycle stay consistent. Returns the absolute <c>.shotlink</c> destination path, or
/// <c>null</c> when cancelled.
/// </summary>
public partial class NewProjectDialog : Window
{
    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public NewProjectDialog()
    {
        InitializeComponent();
        NameBox.Focus();
        NameBox.TextChanged += OnTextChanged;
        BrowseBtn.Click += OnBrowseClicked;
        CreateBtn.Click += OnCreateClicked;
        CancelBtn.Click += OnCancelClicked;
        RefreshDefaultLocation();
        RefreshCreateButtonState();
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshCreateButtonState();
        ErrorMessage.IsVisible = false;
    }

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        await ShowFolderPickerAsync();
    }

    private void OnCreateClicked(object? sender, RoutedEventArgs e)
    {
        var name = NameBox.Text?.Trim() ?? string.Empty;
        var location = LocationBox.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            ErrorMessage.Text = "Project name is required.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            ErrorMessage.Text = "Choose a location for the new project.";
            ErrorMessage.IsVisible = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(Sanitize(name)))
        {
            ErrorMessage.Text = "Enter a project name that contains at least one letter or number.";
            ErrorMessage.IsVisible = true;
            return;
        }

        // Build a <c>.shotlink</c> destination. Deriving the name from the dialog keeps
        // <see cref="Shotlink.Core.Projects.ProjectService.CreateAsync"/> in control of the naming rule.
        var path = Path.GetFullPath(Path.Combine(location, Sanitize(name)));
        Close(path);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private async Task ShowFolderPickerAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
            return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { AllowMultiple = false, Title = "Choose Project Location" });

        if (folders is { Count: > 0 })
        {
            var path = NormalizePath(folders[0].Path.LocalPath);
            LocationBox.Text = path;
            RefreshCreateButtonState();
            ErrorMessage.IsVisible = false;
        }
    }

    private static string NormalizePath(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private void RefreshDefaultLocation()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var location = Path.Combine(appData, "Shotlink", "Projects");
        LocationBox.Text = location;
    }

    private void RefreshCreateButtonState()
    {
        CreateBtn.IsEnabled = !string.IsNullOrWhiteSpace(NameBox.Text)
            && !string.IsNullOrWhiteSpace(LocationBox.Text)
            && !string.IsNullOrWhiteSpace(Sanitize(NameBox.Text.Trim()));
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim('.', ' ');
    }
}
