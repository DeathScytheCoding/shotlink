using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging;

namespace Shotlink.Desktop.Acceptance;

/// <summary>Outcome of one checklist step.</summary>
internal enum Outcome { Pass, Fail, Manual }

internal sealed record CheckResult(string Section, string Item, Outcome Outcome, string Detail, IReadOnlyList<string> Screenshots);

/// <summary>
/// Records results, screenshots and logs for the acceptance run, and pumps the Avalonia
/// dispatcher so async view-model work and modal dialogs make progress on the headless platform.
/// </summary>
internal sealed class Harness
{
    private readonly List<CheckResult> _results = new();
    private readonly List<string> _pendingShots = new();
    private int _shotIndex;

    public Harness(string outputDirectory)
    {
        OutputDirectory = outputDirectory;
        ScreenshotDirectory = Path.Combine(outputDirectory, "screenshots");
        Directory.CreateDirectory(ScreenshotDirectory);
    }

    public string OutputDirectory { get; }

    public string ScreenshotDirectory { get; }

    public CaptureLoggerProvider Logs { get; } = new();

    public IReadOnlyList<CheckResult> Results => _results;

    /// <summary>Runs one checklist item. A thrown exception records a failure and the run continues.</summary>
    public void Check(string section, string item, Action body)
    {
        _pendingShots.Clear();
        var notes = new StringBuilder();
        Note = text => notes.AppendLine(text);
        Outcome outcome;
        Console.WriteLine($"[....] {section} · {item}");
        try
        {
            body();
            outcome = Outcome.Pass;
        }
        catch (Exception ex)
        {
            outcome = Outcome.Fail;
            notes.AppendLine(ex is CheckFailedException ? ex.Message : ex.ToString());
        }

        Record(section, item, outcome, notes.ToString().Trim());
        Console.WriteLine($"[{outcome.ToString().ToUpperInvariant()}] {section} · {item}");
        if (outcome == Outcome.Fail)
            Console.WriteLine("    " + notes.ToString().Trim().Replace("\n", "\n    "));
    }

    /// <summary>Records an item that this runner cannot verify, with the reason.</summary>
    public void Manual(string section, string item, string reason)
    {
        _pendingShots.Clear();
        Record(section, item, Outcome.Manual, reason);
    }

    public Action<string> Note { get; private set; } = _ => { };

    private void Record(string section, string item, Outcome outcome, string detail) =>
        _results.Add(new CheckResult(section, item, outcome, detail, _pendingShots.ToList()));

    // --- Dispatcher helpers -------------------------------------------------------------------

    public static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    public static void Run(Task task, int seconds = 60)
    {
        WaitFor(() => task.IsCompleted, "the operation to finish", seconds);
        task.GetAwaiter().GetResult();
        Pump();
    }

    public static T Run<T>(Task<T> task, int seconds = 60)
    {
        Run((Task)task, seconds);
        return task.Result;
    }

