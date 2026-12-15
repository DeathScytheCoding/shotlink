using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Database;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var parent = Path.GetFullPath(Path.GetTempPath());
        var fixture = Path.Combine(parent, "shotlink-desktop-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            var resolver = new PathResolver(new MediaPathAccessPolicy());
            var unavailableClip = new FileEntry
            {
                FileName = "unavailable.mp4",
                FilePath = Path.Combine(fixture, "unavailable.mp4")
            };
            var previewResolution = new VideoMediaResolver(resolver).Resolve(unavailableClip, fixture);
            Require(previewResolution is { Exists: false } && !unavailableClip.IsUnavailable && !unavailableClip.IsAccessBlocked,
                "Resolving a preview changed the media browser's availability state.");

            var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance, Path.Combine(fixture, "recent.json"));
            var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver);
            var service = new ProjectService(recent, NullLogger<ProjectService>.Instance, exporter, resolver);
            var created = service.CreateAsync("Smoke", fixture).GetAwaiter().GetResult();
            Require(created.Success && created.Session is not null, created.Message ?? "Fixture creation failed.");
            var session = created.Session!;
            using (var context = new ProductionContext(session.Options))
            {
                context.Shots.AddRange(new Shot { Name = "Opening", Order = 0 }, new Shot { Name = "Second", Order = 1 });
                context.SaveChanges();
            }

            AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var options = new DbContextOptionsBuilder<ProductionContext>()
                .UseSqlite($"Data Source={Path.Combine(fixture, "unused.db")}").Options;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(options);
            services.AddSingleton(resolver);
            services.AddSingleton<IFileScannerService, FileScannerService>();
            using var provider = services.BuildServiceProvider();
            using var vm = new MainWindowViewModel(options, provider, service,
                NullLogger<MainWindowViewModel>.Instance, NullLogger<ShotListViewModel>.Instance,
                NullLogger<FolderBrowserViewModel>.Instance, NullLogger<ProjectBarViewModel>.Instance,
                NullLogger<TransferPaneViewModel>.Instance, resolver);
            PumpTask(vm.SetProjectSessionAsync(session));
            var window = new MainWindow { DataContext = vm };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Require(window.IsVisible && vm.ShotList.FilteredShots.Count == 2, "Shot list did not load on first render.");
            Require(window.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Opening" && text.IsEffectivelyVisible),
                "The first shot was not rendered on the Shot page.");
            var search = window.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(box => box.PlaceholderText == "Search shots…" && box.IsEffectivelyVisible);
            Require(search is not null, "Visible shot search was not realized.");
            search!.SetCurrentValue(TextBox.TextProperty, "Second");
            Dispatcher.UIThread.RunJobs();
            Require(vm.ShotList.SearchQuery == "Second" && vm.ShotList.FilteredShots.Count == 1,
                "Shot search binding did not filter the list.");
            search.SetCurrentValue(TextBox.TextProperty, string.Empty);
            Dispatcher.UIThread.RunJobs();
            Require(vm.ShotList.FilteredShots.Count == 2, "Clearing search did not restore both shots.");
            foreach (var (header, page) in new[]
                     {
                         ("Link", AppPage.Link), ("Transfer", AppPage.Transfer),
                         ("Media", AppPage.Media), ("Shot", AppPage.Shot)
                     })
            {
                var tab = window.GetVisualDescendants().OfType<TabItem>().Single(item => Equals(item.Header, header));
                tab.IsSelected = true;
                Dispatcher.UIThread.RunJobs();
                Require(vm.SelectedPage == page, $"Navigation to {header} did not update the view model.");
                if (page == AppPage.Media) continue;
                var pageSearch = window.GetVisualDescendants().OfType<TextBox>()
                    .FirstOrDefault(box => box.PlaceholderText == "Search shots…" && box.IsEffectivelyVisible);
                Require(pageSearch is not null, $"Shot search was not visible on {header}.");
                pageSearch!.SetCurrentValue(TextBox.TextProperty, "Opening");
                Dispatcher.UIThread.RunJobs();
                Require(vm.ShotList.FilteredShots.Count == 1, $"Search did not filter on {header}.");
                pageSearch.SetCurrentValue(TextBox.TextProperty, string.Empty);
                Dispatcher.UIThread.RunJobs();
            }
            window.Close();
            Dispatcher.UIThread.RunJobs();

            VerifyShutdown();
            Console.WriteLine("Headless desktop smoke checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            var full = Path.GetFullPath(fixture);
            if (Path.GetDirectoryName(full) != parent.TrimEnd(Path.DirectorySeparatorChar) ||
                !Path.GetFileName(full).StartsWith("shotlink-desktop-smoke-", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected smoke fixture path.");
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
    }

    private static void VerifyShutdown()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var window = new Window();
        AsyncWindowShutdown.Attach(window, () => { calls++; return gate.Task; }, NullLogger.Instance);
        window.Show();
        window.Close();
        Require(window.IsVisible && !window.IsEnabled, "Window closed before cleanup completed.");
        window.Close();
        Require(calls == 1, "Repeated close started duplicate cleanup.");
        gate.SetResult();
        PumpUntil(() => !window.IsVisible);

        var synchronous = new Window();
        AsyncWindowShutdown.Attach(synchronous, () => Task.CompletedTask, NullLogger.Instance);
        synchronous.Show();
        synchronous.Close();
        PumpUntil(() => !synchronous.IsVisible);

        var failed = new Window();
        AsyncWindowShutdown.Attach(failed, () => Task.FromException(new IOException("fixture")), NullLogger.Instance);
        failed.Show();
        failed.Close();
        PumpUntil(() => !failed.IsVisible);
    }

    private static void PumpTask(Task task)
    {
        PumpUntil(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        Require(condition(), "Timed out waiting for the UI dispatcher.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
