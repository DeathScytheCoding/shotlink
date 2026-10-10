using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// ViewModel for the main application window.
/// Composes the shot list and folder browser panels.
/// </summary>
public partial class MainWindowViewModel : BaseViewModel
{
    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly IFileScannerService _scanner;

    /// <summary>
    /// Gets or sets the window title.
    /// </summary>
    [ObservableProperty]
    private string _title = "ShotLink";

    /// <summary>
    /// Gets the shot list panel view model.
    /// </summary>
    public ShotListViewModel ShotList { get; }

    /// <summary>
    /// Gets the folder browser panel view model.
    /// </summary>
    public FolderBrowserViewModel FolderBrowser { get; }

    /// <summary>
    /// Gets or sets the global status bar message.
    /// </summary>
    [ObservableProperty]
    private string _statusBarMessage = "Ready";

    /// <summary>
    /// Initializes a new instance of the <see cref="MainWindowViewModel"/> class.
    /// </summary>
    public MainWindowViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        IFileScannerService scanner,
        ILogger<ShotListViewModel> shotListLogger,
        ILogger<FolderBrowserViewModel> folderBrowserLogger)
    {
        _dbOptions = dbOptions;
        _scanner = scanner;
        ShotList = new ShotListViewModel(dbOptions, shotListLogger);
        FolderBrowser = new FolderBrowserViewModel(scanner, folderBrowserLogger);
    }

    /// <summary>
    /// Called after the window is shown to load initial data.
    /// </summary>
    public async Task InitializeAsync()
    {
        await ShotList.LoadShotsAsync();
    }
}
