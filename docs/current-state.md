# Current State

Last updated: 2026-10-25

## Progress

Phases 0–7 are complete. A follow-up run (2026-10-25) resolved the open-decisions from the full-plan review: Open Recent wiring (GAP-1), in-place project-file upgrade (CONCERN-2), and launcher hardening (CONCERN-3). Open decisions are recorded in `implementation.md` and `decisions.md`; all are implemented and covered by tests.

## Architecture

- .NET 10, EF Core 9, Avalonia 12.1.3. `Shotlink.Core` owns project lifecycle and view models; `Shotlink.Desktop` owns dialogs and UI.
- Project stores are `.shotlink` SQLite files with EF Core migrations. Use `Migrate()`, not `EnsureCreated()`, for project and test databases.
- Each operation uses a short-lived `ProductionContext`. `ProjectService` owns the active session; `RecentProjectStore` keeps recent projects.
- Media paths use absolute identity plus `RelativePathHint` for project portability. Save As uses SQLite-safe export.
- Phase 5 dialogs and Phase 6 File/Edit/View/Help menu and toolbar are complete. File → Open Project uses a `.shotlink`-filtered file picker; File → Open Recent is a project submenu.

## Phase 7 complete (all resolved 2026-10-25)

- **Launcher:** shown once per app run with recent projects and working New/Open actions. Never auto-opens the last project. After New/Open succeeds it stays closed for the run; File commands switch projects. The launcher is now uncloseable — it removed its Cancel button (CONCERN-3).
- **Open Recent (GAP-1):** `File → Open Recent` is wired. `App.axaml.cs` now creates the launcher with an `IRecentProjectStore`, `WireProjectDialogs` assigns the Open Recent handler, and `ProjectBar.LoadRecentAsync()` is called at startup so the submenu enables when there are recent projects.
- **In-place upgrade (CONCERN-2):** opening an older `.shotlink` shows the D14 warning ("You are trying to open a project from an older version. If you choose to upgrade it, you will not be able to open it in older versions.") with **Cancel** and an **enabled Upgrade** button. Confirming Upgrade runs `ProjectService.UpgradeAsync()`, which re-stamps the manifest at the current format version and applies pending migrations in place while the project stays open. `IProjectResult.IsLegacyStore` no longer gates the flow.
- Use `%APPDATA%/Shotlink/Projects` as the default project location for New/Save As.

## References

See `docs/running-context.md` for the short resume checklist, `docs/implementation.md` for phase acceptance criteria, and `docs/decisions.md` for settled decisions.
