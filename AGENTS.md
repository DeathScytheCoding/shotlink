# AGENTS.md

This file provides guidance to agents when working with code in this repository.

## Build/Test Commands

- **Build:** `dotnet build Shotlink.slnx` (from repo root)
- **Run all tests:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`
- **Run a single test:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --filter "FullyQualifiedName~TestName"`

## Database & Initialization

- **Location:** `%APPDATA%/Shotlink/shotlink.db` (Windows)
- **Initialization:** Uses `EnsureCreatedAsync()` — no established migrations pipeline
- **Pattern:** Short-lived `ProductionContext` per operation via `await using var context = new ProductionContext(_dbOptions);`

## Critical Non-Obvious Details

### SQLite Memory Corruption Patch
The project patches CVE-2025-6965 by swapping in `SQLitePCLRaw.lib.e_sqlite3 3.50.3` (native-only) while keeping EF Core's managed core. This version is outside the advisory's affected range.

### FileEntry Identity Preservation
FileEntry uses a stable Guid identity matched via **normalized absolute path** (`Path.GetFullPath`). Re-scanning finds existing entries and updates in-place; paths don't replace database IDs as identities.

### ShotStatus Enum Design
`ShotStatus.Linked` is appended last to the enum, maintaining int-backed DB compatibility for existing databases. "Linked" shots show no status text (clip count shown instead).

### Delete Behavior
- `Shot → ShotClip`: Cascades on delete
- `FileEntry → ShotClip`: Uses **Restrict** (not cascade) — deleting a file preserves its linked clips

### Test Database Helper
Tests use `TestDatabase` helper with `Pooling=False` to avoid Windows file-lock issues when the temp database is deleted. Pattern: `using var db = new TestDatabase();`

## Service Registration

Use `AddShotlinkCore()` from `src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`:
```csharp
services.AddShotlinkCore();
```

Registers:
- `DbContextOptions<ProductionContext>` as singleton (stable, immutable config)
- `IFileScannerService` as singleton (stateless, thread-safe)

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
