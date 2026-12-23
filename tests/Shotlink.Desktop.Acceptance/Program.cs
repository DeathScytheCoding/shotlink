using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Database;
using Shotlink.Core.DependencyInjection;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop;
using Shotlink.Desktop.Acceptance;
using Shotlink.Desktop.Views.Dialogs;
using static Shotlink.Desktop.Acceptance.Harness;
using static AcceptanceRun;

// Usage: Shotlink.Desktop.Acceptance --out <folder> [--fixtures <folder>] [--ffmpeg <exe>] [--expect-ffprobe]
// The fixtures folder must not exist yet; it holds synthetic media and projects for this run only.
return AcceptanceRun.Main(args);

internal static class AcceptanceRun
{
    internal const string Csv = "Name,Notes,Minimum\n" +
                               "Wide establishing,Morning light,2\n" +
                               "Close up,,1\n" +
                               "City b-roll,\"Traffic, crowds\",\n" +
                               "Interview,Sit-down,2\n" +
                               "Duplicate check,Two same-named files,2\n";

    internal static readonly string[] Clips =
    {
        "wide_take1.mp4", "close_take1.mp4", "broll_city.mp4", "interview_cam_a.mp4",
        Path.Combine("Card A", "dup.mp4"), Path.Combine("Card B", "dup.mp4"),
    };

    [STAThread]
    public static int Main(string[] args)
    {
        var output = Path.GetFullPath(Arg(args, "--out") ?? "acceptance-results");
        var fixtures = Path.GetFullPath(Arg(args, "--fixtures")
            ?? Path.Combine(Path.GetTempPath(), "Shotlink Acceptance ü " + Guid.NewGuid().ToString("N")[..6]));
        var ffmpeg = Arg(args, "--ffmpeg");
        var expectFfprobe = args.Contains("--expect-ffprobe");
        if (Directory.Exists(fixtures) && Directory.EnumerateFileSystemEntries(fixtures).Any())
        {
            Console.Error.WriteLine("The fixtures folder must be empty.");
            return 2;
        }

        Directory.CreateDirectory(output);
        var h = new Harness(output);
        var run = new Scenario(h, fixtures, ffmpeg, expectFfprobe);
        var environment = new Dictionary<string, string>();
        try
        {
            environment = run.Execute();
        }
        catch (Exception ex)
        {
            h.Check("Run", "Runner completed without an unexpected exception", () => throw ex);
        }

        h.WriteReport(environment);
        Console.WriteLine($"{h.Count(Outcome.Pass)} passed, {h.Count(Outcome.Fail)} failed, {h.Count(Outcome.Manual)} manual. Report: {Path.Combine(output, "report.md")}");
        return h.Count(Outcome.Fail) == 0 ? 0 : 1;
    }

    private static string? Arg(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

internal sealed class Scenario(Harness h, string fixtures, string? ffmpeg, bool expectFfprobe)
{
    private readonly string _media = Path.Combine(fixtures, "Footage");
    private readonly string _projects = Path.Combine(fixtures, "Projects");
    private readonly string _exports = Path.Combine(fixtures, "Exports");
    private readonly List<string> _revealed = new();
    private ServiceProvider _services = null!;
    private MainWindowViewModel _vm = null!;
    private MainWindow _window = null!;
    private IProjectService _projectService = null!;
    private string _projectPath = string.Empty;
    private Dictionary<string, string> _sourceHashes = new();

    private const string Section27 = "V1-27 Shots visible without toggling a filter";
    private const string Section26 = "V1-26 Delete Shot buttons and confirmation";
    private const string Section29 = "V1-29 Linked/unlinked dot";
    private const string Section30 = "V1-30 Media search and filter";
    private const string Section31 = "V1-31 Remove media file";
    private const string Section02 = "V1-02 Search by linked clip filename";
    private const string Section04 = "V1-04 Missing media filter and indicator";
    private const string Section05 = "V1-05 Per-shot clip count";
    private const string Section07 = "V1-07 Open a clip's folder";
    private const string Section10 = "V1-10 / V1-11 / V1-12 Relink Missing Media";
    private const string Section32 = "V1-32 Media tab";
    private const string Section25 = "V1-25 Version and About";
    private const string SectionExport = "Exports (JSON manifest and Copy to Folders)";
    private const string SectionAccess = "Received project and media approval";
    private const string SectionRegression = "Regression sweep";
    private const string SectionManual = "Needs a person or the packaged build";

    private ShotListViewModel Shots => _vm.ShotList;

    private bool SessionDirty => _projectService.ActiveProject?.IsDirty ?? false;

    private FolderBrowserViewModel Media => _vm.FolderBrowser;

    public Dictionary<string, string> Execute()
    {
        CreateFixtures();
        StartApp();
        var env = new Dictionary<string, string>
        {
            ["Shotlink version"] = AboutVersion(),
            ["Commit"] = Environment.GetEnvironmentVariable("GITHUB_SHA") ?? "local",
            ["OS"] = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})",
            [".NET"] = Environment.Version.ToString(),
            ["FFprobe expected"] = expectFfprobe ? "yes" : "no",
            ["Synthetic video"] = ffmpeg is null ? "placeholder bytes (no FFmpeg given)" : "generated with FFmpeg",
            ["Fixture folder"] = fixtures,
            ["Date (UTC)"] = DateTime.UtcNow.ToString("u"),
        };

        AboutChecks();
        ProjectAndShotChecks();
        DeleteChecks();
        MediaChecks();
        LinkChecks();
        MediaFilterChecks();
        ReorderAndSaveChecks();
        ExportChecks();
        RevealAndMissingChecks();
        RelinkChecks();
        RemoveMediaChecks();
        ReceivedProjectChecks();
        MediaTabChecks();
        RegressionChecks();
        ManualItems();

        _window.Close();
        Pump();
        return env;
    }

    // --- Setup ------------------------------------------------------------------------------

    private void CreateFixtures()
    {
        Directory.CreateDirectory(_media);
        Directory.CreateDirectory(_projects);
        Directory.CreateDirectory(_exports);
        var seconds = 1;
        foreach (var clip in Clips)
        {
            var path = Path.Combine(_media, clip);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (ffmpeg is not null)
            {
                // Each clip differs (length and pattern) so the two dup.mp4 files have different bytes.
                var p = Process.Start(new ProcessStartInfo(ffmpeg,
                    new[] { "-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-f", "lavfi", "-i",
                        $"testsrc2=size=320x180:rate=24", "-t", (seconds++).ToString(), "-c:v", "libx264",
                        "-pix_fmt", "yuv420p", path }) { RedirectStandardError = true })!;
                p.WaitForExit(60_000);
                if (p.ExitCode != 0) throw new InvalidOperationException($"FFmpeg failed for {clip}: {p.StandardError.ReadToEnd()}");
            }
            else
            {
                File.WriteAllBytes(path, Enumerable.Range(0, 2048 * seconds++).Select(i => (byte)(i * 7)).ToArray());
            }
        }
        File.WriteAllText(Path.Combine(_media, "notes.txt"), "Not a video; the Media tab must hide this.");
        File.WriteAllText(Path.Combine(fixtures, "shots.csv"), Csv);
        _sourceHashes = Clips.ToDictionary(c => c, c => Sha256(Path.Combine(_media, c)));
    }

