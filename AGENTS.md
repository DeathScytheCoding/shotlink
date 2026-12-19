# AGENTS.md

This file provides guidance to agents when working with code in this repository.

## Project context

Shotlink is a Windows x64 organizer for connecting a shot list to source footage and reviewing coverage. A `.shotlink` project is an SQLite database with shot data and references to external media. The supported handoffs are the Shotlink JSON manifest and Copy to Folders. Installed VLC enables optional video preview, and external FFprobe provides optional media metadata.

Start with the [README](README.md) for user workflows and the [roadmap](PROJECT-PLANNING-KEEP/shotlink-roadmap.md) and [kanban](PROJECT-PLANNING-KEEP/shotlink-kanban.md) for scope and follow-up work. Use the [release review guide](docs/release-review.md), [release plan](plans/v1-public-release.md), [Windows acceptance checklist](plans/v1-manual-test-checklist.md), and [candidate evidence](plans/v1-release-evidence.md) when working on a release.

## Stack
.NET 10 (`net10.0`, desktop targets `net10.0-windows`), Avalonia 12.2.1 with Fluent, EF Core 10.0.16 with SQLitePCLRaw and SourceGear SQLite, and CommunityToolkit.Mvvm 8. DI uses `Microsoft.Extensions.DependencyInjection` 10.0.16. `global.json` pins SDK 10.0.405, and NuGet dependency lock files are enforced.

## Commands
- Restore with locked package files using `dotnet restore Shotlink.slnx --locked-mode`.
- Release RID restore before publish: `dotnet restore src/Shotlink.Desktop/Shotlink.Desktop.csproj -r win-x64 --locked-mode`.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`).
- Run Core tests with `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- Run headless desktop smoke tests with `dotnet run --project tests/Shotlink.Desktop.SmokeTests -c Release`.
- Single test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --filter "FullyQualifiedName~ShotListViewModelTests.LoadShotsAsync"`.
- Run app: `dotnet run --project src/Shotlink.Desktop`.

## Architecture invariants
- **Core must never reference Avalonia.** ViewModels live in `Shotlink.Core.ViewModels`; Desktop only wires UI.
- `DbContextOptions<ProductionContext>` is a registered **singleton**; ViewModels/Services create a short-lived `ProductionContext` per operation via `await using var context = new ProductionContext(_dbOptions)`. Never share a `DbContext` across operations/tasks.
- DB init uses the **migration pipeline** (`MigrateAsync`) — NOT `EnsureCreated`. Tests use `Migrate()` so the temp DB carries migration history; mixing `EnsureCreated` with `Migrate` raises "table already exists".

## Gotchas
- `FileEntry` identity = Guid matched by normalized absolute path (`Path.GetFullPath`). Re-scanning updates the row in place and preserves its Guid; do not create a new row. `SaveAsync` must distinguish existing vs. new entities.
- Delete behavior: `Shot -> ShotClip` **cascades**; `FileEntry -> ShotClip` is **Restrict** (delete linked clips explicitly, don't rely on cascade).
- Use `Shotlink.Core.Entities.Shot` for the EF entity.
- Test-only internals are exposed via `InternalsVisibleTo("Shotlink.Tests")` in `Shotlink.Core.csproj`; test helpers (`TestDatabase`, `FakeFfprobe`, `TempFolder`) live in `tests/Shotlink.Tests/Helpers/`.
- `FileScannerService` is a stateless singleton; ffprobe runs as an external process (30s/file timeout), and a per-file ffprobe failure returns null metadata without aborting the scan.
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; recent-project history at `%APPDATA%/Shotlink/recent-projects.json`. DB is created lazily, not at startup.
