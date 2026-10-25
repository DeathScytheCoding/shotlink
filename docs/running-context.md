# Running Context

Last updated: 2026-10-24

## Status

Phases 0–6 are complete. Phase 7 (startup launcher and older-project warning) remains. Phases 5–7 are treated as one Desktop UI block, so that block is not complete until Phase 7 is finished.

## Product decisions to preserve

- Show the project launcher once at every app startup. Never auto-open the last project. After the user opens or creates a project, close the launcher; do not show it again during that app run.
- The launcher offers recent projects and New/Open. Closing it continues with no project open.
- Under File, **Open Project** opens a file picker filtered to `.shotlink` files. **Open Recent** is a submenu with one item per recent project. These remain available after the startup launcher closes.
- Scanning requires an open project (D11).
- For an older project, show the D14 warning that upgrading prevents opening it in older ShotLink versions. Confirming Upgrade runs `ProjectService.UpgradeAsync()`, which migrates the file in place while the project stays open; Cancel reverts to the previous project.
- Preserve per-operation commits, EF Core migrations for project files, and Save As through SQLite's backup-safe copy path. Do not reintroduce `EnsureCreated()` for project databases or the test database.

## Resume here

Complete Phase 7 in `docs/implementation.md`: wire startup launcher recents and its New/Open actions; close it after a successful choice; ensure File > Open Recent works; implement the D14 warning modal with disabled Upgrade and working Cancel. Verify the default `%APPDATA%/Shotlink/Projects` location. Update focused tests and this context when complete.

## Key references

- `docs/implementation.md` — phases and acceptance criteria
- `docs/decisions.md` — settled product decisions, including D3 and D14
- `docs/menu-bar.md` — File menu behavior
- `PROJECT_CONTEXT.md` — implementation milestones and repository landmines
