using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.Extensions.Logging;

namespace Shotlink.Desktop;

/// <summary>Keeps the window alive while asynchronous shutdown work finishes.</summary>
internal static class AsyncWindowShutdown
{
    internal static void Attach(Window window, Func<Task> cleanup, ILogger logger)
    {
        var started = false;
        var complete = false;
        window.Closing += async (_, e) =>
        {
            if (complete)
                return;

            e.Cancel = true;
            if (started)
                return;

            started = true;
            window.IsEnabled = false;
            try
            {
                await cleanup();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error completing window shutdown.");
            }
            finally
            {
                complete = true;
                // Even synchronous cleanup must not re-enter the original Closing event.
                Dispatcher.UIThread.Post(() => window.Close());
            }
        };
    }
}
