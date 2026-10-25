# AGENTS.md

This file provides guidance to agents when working with code in this repository.

## Build/Test Commands

- **Build:** `dotnet build Shotlink.slnx` (from repo root)
- **Run all tests:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`
- **Run a single test:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --filter "FullyQualifiedName~TestName"`

## Database & Initialization

- **Location:** `%APPDATA%/Shotlink/shotlink.db` (Windows)
- **Initialization:** `DatabaseService.InitializeAsync()` uses EF Core `MigrateAsync()`; project and test databases carry migration history.
- **Pattern:** Short-lived `ProductionContext` per operation via `await using var context = new ProductionContext(_dbOptions);`

## Critical Non-Obvious Details

### SQLite Memory Corruption Patch
The project patches CVE-2025-6965 by swapping in `SQLitePCLRaw.lib.e_sqlite3 3.50.3` (native-only) while keeping EF Core's managed core. This version is outside the advisory's affected range.

### FileEntry Identity Preservation
FileEntry uses a stable Guid identity matched via **normalized absolute path** (`Path.GetFullPath`). Re-scanning finds existing entries and updates in-place; paths don't replace database IDs as identities.

### ShotStatus Enum Design (3-value + minimum clips)
`ShotStatus` has exactly three values, int-backed for DB compatibility: **Missing=0** (no clips), **Incomplete=1** (a minimum is set and fewer than that many clips are linked), **Complete=2** (no minimum with ≥1 clip, or the minimum is met/exceeded). Status is never assigned manually except during seeding; it is always derived by `ShotStatusCalculator.Calculate(clipCount, minimumClipsWanted)` in `Shotlink.Core.Entities`. The optional nullable field `int? MinimumClipsWanted` on the `Shot` entity drives Incomplete vs. Complete when set (null = no minimum).

The status is recomputed and persisted on every state change — link clip (`LinkClipToShotAsync`), unlink clip (`UnlinkClipFromShotAsync`), create shot (`CreateShotAsync`, always Missing but stores the minimum), edit shot (`UpdateShotAsync`), and load-time self-heal in `LoadShotsAsync`. The UI shows a rounded colored badge (red/amber/green) via `StatusToBadgeBrushConverter`; there is no "Linked" status to hide.

### Delete Behavior
- `Shot → ShotClip`: Cascades on delete
- `FileEntry → ShotClip`: Uses **Restrict** (not cascade) — deleting a file preserves its linked clips

### Test Database Helper
Tests use `TestDatabase` helper with `Pooling=False` and `Migrate()` to keep migration history and avoid Windows file-lock issues when the temp database is deleted. Pattern: `using var db = new TestDatabase();`

## Service Registration

Use `AddShotlinkCore()` from `src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`:
```csharp
services.AddShotlinkCore();
```

Registers:
- `DbContextOptions<ProductionContext>` as singleton (stable, immutable config)
- `IFileScannerService` as singleton (stateless, thread-safe)
- `IRecentProjectStore` and `IProjectService` as singletons

## FFprobe Path Resolution

Look up ffprobe in this order:
1. `FFPROBE_PATH` environment variable (if file exists)
2. System `PATH` environment variable

## Threading & Resilience

- **FFprobe timeout:** 30 seconds per file; killed if stuck, doesn't abort entire scan
- **Per-file failures** return null metadata and log warnings without terminating the scan
- **FileLogger** uses a lock gate and catches all exceptions — logging must never crash the app

## UI Configuration

- Compiled bindings enabled: `AvaloniaUseCompiledBindingsByDefault=true` (in `.csproj`)
- Display converters live in `Shotlink.Desktop.Helpers`: `DurationToTextConverter`, `ResolutionToTextConverter`, `FileSizeToTextConverter`, `InverseBooleanConverter`
