using Avalonia.Controls;

namespace Shotlink.Desktop.Controls;

/// <summary>
/// A larger frosted-glass surface for panes and panels. Uses a higher opacity material
/// than <see cref="GlassCard"/> so it reads as a solid panel while still refracting the
/// backdrop. Consume the GlassSurface token from App.axaml. Wrap content in
/// <see cref="ContentControl.Content"/>.
/// </summary>
public partial class GlassPanel : ContentControl
{
    public GlassPanel()
    {
        InitializeComponent();
    }
}
