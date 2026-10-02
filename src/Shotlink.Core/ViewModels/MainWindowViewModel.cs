using CommunityToolkit.Mvvm.ComponentModel;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// ViewModel for the main application window.
/// Contains no application logic — acts as a binding target for the view.
/// </summary>
public partial class MainWindowViewModel : BaseViewModel
{
    /// <summary>
    /// Gets or sets the window title.
    /// </summary>
    [ObservableProperty]
    private string _title = "ShotLink";

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindowViewModel"/> class.
    /// </summary>
    public MainWindowViewModel()
    {
    }
}
