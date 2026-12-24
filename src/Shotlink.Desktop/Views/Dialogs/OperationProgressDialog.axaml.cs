using System;
using Avalonia.Controls;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal shown while a save or export runs. Cancelling keeps the dialog open until the operation has
/// stopped and cleaned up, because its files are not settled before then.
/// </summary>
public partial class OperationProgressDialog : Window
{
    private readonly Action _cancel;
    private bool _finished;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public OperationProgressDialog() : this(string.Empty, static () => { })
    {
    }

    public OperationProgressDialog(string title, Action cancel)
    {
        _cancel = cancel;
        InitializeComponent();
        TitleText.Text = title;
        CancelButton.Click += (_, _) => RequestCancel();
        Closing += (_, e) =>
        {
            if (_finished || e.CloseReason != WindowCloseReason.WindowClosing)
                return;
            e.Cancel = true;
            RequestCancel();
        };
    }

    /// <summary>Closes the dialog once the operation has ended.</summary>
    public void Finish()
    {
        _finished = true;
        Close();
    }

    private void RequestCancel()
    {
        if (!CancelButton.IsEnabled)
            return;
        CancelButton.IsEnabled = false;
        TitleText.Text = "Cancelling...";
        _cancel();
    }
}