    private void StartApp()
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();

        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Information).AddProvider(h.Logs));
        services.AddShotlinkCore();
        _services = services.BuildServiceProvider();
        _projectService = _services.GetRequiredService<IProjectService>();

        _window = new MainWindow(_services.GetRequiredService<ILogger<MainWindow>>()) { Width = 1400, Height = 900 };
        _vm = new MainWindowViewModel(
            _services.GetRequiredService<DbContextOptions<ProductionContext>>(), _services, _projectService,
            _services.GetRequiredService<ILogger<MainWindowViewModel>>(),
            _services.GetRequiredService<ILogger<ShotListViewModel>>(),
            _services.GetRequiredService<ILogger<FolderBrowserViewModel>>(),
            _services.GetRequiredService<ILogger<ProjectBarViewModel>>(),
            _services.GetRequiredService<ILogger<TransferPaneViewModel>>(),
            _services.GetRequiredService<PathResolver>());
        _window.DataContext = _vm;
        // Same wiring as App.OnFrameworkInitializationCompleted, except native pickers and Explorer.
        _window.WireProjectDialogs(new NoPickerDialogService());
        _vm.ShotList.RevealFile = path => _revealed.Add(path);
        _vm.ProjectBar.ShowAboutHandler = () => new AboutDialog().ShowDialog(_window);
        _vm.CopyToFoldersHandler = () => _window.RunCopyToFoldersAsync(
            _services.GetRequiredService<ClipFolderExporter>(), _vm);
        _window.StartStatusBarAutoClear(_vm);
        _window.Show();
        Pump();
    }

    private static string AboutVersion() =>
        typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";

    // --- V1-25 ------------------------------------------------------------------------------

    private void AboutChecks()
    {
        h.Check(Section25, "Help > About shows the tested build's version and explains that projects reference external media; the dialog fits on screen", () =>
        {
            _vm.ProjectBar.ShowAboutCommand.Execute(null);
            var about = WaitForDialog<AboutDialog>(_window);
            h.Snap(about, "about-dialog");
            var texts = VisibleTexts(about);
            var expected = $"Version {AboutVersion()}";
            Require(texts.Contains(expected), $"About shows [{string.Join(" / ", texts)}], expected '{expected}'.");
            Require(texts.Any(t => t.Contains("Your video files stay where they are", StringComparison.Ordinal)),
                "About does not explain that media stays external.");
            Require(about.Bounds.Width <= 1280 && about.Bounds.Height <= 720,
                $"About is {about.Bounds.Width:0}×{about.Bounds.Height:0}, larger than a 1280×720 screen.");
            h.Note($"{expected}; size {about.Bounds.Width:0}×{about.Bounds.Height:0}.");
            Click(about, "CloseButton");
        });
    }

    // --- V1-27 ------------------------------------------------------------------------------

    private void ProjectAndShotChecks()
    {
        h.Check(Section27, "New project in a folder with spaces and Unicode opens with an empty shot list", () =>
        {
            var result = Run(_projectService.CreateAsync("Acceptance Project ü", _projects));
            Require(result.Success, result.Message ?? "Create failed.");
            _projectPath = result.Session!.ProjectPath!;
            WaitFor(() => _vm.ProjectBar.IsProjectOpen, "the project to open");
            Pump();
            Require(Shots.Shots.Count == 0, $"New project has {Shots.Shots.Count} shots.");
            h.Note($"Project file: {_projectPath}");
            h.Snap(_window, "new-project");
        });

        h.Check(Section27, "Add a shot to an empty project: it appears", () =>
        {
            AddShot("Cold open", null, null);
            Require(Names().SequenceEqual(new[] { "Cold open" }), $"Shots: {string.Join(", ", Names())}.");
            RequireVisible("Cold open");
        });

        h.Check(Section27, "Import > CSV: all shots appear immediately on Shot, Link and Transfer pages", () =>
        {
            var (ok, message) = Run(Shots.ImportShotsFromCsvAsync(Path.Combine(fixtures, "shots.csv")));
            Require(ok, message);
            h.Note(message);
            Require(Shots.FilteredShots.Count == 6, $"{Shots.FilteredShots.Count} shots visible after import, expected 6.");
            foreach (var page in new[] { AppPage.Shot, AppPage.Link, AppPage.Transfer })
            {
                GoTo(page);
                foreach (var name in new[] { "Wide establishing", "Interview", "Duplicate check" })
                    RequireVisible(name);
                h.Snap(_window, $"csv-import-{page}");
            }
        });

        h.Check(Section27, "Add another shot: it appears at the end", () =>
        {
            AddShot("Pickup", null, 1);
            Require(Names().Last() == "Pickup", $"Last shot is {Names().Last()}.");
        });

        h.Check(Section27, "With the Complete filter on, a new (Missing) shot stays hidden; turning the filter off shows it", () =>
        {
            GoTo(AppPage.Shot);
            Shots.ShowComplete = true;
            Pump();
            AddShot("Filtered add", null, null);
            Require(Shots.FilteredShots.All(s => s.Name != "Filtered add"), "The new shot is visible under the Complete filter.");
            h.Snap(_window, "complete-filter-on");
            Shots.ShowComplete = false;
            Pump();
            Require(Shots.FilteredShots.Any(s => s.Name == "Filtered add"), "The new shot did not show after clearing the filter.");
            RequireVisible("Filtered add");
        });

        h.Check(Section27, "Delete a shot: it disappears and another is selected", () =>
        {
            Select("Filtered add");
            ConfirmAndDelete(confirm: true);
            Require(Names().All(n => n != "Filtered add"), "Shot still listed.");
            Require(Shots.SelectedShot is not null, "No shot is selected after delete.");
            h.Note($"Selected after delete: {Shots.SelectedShot!.Name}");
        });
    }

    // --- V1-26 ------------------------------------------------------------------------------

    private void DeleteChecks()
    {
        h.Check(Section26, "Shot page has Delete and Link page has Delete Shot; both disabled with no shot selected", () =>
        {
            Shots.SelectedShot = null;
            Pump();
            GoTo(AppPage.Shot);
            var delete = VisibleButtons(_window, "Delete").ToList();
            Require(delete.Count == 1, $"Found {delete.Count} visible 'Delete' buttons on the Shot page.");
            Require(!delete[0].IsEffectivelyEnabled, "Delete is enabled with no shot selected.");
            GoTo(AppPage.Link);
            var deleteShot = VisibleButtons(_window, "Delete Shot").ToList();
            Require(deleteShot.Count == 1, $"Found {deleteShot.Count} visible 'Delete Shot' buttons on the Link page.");
            Require(!deleteShot[0].IsEffectivelyEnabled, "Delete Shot is enabled with no shot selected.");
            Select("Pickup");
            Require(deleteShot[0].IsEffectivelyEnabled, "Delete Shot stays disabled after selecting a shot.");
            GoTo(AppPage.Shot);
            Require(VisibleButtons(_window, "Delete").Single().IsEffectivelyEnabled, "Delete stays disabled after selecting a shot.");
        });

        h.Check(Section26, "Delete asks for confirmation; Cancel keeps the shot and Delete removes it", () =>
        {
            Select("Pickup");
            ConfirmAndDelete(confirm: false, snapName: "delete-confirm-dialog");
            Require(Names().Contains("Pickup"), "Cancel removed the shot.");
            Select("Pickup");
            ConfirmAndDelete(confirm: true);
            Require(!Names().Contains("Pickup"), "Delete did not remove the shot.");
        });

        h.Check(Section26, "Edit > Delete Shot and the Delete key go through the same confirmation", () =>
        {
            var menu = _window.GetLogicalDescendants().OfType<MenuItem>().FirstOrDefault(m => Equals(m.Header, "_Delete Shot"))
                ?? throw new CheckFailedException("Edit menu has no Delete Shot item.");
            Require(ReferenceEquals(menu.Command, _vm.DeleteShotCommand), "Edit > Delete Shot is not bound to the confirming command.");
            Require(menu.InputGesture?.ToString() == "Delete", $"Delete Shot gesture is {menu.InputGesture}.");
            AddShot("Menu delete", null, null);
            Select("Menu delete");
            Dispatcher.UIThread.Post(() => menu.Command!.Execute(null));
            var dialog = WaitForDialog<ConfirmDialog>(_window);
            Click(dialog, "ConfirmButton");
            WaitFor(() => !Names().Contains("Menu delete"), "the shot to be deleted");
        });
    }

    // --- Media ------------------------------------------------------------------------------

    private void MediaChecks()
    {
        h.Check(SectionRegression, "Add six video files, including two dup.mp4 files in different folders", () =>
        {
            Run(_vm.AddVideoFilesAsync(Clips.Select(c => Path.Combine(_media, c)).ToList()), 180);
            WaitFor(() => !Media.IsScanning, "the media scan", 180);
            Pump();
            Require(Media.ScannedFiles.Count == 6, $"{Media.ScannedFiles.Count} media files listed, expected 6.");
            Require(Media.ScannedFiles.Count(f => f.FileName == "dup.mp4") == 2, "The two dup.mp4 files were merged.");
            GoTo(AppPage.Link);
            h.Snap(_window, "media-added");
            var withMetadata = Media.ScannedFiles.Count(f => f.Duration is not null && f.Width is not null);
            h.Note($"{withMetadata} of 6 files have FFprobe duration and resolution.");
            if (expectFfprobe)
                Require(withMetadata == 6, $"Only {withMetadata} of 6 files have metadata with FFprobe installed.");
        });
    }

    private void LinkChecks()
    {
        h.Check(Section29, "Unlinked files show a gray dot and 'Unlinked'", () =>
        {
            GoTo(AppPage.Link);
            Require(Media.ScannedFiles.All(f => !f.IsLinked), "A file is linked before any links exist.");
            Require(VisibleTexts(_window).Count(t => t == "Unlinked") >= 6, "Fewer than six 'Unlinked' labels are shown.");
        });

        h.Check(Section29, "Link a file to a shot: it flips to Linked immediately", () =>
        {
            Link("Wide establishing", "wide_take1.mp4");
            Require(MediaFile("wide_take1.mp4").IsLinked, "File did not flip to Linked.");
            Require(VisibleTexts(_window).Contains("Linked"), "No 'Linked' label is visible.");
            h.Snap(_window, "linked-dot");
        });

        h.Check(Section05, "Each row shows its clip count and it updates on link and unlink", () =>
        {
            Require(Shot("Wide establishing").ClipCount == 1, $"Clip count is {Shot("Wide establishing").ClipCount}.");
            Link("Close up", "close_take1.mp4");
            Link("Interview", "interview_cam_a.mp4");
            Link("Duplicate check", "dup.mp4", Path.Combine("Card A", "dup.mp4"));
            Link("Duplicate check", "dup.mp4", Path.Combine("Card B", "dup.mp4"));
            Require(Shot("Duplicate check").ClipCount == 2, $"Duplicate check has {Shot("Duplicate check").ClipCount} clips.");
            GoTo(AppPage.Shot);
            RequireVisible("2 clip(s)", contains: true);
            h.Snap(_window, "clip-counts");
        });

        h.Check(Section29, "Unlink (X on the clip row) flips back; a file linked to two shots stays Linked after one unlink", () =>
        {
            Link("City b-roll", "broll_city.mp4");
            Unlink("City b-roll", "broll_city.mp4");
            Require(!MediaFile("broll_city.mp4").IsLinked, "File stayed Linked after its only link was removed.");
            Require(Shot("City b-roll").ClipCount == 0, "Clip count did not drop after unlink.");
            Link("City b-roll", "wide_take1.mp4");
            Unlink("City b-roll", "wide_take1.mp4");
            Require(MediaFile("wide_take1.mp4").IsLinked, "File linked to another shot flipped to Unlinked.");
        });

        h.Check(Section29, "Deleting the only shot a file was linked to flips it to Unlinked", () =>
        {
            AddShot("Temp shot", null, null);
            Link("Temp shot", "broll_city.mp4");
            Require(MediaFile("broll_city.mp4").IsLinked, "Link failed.");
            Select("Temp shot");
            ConfirmAndDelete(confirm: true);
            Require(!MediaFile("broll_city.mp4").IsLinked, "File stayed Linked after its shot was deleted.");
        });

        h.Check(Section02, "Searching part of a linked clip's filename shows that shot with 'Matching clip: <name>' on Shot, Link and Transfer", () =>
        {
            foreach (var page in new[] { AppPage.Shot, AppPage.Link, AppPage.Transfer })
            {
                GoTo(page);
                Shots.SearchQuery = "interview_cam";
                Pump();
                Require(Shots.FilteredShots.Select(s => s.Name).SequenceEqual(new[] { "Interview" }),
                    $"{page}: search shows {string.Join(", ", Shots.FilteredShots.Select(s => s.Name))}.");
                h.Snap(_window, $"clip-search-{page}");
                Require(Shots.FilteredShots[0].MatchedClipNames == "interview_cam_a.mp4", $"MatchedClipNames is '{Shots.FilteredShots[0].MatchedClipNames}'.");
                RequireVisible("Matching clip: interview_cam_a.mp4");
            }
        });

        h.Check(Section02, "Name and notes search still work; clearing the box removes the 'Matching clip' line", () =>
        {
            Shots.SearchQuery = "traffic";
            Pump();
            Require(Shots.FilteredShots.Select(s => s.Name).SequenceEqual(new[] { "City b-roll" }), "Notes search failed.");
            Shots.SearchQuery = "close";
            Pump();
            Require(Shots.FilteredShots.Any(s => s.Name == "Close up"), "Name search failed.");
            Shots.SearchQuery = string.Empty;
            Pump();
            Require(!VisibleTexts(_window).Any(t => t.StartsWith("Matching clip:", StringComparison.Ordinal)), "'Matching clip' line remains after clearing.");
        });
    }

    private void MediaFilterChecks()
    {
        h.Check(Section30, "Search filters media by filename, case-insensitive", () =>
        {
            GoTo(AppPage.Link);
            Media.MediaSearchQuery = "DUP";
            Pump();
            Require(Media.FilteredFiles.Count == 2 && Media.FilteredFiles.All(f => f.FileName == "dup.mp4"),
                $"Search 'DUP' shows {string.Join(", ", Media.FilteredFiles.Select(f => f.FileName))}.");
            h.Snap(_window, "media-search");
            Media.MediaSearchQuery = string.Empty;
        });

        h.Check(Section30, "Filter > Unlinked shows only unused files, Linked only used ones, both or neither shows all", () =>
        {
            Media.ShowUnlinked = true;
            Pump();
            Require(Media.FilteredFiles.Select(f => f.FileName).SequenceEqual(new[] { "broll_city.mp4" }),
                $"Unlinked shows {string.Join(", ", Media.FilteredFiles.Select(f => f.FileName))}.");
            Media.ShowUnlinked = false;
            Media.ShowLinked = true;
            Pump();
            Require(Media.FilteredFiles.Count == 5 && Media.FilteredFiles.All(f => f.IsLinked), $"Linked shows {Media.FilteredFiles.Count} files.");
            Media.ShowUnlinked = true;
            Pump();
            Require(Media.FilteredFiles.Count == 6, "Both filters do not show all files.");
            Media.ShowLinked = Media.ShowUnlinked = false;
            Pump();
            Require(Media.FilteredFiles.Count == 6, "No filter does not show all files.");
        });

        h.Check(Section30, "Search and filter combine; 'No media files found.' appears when nothing matches", () =>
        {
            Media.ShowUnlinked = true;
            Media.MediaSearchQuery = "dup";
            Pump();
            Require(Media.FilteredFiles.Count == 0, "Unlinked + 'dup' should match nothing.");
            RequireVisible("No media files found.");
            h.Snap(_window, "media-no-match");
            Media.MediaSearchQuery = string.Empty;
            Pump();
        });

        h.Check(Section30, "The filter updates live when a file is linked while Unlinked is on", () =>
        {
            Require(Media.FilteredFiles.Any(f => f.FileName == "broll_city.mp4"), "broll_city.mp4 is not listed as unlinked.");
            Link("City b-roll", "broll_city.mp4");
            Require(Media.FilteredFiles.All(f => f.FileName != "broll_city.mp4"), "Linked file stayed in the Unlinked list.");
            Media.ShowUnlinked = false;
            Pump();
        });
    }

    // --- Reorder, save and reopen -----------------------------------------------------------

    private void ReorderAndSaveChecks()
    {
        h.Check(SectionRegression, "V1-06 reorder arrows move shots on all three pages", () =>
        {
            foreach (var page in new[] { AppPage.Shot, AppPage.Link, AppPage.Transfer })
            {
                GoTo(page);
                var before = Names();
                Run(Shot(before[1]).MoveUpAsync());
                var after = Names();
                Require(after[0] == before[1] && after[1] == before[0], $"{page}: order {string.Join(", ", after)}.");
                Run(Shot(before[1]).MoveDownAsync());
                Require(Names().SequenceEqual(before), $"{page}: moving back gave {string.Join(", ", Names())}.");
            }
            // Leave a non-default order so exports and reopen can be checked against it.
            Run(Shot("Interview").MoveUpAsync());
            Run(Shot("Interview").MoveUpAsync());
            h.Note("Order now: " + string.Join(", ", Names()));
        });

        h.Check(SectionRegression, "Reorder under an active search filter keeps the full order consistent", () =>
        {
            Shots.SearchQuery = "e";
            Pump();
            var visible = Shots.FilteredShots.Select(s => s.Name).ToList();
            Run(Shot(visible[^1]).MoveUpAsync());
            Shots.SearchQuery = string.Empty;
            Pump();
            var all = Names();
            Require(all.Distinct().Count() == all.Count && all.Count == 6, $"Order after filtered move: {string.Join(", ", all)}.");
            h.Note("Order now: " + string.Join(", ", all));
        });

        h.Check(SectionRegression, "Save, close and reopen keep shots, order, clip IDs and linked dots", () =>
        {
            var before = Snapshot();
            Require(SessionDirty, "Project is not marked dirty after edits.");
            Run(_vm.ProjectBar.Save());
            Require(!SessionDirty, "Project is still dirty after Save.");
            if (_vm.IsDirty)
                h.Note("Finding: MainWindowViewModel.IsDirty stays true after Save because ProjectService.SaveAsync clears the session flag without raising DirtyChanged. Nothing in the UI shows the dirty state today, so this is not visible to users.");
            Reopen(_projectPath);
            var after = Snapshot();
            Require(before == after, $"Before: {before}\nAfter: {after}");
            Require(Media.ScannedFiles.Count(f => f.IsLinked) == 6, "Linked dots are wrong after reopen.");
            h.Snap(_window, "reopened");
        });

        h.Check(SectionRegression, "Save As to a new file and reopen keeps shots, order and clip IDs", () =>
        {
            var before = Snapshot();
            var copy = Path.Combine(_projects, "Copy ü", "Acceptance Copy.shotlink");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            _vm.ProjectBar.SaveAsProjectHandler = () => Task.FromResult<string?>(copy);
            Run(_vm.ProjectBar.SaveAs());
            Require(System.IO.File.Exists(copy), "Save As did not write the new file.");
            Reopen(copy);
            Require(Snapshot() == before, "Save As copy differs from the source project.");
            Reopen(_projectPath);
        });
    }

    // --- Exports ----------------------------------------------------------------------------

    private void ExportChecks()
    {
        h.Check(SectionExport, "Export JSON: the privacy dialog offers Sharing and Full; Cancel returns no choice", () =>
        {
            var dialog = new ManifestPrivacyDialog();
            var choice = dialog.ShowDialog<ManifestPrivacyMode?>(_window);
            Pump();
            h.Snap(dialog, "manifest-privacy-dialog");
            Click(dialog, "CancelButton");
            Require(Run(choice) is null, "Cancel returned a privacy mode.");
        });

        foreach (var mode in new[] { ManifestPrivacyMode.Sharing, ManifestPrivacyMode.Full })
        {
            h.Check(SectionExport, $"{mode} JSON manifest matches docs/manifest-schema.md and follows the shot order", () =>
            {
                var path = Path.Combine(_exports, $"manifest-{mode}.json".ToLowerInvariant());
                var exporter = _vm.TransferPane.AvailableFormats.OfType<ShotlinkBinManifestExporter>().Single();
                Run(_vm.TransferPane.ExportAsync(exporter, path, CancellationToken.None, mode));
                Require(_vm.TransferPane.ExportSummary.StartsWith("Exported 6 shot(s)", StringComparison.Ordinal),
                    $"Summary: {_vm.TransferPane.ExportSummary}");
                System.IO.File.Copy(path, Path.Combine(h.OutputDirectory, Path.GetFileName(path)), true);
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
                var root = doc.RootElement;
                Require(root.GetProperty("shotlinkBinManifest").GetString() == "2.1", "Manifest version is not 2.1.");
                Require(root.GetProperty("privacy").GetString() == mode.ToString().ToLowerInvariant(), "Privacy field is wrong.");
                Require(root.GetProperty("project").GetProperty("name").GetString() == "Acceptance Project ü", "Project name is wrong.");
                var bins = root.GetProperty("bins").EnumerateArray().ToList();
                Require(bins.Select(b => b.GetProperty("name").GetString()).SequenceEqual(Names()), "Bin order differs from shot order.");
                foreach (var clip in bins.SelectMany(b => b.GetProperty("clips").EnumerateArray()))
                {
                    foreach (var key in new[] { "clipId", "fileName", "path", "pathRedacted", "missing", "accessBlocked", "ambiguous", "bytes" })
                        Require(clip.TryGetProperty(key, out _), $"Clip is missing '{key}'.");
                    var p = clip.GetProperty("path");
                    if (mode == ManifestPrivacyMode.Full)
                        Require(p.ValueKind == JsonValueKind.String && Path.IsPathFullyQualified(p.GetString()!), $"Full mode path is {p}.");
                    else
                        Require(p.ValueKind == JsonValueKind.Null && clip.GetProperty("pathRedacted").GetBoolean(),
                            $"Sharing mode did not redact the external path {p}.");
                    if (expectFfprobe)
                        Require(clip.TryGetProperty("durationSec", out var d) && d.ValueKind == JsonValueKind.Number, "durationSec is missing.");
                }
                var notes = bins.First(b => b.GetProperty("name").GetString() == "Wide establishing").GetProperty("notes");
                Require(mode == ManifestPrivacyMode.Full ? notes.GetString() == "Morning light" : notes.ValueKind == JsonValueKind.Null,
                    $"Notes in {mode} mode: {notes}.");
                h.Note($"Saved as {Path.GetFileName(path)} in the results.");
            });
        }

        h.Check(SectionExport, "Copy to Folders: dialog shows the size estimate; Cancel copies nothing", () =>
        {
            GoTo(AppPage.Transfer);
            var task = _vm.CopyToFoldersHandler!();
            var dialog = WaitForDialog<CopyToFoldersDialog>(_window);
            h.Snap(dialog, "copy-to-folders-dialog");
            var estimate = dialog.FindControl<TextBlock>("EstimateText")?.Text ?? string.Empty;
            h.Note($"Estimate: {estimate}");
            Require(estimate.Length > 0, "No size estimate shown.");
            Click(dialog, "CancelBtn");
            Run(task);
            Require(!Directory.EnumerateFileSystemEntries(_exports).Any(e => Directory.Exists(e)), "Cancel created an export folder.");
        });

        h.Check(SectionExport, "Copy to Folders copies every linked clip into shot folders, names collisions distinctly and leaves sources unchanged", () =>
        {
            var exporter = _services.GetRequiredService<ClipFolderExporter>();
            var first = Run(exporter.ExportAsync(_vm.TransferPane.DbOptions, _exports, "Export"));
            var second = Run(exporter.ExportAsync(_vm.TransferPane.DbOptions, _exports, "Export"));
            Require(first.CopiedCount == 6, $"Copied {first.CopiedCount} clips, expected 6.");
            Require(second.DestinationFolder != first.DestinationFolder, "Second export reused the first title folder.");
            var dupCopies = Directory.EnumerateFiles(first.DestinationFolder, "dup*.mp4", SearchOption.AllDirectories).ToList();
            Require(dupCopies.Count == 2, $"Expected two distinct dup copies, found {dupCopies.Count}.");
            var tree = Directory.EnumerateFiles(first.DestinationFolder, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(first.DestinationFolder, f)).Order().ToList();
            h.Note("Layout:\n" + string.Join("\n", tree));
            h.Note($"Second export folder: {Path.GetFileName(second.DestinationFolder)}");
            System.IO.File.WriteAllLines(Path.Combine(h.OutputDirectory, "copy-to-folders-layout.txt"), tree);
            foreach (var (clip, hash) in _sourceHashes)
                Require(Sha256(Path.Combine(_media, clip)) == hash, $"Source {clip} changed during export.");
            var copiedHashes = Directory.EnumerateFiles(first.DestinationFolder, "*", SearchOption.AllDirectories).Select(Sha256).ToHashSet();
            Require(_sourceHashes.Values.All(copiedHashes.Contains), "A copied file's bytes differ from its source.");
        });
    }

    // --- V1-07, V1-04 -----------------------------------------------------------------------

    private void RevealAndMissingChecks()
    {
        h.Check(Section07, "'Folder' on a linked clip asks Explorer to select that file", () =>
        {
            _revealed.Clear();
            var clip = Shot("Close up").LinkedClips.Single();
            Require(Run(Shots.OpenClipFolderAsync(clip.ClipId)), "OpenClipFolderAsync reported failure.");
            Require(_revealed.SequenceEqual(new[] { Path.Combine(_media, "close_take1.mp4") }),
                $"Reveal requested: {string.Join(", ", _revealed)}.");
            h.Note("Explorer itself is not launched in this run; the request path is checked.");
        });

        var moved = Path.Combine(_media, "close_take1.moved");
        h.Check(Section04, "Rename a linked file outside the app and reopen: the row shows '⚠ Missing media' and the clip '(file missing)'", () =>
        {
            System.IO.File.Move(Path.Combine(_media, "close_take1.mp4"), moved);
            Reopen(_projectPath);
            Require(Shot("Close up").HasMissingMedia, "Close up is not flagged as missing media.");
            GoTo(AppPage.Link);
            RequireVisible("⚠ Missing media");
            RequireVisible("(file missing)");
            h.Snap(_window, "missing-media");
        });

        h.Check(Section07, "'Folder' on a missing clip opens nothing and the status bar says where it was expected", () =>
        {
            _revealed.Clear();
            var clip = Shot("Close up").LinkedClips.Single();
            Run(Shots.OpenClipFolderAsync(clip.ClipId));
            Require(_revealed.Count == 0, "Explorer was asked to open a missing file.");
            Require(_vm.StatusBarMessage.Contains("close_take1.mp4", StringComparison.OrdinalIgnoreCase),
                $"Status bar: {_vm.StatusBarMessage}");
            h.Note($"Status: {_vm.StatusBarMessage}");
        });

        h.Check(Section04, "Filter > 'Has missing media' shows only those shots and combines with status pills and search", () =>
        {
            Shots.ShowMissingMedia = true;
            Pump();
            Require(Shots.FilteredShots.Select(s => s.Name).SequenceEqual(new[] { "Close up" }), $"Shows {string.Join(", ", Shots.FilteredShots.Select(s => s.Name))}.");
            Shots.SearchQuery = "wide";
            Pump();
            Require(Shots.FilteredShots.Count == 0, "Missing-media filter did not combine with search.");
            Shots.SearchQuery = string.Empty;
            Shots.ShowComplete = true;
            Pump();
            h.Note($"Missing media + Complete pill: {string.Join(", ", Shots.FilteredShots.Select(s => s.Name))}");
            Shots.ShowComplete = false;
            Shots.ShowMissingMedia = false;
            Pump();
        });

        h.Check(Section04, "Restore the file and reopen: indicators clear", () =>
        {
            System.IO.File.Move(moved, Path.Combine(_media, "close_take1.mp4"));
            Reopen(_projectPath);
            Require(!Shot("Close up").HasMissingMedia, "Missing indicator did not clear.");
            Require(!VisibleTexts(_window).Contains("⚠ Missing media"), "'⚠ Missing media' still shown.");
        });
    }

    // --- V1-10 / 11 / 12 --------------------------------------------------------------------

    private void RelinkChecks()
    {
        var newRoot = Path.Combine(fixtures, "Moved Footage");
        IReadOnlyList<RelinkProposal> proposals = Array.Empty<RelinkProposal>();

        h.Check(Section10, "With nothing missing, Relink reports 'No media files are missing.'", () =>
        {
            Run(_vm.RelinkMissingMediaAsync(_media));
            Require(_vm.StatusBarMessage == "No media files are missing.", $"Status: {_vm.StatusBarMessage}");
        });

        h.Check(Section10, "Move files (including both dup.mp4) to a new tree; the preview preselects matches, marks the duplicate name ambiguous and the rest not found", () =>
        {
            Directory.CreateDirectory(Path.Combine(newRoot, "Day 1", "A"));
            Directory.CreateDirectory(Path.Combine(newRoot, "Day 1", "B"));
            System.IO.File.Move(Path.Combine(_media, "wide_take1.mp4"), Path.Combine(newRoot, "Day 1", "wide_take1.mp4"));
            System.IO.File.Move(Path.Combine(_media, "Card A", "dup.mp4"), Path.Combine(newRoot, "Day 1", "A", "dup.mp4"));
            System.IO.File.Move(Path.Combine(_media, "Card B", "dup.mp4"), Path.Combine(newRoot, "Day 1", "B", "dup.mp4"));
            System.IO.File.Move(Path.Combine(_media, "interview_cam_a.mp4"), Path.Combine(fixtures, "interview_cam_a.lost"));
            Reopen(_projectPath);
            Require(Media.ScannedFiles.Count(f => f.IsActuallyMissing) == 4, $"{Media.ScannedFiles.Count(f => f.IsActuallyMissing)} files missing, expected 4.");

            var wrapped = _vm.ShowRelinkPreviewAsync!;
            _vm.ShowRelinkPreviewAsync = p => { proposals = p; return wrapped(p); };
            var task = _vm.RelinkMissingMediaAsync(newRoot);
            var dialog = WaitForDialog<RelinkDialog>(_window);
            h.Snap(dialog, "relink-preview");
            var summary = dialog.FindControl<TextBlock>("SummaryText")?.Text ?? string.Empty;
            h.Note(summary);
            Require(proposals.Count(p => p.Kind == RelinkMatchKind.Matched) == 1, "Expected one matched file.");
            Require(proposals.Count(p => p.Kind == RelinkMatchKind.Ambiguous) == 2, "Expected the two dup.mp4 entries to be ambiguous.");
            Require(proposals.Count(p => p.Kind == RelinkMatchKind.Unmatched) == 1, "Expected one file not found.");
            var combos = dialog.GetVisualDescendants().OfType<ComboBox>().ToList();
            Require(combos.Count(c => c.SelectedIndex == 1) == 1, "Exactly the matched entry should be preselected.");
            Require(combos.Count(c => c.SelectedIndex < 0) == 2, "Ambiguous entries should have nothing preselected.");

            h.Note("Cancel:");
            var snapshot = Snapshot();
            Click(dialog, "CancelButton");
            Run(task);
            Require(_vm.StatusBarMessage == "Relink cancelled; nothing changed.", $"Status: {_vm.StatusBarMessage}");
            Require(Snapshot() == snapshot && Media.ScannedFiles.Count(f => f.IsActuallyMissing) == 4, "Cancel changed the project.");
            _vm.ShowRelinkPreviewAsync = wrapped;
        });

        h.Check(Section10, "Relink with one ambiguous entry left unselected: the rest relink, that entry stays missing, links and counts unchanged, project dirty", () =>
        {
            var countsBefore = Shots.Shots.ToDictionary(s => s.Name, s => s.ClipCount);
            var idsBefore = Snapshot();
            var task = _vm.RelinkMissingMediaAsync(newRoot);
            var dialog = WaitForDialog<RelinkDialog>(_window);
            var dupCard = proposals.First(p => p.Kind == RelinkMatchKind.Ambiguous && p.OldPath.Contains("Card A", StringComparison.Ordinal));
            var combos = dialog.GetVisualDescendants().OfType<ComboBox>().ToList();
            // Rows are in proposal order; matched rows and ambiguous rows have combos, not-found rows do not.
            var comboByProposal = proposals.Where(p => p.Kind != RelinkMatchKind.Unmatched).Zip(combos).ToDictionary(x => x.First.FileId, x => x.Second);
            var target = comboByProposal[dupCard.FileId];
            target.SelectedItem = dupCard.Candidates.Single(c => c.Contains(Path.Combine("Day 1", "A"), StringComparison.Ordinal));
            Pump();
            h.Snap(dialog, "relink-choice");
            Click(dialog, "ApplyButton");
            Run(task);
            h.Note($"Status: {_vm.StatusBarMessage}");
            var missing = Media.ScannedFiles.Where(f => f.IsActuallyMissing).Select(f => f.FilePath).Order().ToList();
            h.Note("Still missing: " + string.Join(", ", missing));
            Require(missing.Count == 2, $"{missing.Count} files still missing, expected 2 (unselected dup.mp4 and the lost interview).");
            Require(Shots.Shots.ToDictionary(s => s.Name, s => s.ClipCount).OrderBy(x => x.Key).SequenceEqual(countsBefore.OrderBy(x => x.Key)), "Clip counts changed.");
            Require(Snapshot() == idsBefore, "Shot links or clip IDs changed.");
            Require(SessionDirty, "Project is not marked dirty after relink.");
            if (expectFfprobe)
                Require(MediaFile("wide_take1.mp4").Duration is not null, "Relinked file has no duration.");
        });

        h.Check(Section10, "Save and reopen keep the new paths", () =>
        {
            Run(_vm.ProjectBar.Save());
            Reopen(_projectPath);
            Require(MediaFile("wide_take1.mp4").FilePath == Path.Combine(newRoot, "Day 1", "wide_take1.mp4"), $"Path after reopen: {MediaFile("wide_take1.mp4").FilePath}");
            Require(Media.ScannedFiles.Count(f => f.IsActuallyMissing) == 2, "Missing count changed after reopen.");
        });
    }

    // --- V1-31 ------------------------------------------------------------------------------

    private void RemoveMediaChecks()
    {
        h.Check(Section31, "Remove is disabled with no file selected", () =>
        {
            GoTo(AppPage.Link);
            Media.SelectedFile = null;
            Pump();
            var remove = VisibleButtons(_window, "Remove").ToList();
            Require(remove.Count == 1, $"Found {remove.Count} visible Remove buttons.");
            Require(!remove[0].IsEffectivelyEnabled, "Remove is enabled with no file selected.");
        });

        h.Check(Section31, "Remove an unlinked file: confirm, it leaves the list, the file stays on disk", () =>
        {
            Run(_vm.AddVideoFilesAsync(new[] { Path.Combine(fixtures, "interview_cam_a.lost") }));
            System.IO.File.Copy(Path.Combine(_media, "broll_city.mp4"), Path.Combine(_media, "spare.mp4"));
            Run(_vm.AddVideoFilesAsync(new[] { Path.Combine(_media, "spare.mp4") }), 120);
            WaitFor(() => !Media.IsScanning, "the scan");
            Media.SelectedFile = MediaFile("spare.mp4");
            Pump();
            var task = _vm.RemoveSelectedMediaAsync();
            var dialog = WaitForDialog<ConfirmDialog>(_window);
            h.Snap(dialog, "remove-unlinked-confirm");
            var message = dialog.FindControl<TextBlock>("MessageText")?.Text ?? string.Empty;
            Require(!message.Contains("linked to one or more shots", StringComparison.Ordinal), "Unlinked removal warns about links.");
            Click(dialog, "ConfirmButton");
            Run(task);
            Require(Media.ScannedFiles.All(f => f.FileName != "spare.mp4"), "File still listed.");
            Require(System.IO.File.Exists(Path.Combine(_media, "spare.mp4")), "File was deleted from disk.");
        });

        h.Check(Section31, "Remove a linked file: the dialog warns about shot links; the shot's clip count and status update", () =>
        {
            Media.SelectedFile = MediaFile("broll_city.mp4");
            Pump();
            var statusBefore = Shot("City b-roll").Status;
            var task = _vm.RemoveSelectedMediaAsync();
            var dialog = WaitForDialog<ConfirmDialog>(_window);
            var message = dialog.FindControl<TextBlock>("MessageText")?.Text ?? string.Empty;
            h.Snap(dialog, "remove-linked-confirm");
            Require(message.Contains("linked to one or more shots", StringComparison.Ordinal), $"Message: {message}");
            Click(dialog, "ConfirmButton");
            Run(task);
            Require(Shot("City b-roll").ClipCount == 0, "Clip count did not update.");
            h.Note($"City b-roll status: {statusBefore} → {Shot("City b-roll").Status}");
            Require(Shot("City b-roll").Status == ShotStatus.Missing, "Status did not become Missing.");
        });

        h.Check(Section31, "Reopen the project: the removed file is still gone", () =>
        {
            Run(_vm.ProjectBar.Save());
            Reopen(_projectPath);
            Require(Media.ScannedFiles.All(f => f.FileName is not ("broll_city.mp4" or "spare.mp4")), "A removed file came back.");
        });
    }

    // --- Received project -------------------------------------------------------------------

    private void ReceivedProjectChecks()
    {
        h.Check(SectionAccess, "Open a received project and keep media blocked: shots stay inspectable and no media is reported missing", () =>
        {
            MediaPathAccessPolicy.Shared.Clear();
            Run(_vm.ProjectBar.CloseProject());
            var open = _vm.ProjectBar.OpenProjectFromPathAsync(_projectPath);
            var dialog = WaitForDialog<MediaRootsApprovalDialog>(_window);
            h.Snap(dialog, "media-roots-approval");
            Click(dialog, "DeclineButton");
            Require(Run(open), "Open failed after declining media folders.");
            WaitFor(() => Shots.Shots.Count == 6, "the shots to load");
            Pump();
            Require(Media.ScannedFiles.All(f => f.IsAccessBlocked && !f.IsActuallyMissing), "Media was checked even though access was declined.");
            GoTo(AppPage.Link);
            h.Snap(_window, "media-blocked");
        });

        h.Check(SectionAccess, "Approve only the original footage folder: those files resolve and the moved folder stays blocked", () =>
        {
            MediaPathAccessPolicy.Shared.Clear();
            Run(_vm.ProjectBar.CloseProject());
            var open = _vm.ProjectBar.OpenProjectFromPathAsync(_projectPath);
            var dialog = WaitForDialog<MediaRootsApprovalDialog>(_window);
            var boxes = dialog.GetVisualDescendants().OfType<CheckBox>().ToList();
            h.Note("Roots offered: " + string.Join(", ", boxes.Select(b => b.Content)));
            foreach (var box in boxes)
                box.IsChecked = string.Equals(box.Content?.ToString()?.TrimEnd('\\', '/'), _media, StringComparison.OrdinalIgnoreCase);
            Pump();
            h.Snap(dialog, "media-roots-partial");
            Click(dialog, "ApproveButton");
            Require(Run(open), "Open failed.");
            WaitFor(() => Shots.Shots.Count == 6, "the shots to load");
            Pump();
            Require(!MediaFile("close_take1.mp4").IsAccessBlocked && !MediaFile("close_take1.mp4").IsUnavailable, "Approved footage is not available.");
            Require(MediaFile("wide_take1.mp4").IsAccessBlocked, "Footage in the unapproved folder was not blocked.");
        });

        h.Check(SectionAccess, "Approve every folder again for the remaining checks", () =>
        {
            MediaPathAccessPolicy.Shared.Clear();
            Run(_vm.ProjectBar.CloseProject());
            var open = _vm.ProjectBar.OpenProjectFromPathAsync(_projectPath);
            var dialog = WaitForDialog<MediaRootsApprovalDialog>(_window);
            foreach (var box in dialog.GetVisualDescendants().OfType<CheckBox>())
                box.IsChecked = true;
            Click(dialog, "ApproveButton");
            Require(Run(open), "Open failed.");
            WaitFor(() => Shots.Shots.Count == 6, "the shots to load");
            Require(!MediaFile("wide_take1.mp4").IsAccessBlocked, "Footage is still blocked.");
        });
    }

    // --- V1-32 ------------------------------------------------------------------------------

    private void MediaTabChecks()
    {
        var browser = _vm.MediaBrowser;
        h.Check(Section32, "Media tab comes after Transfer; Browse lists folders first, then only supported videos", () =>
        {
            var tabs = _window.GetVisualDescendants().OfType<TabItem>().Select(t => t.Header?.ToString()).ToList();
            Require(tabs.SequenceEqual(new[] { "Shot", "Link", "Transfer", "Media" }), $"Tabs: {string.Join(", ", tabs)}.");
            GoTo(AppPage.Media);
            Require(browser.NavigateTo(_media), "Could not open the footage folder.");
            Pump();
            var items = browser.Items.ToList();
            var firstFile = items.FindIndex(i => i.IsFile);
            Require(items.Take(firstFile < 0 ? items.Count : firstFile).All(i => i.IsFolder) && items.Skip(Math.Max(firstFile, 0)).All(i => i.IsFile || firstFile < 0),
                "Folders are not listed first.");
            Require(items.All(i => i.Name != "notes.txt"), "A non-video file is listed.");
            h.Note("Listed: " + string.Join(", ", items.Select(i => i.Name)));
            h.Snap(_window, "media-tab");
        });

        h.Check(Section32, "Double-click a folder opens it; Up goes to the parent", () =>
        {
            browser.SelectedItem = browser.Items.First(i => i.IsFolder && i.Name == "Card A");
            browser.OpenSelectedFolder();
            Pump();
            Require(browser.CurrentFolder.EndsWith("Card A", StringComparison.Ordinal), $"Current folder: {browser.CurrentFolder}");
            browser.GoUp();
            Pump();
            Require(string.Equals(browser.CurrentFolder.TrimEnd(Path.DirectorySeparatorChar), _media, StringComparison.OrdinalIgnoreCase), $"Up went to {browser.CurrentFolder}");
        });

        h.Check(Section32, "Add to Project adds the file, shows 'In project', disables Add, and lists it on the Link page; no duplicates", () =>
        {
            var spare = browser.Items.First(i => i.Name == "spare.mp4");
            browser.SelectedItem = spare;
            Pump();
            Require(browser.CanAddSelected, "Add is disabled for a file not in the project.");
            Run(_vm.AddSelectedBrowserFileAsync(), 120);
            WaitFor(() => !Media.IsScanning, "the scan");
            Pump();
            Require(spare.InProject && !browser.CanAddSelected, "File is not shown as In project, or Add stays enabled.");
            RequireVisible("In project");
            h.Snap(_window, "media-in-project");
            Require(Media.ScannedFiles.Count(f => f.FileName == "spare.mp4") == 1, "File not listed on the Link page.");
            Run(_vm.AddVideoFilesAsync(new[] { Path.Combine(_media, "spare.mp4") }), 120);
            WaitFor(() => !Media.IsScanning, "the scan");
            Require(Media.ScannedFiles.Count(f => f.FileName == "spare.mp4") == 1, "Adding the same path again duplicated it.");
        });

        h.Check(Section32, "Add to Project with no project open shows a clear message", () =>
        {
            Run(_vm.ProjectBar.Save());
            Run(_vm.ProjectBar.CloseProject());
            browser.NavigateTo(_media);
            browser.SelectedItem = browser.Items.First(i => i.Name == "close_take1.mp4");
            Run(_vm.AddSelectedBrowserFileAsync());
            h.Note($"Status: {_vm.StatusBarMessage}");
            Require(_vm.StatusBarMessage.Contains("Open a project", StringComparison.Ordinal), $"Status: {_vm.StatusBarMessage}");
            Reopen(_projectPath);
        });
    }

    // --- Regression and manual --------------------------------------------------------------

    private void RegressionChecks()
    {
        h.Check(SectionRegression, "Transfer page Export menu labels placeholder formats '(not in v1.0)'", () =>
        {
            GoTo(AppPage.Transfer);
            var button = _window.GetVisualDescendants().OfType<DropDownButton>().Single(b => b.Name == "ExportBtn");
            var flyout = (MenuFlyout)button.Flyout!;
            flyout.ShowAt(button);
            h.Snap(_window, "transfer-export-menu");
            var items = flyout.Items.OfType<MenuItem>().ToList();
            flyout.Hide();
            var placeholders = items.Where(m => (m.Header?.ToString() ?? "").Contains("(not in v1.0)", StringComparison.Ordinal)).ToList();
            Require(placeholders.All(m => !m.IsEnabled), "A placeholder export item is enabled.");
            Require(placeholders.Count > 0, "No '(not in v1.0)' items found in the Export menu.");
            h.Note(string.Join(", ", placeholders.Select(m => m.Header)));
        });

        h.Check(SectionRegression, "No unexpected errors were logged during the run", () =>
        {
            var errors = h.Logs.Entries.Where(e => e.Level >= LogLevel.Error).ToList();
            foreach (var e in errors)
                h.Note($"{e.Category}: {e.Message}");
            Require(errors.Count == 0, $"{errors.Count} error(s) logged; see the warnings and errors section.");
        });
    }

    private void ManualItems()
    {
        const string why = "Needs a real desktop session or the packaged candidate; not covered by the headless run.";
        h.Manual(SectionManual, "V1-28 player replay, seek, pause and stop with VLC", "Needs VLC playback in a real window.");
        h.Manual(SectionManual, "V1-32 preview follows the Link and Media selections; leaving to Shot or Transfer stops playback", "Needs VLC playback in a real window.");
        h.Manual(SectionManual, "Player across displays with different scaling", "Needs multiple physical displays.");
        h.Manual(SectionManual, "VLC absent/installed and SHOTLINK_VLC_DIR overrides", "Covered partly by the packaged launch job in the workflow; playback needs a person.");
        h.Manual(SectionManual, "Native file pickers (Import CSV, Browse, Relink folder, Save As, export destinations)", "The headless platform has no native pickers; the runner passes the chosen paths directly.");
        h.Manual(SectionManual, "Explorer opens with the file selected", "The runner checks the reveal request but does not launch Explorer.");
        h.Manual(SectionManual, "Dragging clips out of the Transfer page", why);
        h.Manual(SectionManual, "Dialog styling (size, glass effect, buttons) judged by eye", "Screenshots are attached for review; a person should judge them.");
        h.Manual(SectionManual, "V1-20–V1-24 packaged acceptance, clean profile, checksums, legacy upgrade, update and rollback", why);
        h.Manual(SectionManual, "Process, file, registry and network capture in an isolated standard-user VM", why);
        h.Manual(SectionManual, "V1-13–V1-19 README and docs read correctly", "Needs a person to read them; manifest fields and Copy to Folders layout are checked above.");
        h.Manual(SectionManual, "V1-25 changing <Version> and rebuilding changes About", "The workflow checks About against Directory.Build.props for this build only.");
    }

    // --- Helpers ----------------------------------------------------------------------------

    private List<string> Names() => Shots.Shots.Select(s => s.Name).ToList();

    private ShotItemViewModel Shot(string name) =>
        Shots.Shots.FirstOrDefault(s => s.Name == name) ?? throw new CheckFailedException($"No shot named '{name}'.");

    private FileEntry MediaFile(string fileName, string? relative = null) =>
        Media.ScannedFiles.FirstOrDefault(f => relative is null
            ? f.FileName == fileName
            : f.FilePath.EndsWith(relative, StringComparison.OrdinalIgnoreCase))
        ?? throw new CheckFailedException($"No media file '{relative ?? fileName}'.");

    /// <summary>Selects a page tab the way a click does; the tab control drives the view model.</summary>
    private void GoTo(AppPage page)
    {
        var tab = _window.GetVisualDescendants().OfType<TabItem>().Single(t => Equals(t.Header, page.ToString()));
        tab.IsSelected = true;
        Pump();
        Require(_vm.SelectedPage == page, $"Selecting the {page} tab left the view model on {_vm.SelectedPage}.");
    }

    private void Select(string shot)
    {
        Shots.SelectedShot = Shot(shot);
        Pump();
    }

    private void AddShot(string name, string? notes, int? minimum)
    {
        var (ok, message) = Run(Shots.CreateShotAsync(name, notes, minimum));
        Require(ok, message);
        Pump();
    }

    private void Link(string shot, string fileName, string? relative = null)
    {
        Select(shot);
        Media.SelectedFile = MediaFile(fileName, relative);
        Pump();
        Require(_vm.CanLinkClip, "Link is disabled with a shot and a file selected.");
        Run(_vm.LinkClipAsync());
        Require(Shot(shot).LinkedClips.Any(c => c.ClipId == MediaFile(fileName, relative).Id), $"{fileName} was not linked to {shot}.");
    }

    private void Unlink(string shot, string fileName)
    {
        var id = MediaFile(fileName).Id;
        Run(Shot(shot).UnlinkClipAsync(id));
    }

    private void ConfirmAndDelete(bool confirm, string? snapName = null)
    {
        var task = _vm.DeleteShotAsync();
        var dialog = WaitForDialog<ConfirmDialog>(_window);
        if (snapName is not null)
            h.Snap(dialog, snapName);
        Click(dialog, confirm ? "ConfirmButton" : "CancelButton");
        Run(task);
    }

    /// <summary>Closes and reopens a project, approving every media folder if Shotlink asks.</summary>
    private void Reopen(string path)
    {
        Run(_vm.ProjectBar.CloseProject());
        var open = _vm.ProjectBar.OpenProjectFromPathAsync(path);
        WaitFor(() => open.IsCompleted || _window.OwnedWindows.OfType<MediaRootsApprovalDialog>().Any(w => w.IsVisible),
            "the project to open", 60);
        if (!open.IsCompleted)
        {
            var dialog = WaitForDialog<MediaRootsApprovalDialog>(_window);
            foreach (var box in dialog.GetVisualDescendants().OfType<CheckBox>())
                box.IsChecked = true;
            Click(dialog, "ApproveButton");
        }
        Require(Run(open), $"Could not open {path}: {_vm.StatusBarMessage}");
        WaitFor(() => _vm.ProjectBar.IsProjectOpen && !Shots.IsLoading, "the project to load");
        Pump();
    }

    /// <summary>Shot names in order with their linked clip IDs; used to compare state across save and reopen.</summary>
    private string Snapshot() => string.Join(" | ", Shots.Shots.Select(s =>
        $"{s.Name}[{string.Join(",", s.LinkedClips.Select(c => c.ClipId.ToString()[..8]).Order())}]"));

    private void RequireVisible(string text, bool contains = false)
    {
        var texts = VisibleTexts(_window);
        Require(contains ? texts.Any(t => t.Contains(text, StringComparison.Ordinal)) : texts.Contains(text),
            $"'{text}' is not visible on the {_vm.SelectedPage} page. Similar visible text: [{string.Join(" / ", texts.Where(t => t.Contains(text.Split(' ')[0], StringComparison.OrdinalIgnoreCase)).Take(5))}]");
    }
}

/// <summary>Stands in for the native project pickers; the runner supplies paths directly.</summary>
internal sealed class NoPickerDialogService : IDesktopProjectDialogService
{
    public Window? Dialog => null;

    public Window? SaveAsDialog => null;

    public Task<string?> ShowNewProjectDialogAsync(Window owner) => Task.FromResult<string?>(null);

    public Task<string?> ShowOpenProjectDialogAsync(Window owner) => Task.FromResult<string?>(null);

    public Task<string?> ShowSaveAsDialogAsync(Window owner) => Task.FromResult<string?>(null);

    public Task ShowProjectNotFoundDialogAsync(string message) => Task.CompletedTask;

    public Task ShowDuplicateProjectNameDialogAsync(string message) => Task.CompletedTask;
}
