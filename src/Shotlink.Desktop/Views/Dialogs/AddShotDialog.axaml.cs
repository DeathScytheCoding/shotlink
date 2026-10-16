using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Views.Dialogs;

public partial class AddShotDialog : Window
{
    private readonly ShotListViewModel? _shotListVm;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public AddShotDialog()
    {
        InitializeComponent();
    }

    public AddShotDialog(ShotListViewModel shotList) : this()
    {
        _shotListVm = shotList;
        CreateBtn.Click += OnCreateClicked;
        CancelBtn.Click += OnCancelClicked;
    }

    private async void OnCreateClicked(object? sender, EventArgs e)
    {
        if (_shotListVm is null) return;

        var name = NameBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            ErrorMessage.IsVisible = true;
            return;
        }

        ErrorMessage.IsVisible = false;
        var notes = NotesBox.Text?.Trim();
        if (!string.IsNullOrEmpty(notes))
        {
            // Store as-is, not nullified
        }

        var result = await _shotListVm.CreateShotAsync(name, string.IsNullOrWhiteSpace(notes) ? null : notes);
        if (result.Success)
        {
            Close(true);
        }
        else
        {
            ErrorMessage.Text = result.Message;
            ErrorMessage.IsVisible = true;
        }
    }

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        Close(null);
    }
}