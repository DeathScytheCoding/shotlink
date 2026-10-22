# Project Coding Rules (Non-Obvious Only)

## Core Architecture Coupling
- **ViewModels must stay UI-independent:** `Shotlink.Core.ViewModels` references only `CommunityToolkit.Mvvm`, never Avalonia. All UI framework dependencies live in `Shotlink.Desktop`.
- **DbContext lifecycle:** Each operation creates a new short-lived context via `await using var context = new ProductionContext(_dbOptions);`. Never share instances across unrelated operations or concurrent tasks.

## Database Identity & Updates
- **FileEntry identity rule:** The database `Id` is the stable identity, matched against normalized absolute paths (`Path.GetFullPath`). When re-scanning: find existing by path, update in-place preserving the Guid. Do not replace the Id with a new one.
- **SaveAsync pattern:** Distinguish existing entities (update) from new ones (add). Calling `Update()` on a new row causes EF to issue an UPDATE that matches 0 rows, throwing a concurrency exception.

## Service Registration Patterns
- Use `AddShotlinkCore()` extension method for clean DI wiring. It registers:
  - `DbContextOptions<ProductionContext>` as singleton (immutable config)
  - `IFileScannerService` as singleton (stateless, thread-safe)

## FFprobe Integration
- **Timeout enforcement:** Each file gets a 30-second per-file timeout via linked `CancellationTokenSource`. If stuck, the process is killed with `entireProcessTree: true`, but this doesn't abort the whole scan.
- **Path resolution order:** Check `FFPROBE_PATH` env var first (if it points to an existing file), then search system `PATH` for `ffprobe.exe` or `ffprobe`.

## Threading & Resilience
- Keep long-running filesystem scanning and FFprobe work off the UI thread. The existing scan workflow uses `Task.Run`; database operations use asynchronous EF Core APIs.
- Follow established exception-handling patterns: log diagnostic details through `ILogger` and surface a useful user-facing message.
- Do not conceal operational failures or let an ordinary per-file failure terminate the entire scan.

## UI Configuration
- Compiled bindings enabled by default via `AvaloniaUseCompiledBindingsByDefault=true`.
- Display converters live in `Shotlink.Desktop.Helpers`: `DurationToTextConverter`, `ResolutionToTextConverter`, `FileSizeToTextConverter`, `InverseBooleanConverter`.
