using Avalonia.Controls;
using Shotlink.Core.Projects.Export;

namespace Shotlink.Desktop.Views.Dialogs;

public partial class ManifestPrivacyDialog : Window
{
    public ManifestPrivacyDialog()
    {
        InitializeComponent();
        SharingButton.Click += (_, _) => Close(ManifestPrivacyMode.Sharing);
        FullButton.Click += (_, _) => Close(ManifestPrivacyMode.Full);
        CancelButton.Click += (_, _) => Close((ManifestPrivacyMode?)null);
    }
}
