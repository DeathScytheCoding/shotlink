# Current State

Last updated: 2026-10-24

## Progress

Phases 0–6 are complete. Phase 7 remains. Treat Phases 5–7 as one Desktop UI block; that block is incomplete until Phase 7 is finished.

## Architecture

- .NET 10, EF Core 9, Avalonia 12.1.3. `Shotlink.Core` owns project lifecycle and view models; `Shotlink.Desktop` owns dialogs and UI.
- Project stores are `.shotlink` SQLite files with EF Core migrations. Use `Migrate()`, not `EnsureCreated()`, for project and test databases.
- Each operation uses a short-lived `ProductionContext`. `ProjectService` owns the active session; `RecentProjectStore` keeps recent projects.
- Media paths use absolute identity plus `RelativePathHint` for project portability. Save As uses SQLite-safe export.
- Phase 5 dialogs and Phase 6 File/Edit/View/Help menu and toolbar are complete. File → Open Project uses a `.shotlink`-filtered file picker; File → Open Recent is a project submenu.

## Phase 7 remaining

- Show the launcher once on every app startup, with recent projects and working New/Open actions. Never auto-open the last project. After New/Open succeeds, keep the launcher closed for that app run; use File commands afterward. Closing the launcher leaves no project open.
- The launcher is currently called at startup, but `App.axaml.cs` creates it without an `IRecentProjectStore`; its constructor disables New/Open and startup does not refresh those buttons after wiring handlers. Finish this wiring and add coverage.
- For older project files, show the D14 warning that upgrading prevents opening them in older ShotLink versions. Show Upgrade disabled for now; Cancel closes without opening or changing the file. Implement migration later.
- Use `%APPDATA%/Shotlink/Projects` as the default project location for New/Save As.

## References

See `docs/running-context.md` for the short resume checklist, `docs/implementation.md` for phase acceptance criteria, and `docs/decisions.md` for settled decisions.
