using LibVLCSharp.Shared;
using Shotlink.Core.VideoPreview;

if (args.Length is < 2 or > 3)
{
    Console.Error.WriteLine("Usage: PlaybackProbe <candidate directory> <local fixture directory> [--rapid]");
    return 2;
}

var candidate = Path.GetFullPath(args[0]);
var fixtures = Path.GetFullPath(args[1]);
var rapid = args.Length == 3 && args[2] == "--rapid";
if (args.Length == 3 && !rapid) return 2;
Core.Initialize(Path.Combine(candidate, "libvlc", "win-x64"));
using var engine = new LibVLC(false, PlaybackFormat.EngineOptions
    .Concat(["--vout=dummy", "--aout=dummy", "--no-osd"]).ToArray());
using var player = new MediaPlayer(engine);
var played = 0;
var ended = 0;
var error = 0;
var senderMismatch = 0;
object? eventSender = null;
void CheckSender(object? sender)
{
    var previous = Interlocked.CompareExchange(ref eventSender, sender, null);
    if (sender is null || (previous is not null && !ReferenceEquals(sender, previous)))
        Interlocked.Exchange(ref senderMismatch, 1);
}
player.Playing += (sender, _) => { CheckSender(sender); Interlocked.Exchange(ref played, 1); };
player.EndReached += (sender, _) => { CheckSender(sender); Interlocked.Exchange(ref ended, 1); };
player.EncounteredError += (sender, _) => { CheckSender(sender); Interlocked.Exchange(ref error, 1); };
var failed = false;
foreach (var (name, shouldPlay) in new[]
         {
             ("sample.mp4", true), ("sample.mov", true), ("sample.m4v", true), ("sample.mkv", true),
             ("sample.webm", true), ("sample.avi", true),
             ("playlist.mp4", false)
         })
{
    var path = Path.Combine(fixtures, name);
    var demuxer = PlaybackFormat.DemuxerForPath(path);
    if (!File.Exists(path) || demuxer is null)
    {
        Console.Error.WriteLine($"{name}: fixture or demuxer missing.");
        failed = true;
        continue;
    }
    using var media = new Media(engine, path, FromType.FromPath, $":demux={demuxer}", PlaybackFormat.SoftwareDecodingOption);
    Interlocked.Exchange(ref played, 0);
    Interlocked.Exchange(ref ended, 0);
    Interlocked.Exchange(ref error, 0);
    player.Media = media;
    var started = player.Play();
    var deadline = DateTime.UtcNow.AddSeconds(12);
    while (DateTime.UtcNow < deadline &&
           (Volatile.Read(ref played) == 0 || player.VoutCount == 0 || (!rapid && player.Time <= 0)) &&
           Volatile.Read(ref ended) == 0 && Volatile.Read(ref error) == 0 && started)
        Thread.Sleep(50);
    var videoOutput = player.VoutCount > 0;
    var replayed = false;
    if (shouldPlay && videoOutput)
    {
        player.Position = 0.5f;
        if (!rapid)
        {
            var endDeadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < endDeadline && Volatile.Read(ref ended) == 0 && Volatile.Read(ref error) == 0)
                Thread.Sleep(50);
            if (Volatile.Read(ref ended) != 0)
            {
                player.Stop();
                Interlocked.Exchange(ref played, 0);
                Interlocked.Exchange(ref ended, 0);
                player.Media = media;
                if (player.Play())
                {
                    var replayDeadline = DateTime.UtcNow.AddSeconds(8);
                    while (DateTime.UtcNow < replayDeadline && (Volatile.Read(ref played) == 0 || player.VoutCount == 0 || player.Time <= 0)
                           && Volatile.Read(ref error) == 0)
                        Thread.Sleep(50);
                    replayed = Volatile.Read(ref played) != 0 && player.VoutCount > 0 && player.Time > 0;
                }
            }
        }
    }
    player.Stop();
    player.Media = null;
    var success = shouldPlay
        ? started && Volatile.Read(ref played) != 0 && videoOutput && Volatile.Read(ref error) == 0 && (rapid || replayed)
        : Volatile.Read(ref played) == 0 && (!started || Volatile.Read(ref error) != 0);
    Console.WriteLine($"{name}: played={played}, videoOutput={videoOutput}, replayed={replayed}, error={error}, pass={success}");
    failed |= !success;
}
if (Volatile.Read(ref senderMismatch) != 0)
{
    Console.Error.WriteLine("VLC event sender changed during playback.");
    failed = true;
}
return failed ? 1 : 0;
