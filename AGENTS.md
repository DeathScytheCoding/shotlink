# AGENTS.md

This file provides guidance to agents when working with code in this repository.

## Stack
.NET 10 (`net10.0`, Avalonia targets `net10.0-windows`), Avalonia 12 + Fluent, EF Core 9 + SQLite, CommunityToolkit.Mvvm 8. DI via `Microsoft.Extensions.DependencyInjection`. No Roslyn analyzer config beyond the SDK defaults (no `.editorconfig`, no `global.json`).

## Commands
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`).
- Test all: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- Single test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --filter "FullyQualifiedName~ShotListViewModelTests.LoadShotsAsync"`.
- Run app: `dotnet run --project src/Shotlink.Desktop`.
- PowerShell helpers in `tests/` (`_find.ps1`, `_check.ps1`) are ad-hoc inspection scripts, not part of the suite.

## Architecture invariants
- **Core must never reference Avalonia.** ViewModels live in `Shotlink.Core.ViewModels`; Desktop only wires UI.
- `DbContextOptions<ProductionContext>` is a registered **singleton**; ViewModels/Services create a short-lived `ProductionContext` per operation via `await using var context = new ProductionContext(_dbOptions)`. Never share a `DbContext` across operations/tasks.
- DB init uses the **migration pipeline** (`MigrateAsync`) — NOT `EnsureCreated`. Tests use `Migrate()` so the temp DB carries migration history; mixing `EnsureCreated` with `Migrate` raises "table already exists".

## Gotchas
- `FileEntry` identity = Guid matched by normalized absolute path (`Path.GetFullPath`). Re-scanning updates the row in place and preserves its Guid; do not create a new row. `SaveAsync` must distinguish existing vs. new entities.
- Delete behavior: `Shot -> ShotClip` **cascades**; `FileEntry -> ShotClip` is **Restrict** (delete linked clips explicitly, don't rely on cascade).
- `Shot` is the EF entity (`Shotlink.Core.Entities`); `Shotlink.Core.Models.Shot`/`ShotList` are placeholders — do not use them as entities.
- Test-only internals are exposed via `InternalsVisibleTo("Shotlink.Tests")` in `Shotlink.Core.csproj`; test helpers (`TestDatabase`, `FakeFfprobe`, `TempFolder`) live in `tests/Shotlink.Tests/Helpers/`.
- `FileScannerService` is a stateless singleton; ffprobe runs as an external process (30s/file timeout), and a per-file ffprobe failure returns null metadata without aborting the scan.
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; recent-project history at `%APPDATA%/Shotlink/recent-projects.json`. DB is created lazily, not at startup.