    public static void WaitFor(Func<bool> condition, string what, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new CheckFailedException($"Timed out after {seconds}s waiting for {what}.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    public static T WaitForDialog<T>(Window owner, int seconds = 15) where T : Window
    {
        T? found = null;
        WaitFor(() => (found = owner.OwnedWindows.OfType<T>().LastOrDefault(w => w.IsVisible)) is not null,
            $"the {typeof(T).Name} dialog", seconds);
        Pump();
        return found!;
    }

    public static void Click(Window window, string buttonName)
    {
        var button = window.FindControl<Button>(buttonName)
            ?? throw new CheckFailedException($"{window.GetType().Name} has no button named {buttonName}.");
        Require(button.IsEffectivelyEnabled, $"{window.GetType().Name}.{buttonName} is disabled.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }

    public static IReadOnlyList<string> VisibleTexts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!)
            .ToList();

    public static IEnumerable<Button> VisibleButtons(Visual root, string content) =>
        root.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && Equals(b.Content, content));

    // --- Evidence -----------------------------------------------------------------------------

    /// <summary>Saves a rendered frame of <paramref name="window"/> and attaches it to the current item.</summary>
    public void Snap(Window window, string name)
    {
        Pump();
        var file = $"{++_shotIndex:D3}-{Sanitize(name)}.png";
        try
        {
            using var frame = window.CaptureRenderedFrame();
            if (frame is null)
            {
                Note($"Screenshot {name}: no frame was rendered.");
                return;
            }
            frame.Save(Path.Combine(ScreenshotDirectory, file), PngBitmapEncoderOptions.Default);
            _pendingShots.Add("screenshots/" + file);
        }
        catch (Exception ex)
        {
            Note($"Screenshot {name} failed: {ex.Message}");
        }
    }

    private static string Sanitize(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray();
        return new string(chars).Trim('-');
    }

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static void Require(bool condition, string message)
    {
        if (!condition) throw new CheckFailedException(message);
    }

    // --- Report -------------------------------------------------------------------------------

    public void WriteReport(IReadOnlyDictionary<string, string> environment)
    {
        var json = JsonSerializer.Serialize(new { environment, results = _results },
            new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });
        File.WriteAllText(Path.Combine(OutputDirectory, "results.json"), json);

        var md = new StringBuilder();
        md.AppendLine("# Shotlink Windows acceptance run");
        md.AppendLine();
        foreach (var (key, value) in environment)
            md.AppendLine($"- **{key}:** {value}");
        md.AppendLine();
        md.AppendLine($"**{Count(Outcome.Pass)} passed, {Count(Outcome.Fail)} failed, {Count(Outcome.Manual)} left for manual testing.**");
        md.AppendLine();
        md.AppendLine("This run drives the real Shotlink window, dialogs and view models on Avalonia's headless platform with Skia rendering. " +
                      "Native file pickers, Explorer, VLC playback, the packaged ZIP and multi-display behavior are not exercised; those items are listed as manual.");
        md.AppendLine();
        foreach (var section in _results.GroupBy(r => r.Section))
        {
            md.AppendLine($"## {section.Key}");
            md.AppendLine();
            md.AppendLine("| Result | Item | Detail | Screenshots |");
            md.AppendLine("|---|---|---|---|");
            foreach (var r in section)
            {
                var badge = r.Outcome switch { Outcome.Pass => "✅ Pass", Outcome.Fail => "❌ Fail", _ => "🖐 Manual" };
                var shots = string.Join(" ", r.Screenshots.Select(s => $"[{Path.GetFileNameWithoutExtension(s)}]({s})"));
                md.AppendLine($"| {badge} | {Cell(r.Item)} | {Cell(r.Detail)} | {shots} |");
            }
            md.AppendLine();
        }

        var errors = Logs.Entries.Where(e => e.Level >= LogLevel.Warning).ToList();
        md.AppendLine("## Warnings and errors logged during the run");
        md.AppendLine();
        if (errors.Count == 0)
            md.AppendLine("None.");
        foreach (var e in errors)
            md.AppendLine($"- `{e.Level}` {e.Category}: {Cell(e.Message)}");
        File.WriteAllText(Path.Combine(OutputDirectory, "report.md"), md.ToString());
        File.WriteAllLines(Path.Combine(OutputDirectory, "app-log.txt"),
            Logs.Entries.Select(e => $"{e.Time:O} [{e.Level}] {e.Category}: {e.Message}"));
    }

    public int Count(Outcome outcome) => _results.Count(r => r.Outcome == outcome);

    private static string Cell(string text) =>
        text.Replace("|", "\\|").Replace("\r", "").Replace("\n", "<br>");
}

internal sealed class CheckFailedException(string message) : Exception(message);

internal sealed record LogEntry(DateTime Time, LogLevel Level, string Category, string Message);

/// <summary>Keeps every log entry from the app's services so the report can list warnings and errors.</summary>
internal sealed class CaptureLoggerProvider : ILoggerProvider
{
    private readonly List<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries
    {
        get { lock (_entries) return _entries.ToList(); }
    }

    public int Mark
    {
        get { lock (_entries) return _entries.Count; }
    }

    public IReadOnlyList<LogEntry> Since(int mark)
    {
        lock (_entries) return _entries.Skip(mark).ToList();
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(CaptureLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            if (exception is not null) message += " | " + exception.GetType().Name + ": " + exception.Message;
            lock (owner._entries) owner._entries.Add(new LogEntry(DateTime.UtcNow, logLevel, category, message));
        }
    }
}
