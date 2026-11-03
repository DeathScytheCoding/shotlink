using Avalonia.Controls;

namespace Shotlink.Desktop.Views;

/// <summary>
/// The read-only right panel of the Transfer page. Lists the clips linked to the currently selected
/// shot with per-clip metadata resolved from the <see cref="Shotlink.Core.Entities.FileEntry"/> rows.
/// Its DataContext is the <see cref="Shotlink.Core.ViewModels.TransferPaneViewModel"/> owned by the
/// <see cref="Shotlink.Core.ViewModels.MainWindowViewModel"/>.
/// </summary>
public partial class TransferClipsPane : UserControl
{
    /// <inheritdoc/>
    public TransferClipsPane() => InitializeComponent();
}
