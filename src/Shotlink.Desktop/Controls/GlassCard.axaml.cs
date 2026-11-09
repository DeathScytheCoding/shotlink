using Avalonia.Controls;

namespace Shotlink.Desktop.Controls;

/// <summary>
/// A frosted-glass container with a subtle rim highlight and rounded corners.
/// Consumes the GlassSurface / GlassRimBrush tokens from App.axaml so the panel refracts
/// the window backdrop. Wrap content in the <see cref="UserControl.Content"/> property.
/// </summary>
public partial class GlassCard : UserControl
{
    public GlassCard()
    {
        InitializeComponent();
    }
}
