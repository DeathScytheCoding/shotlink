# Project Context

> Last updated: 2026-11-10
> Session: Debug — Link page (and all page) buttons dead after liquid-glass main-screen redesign. Root cause fixed and verified.
> Branch: `feature/transfer-page` (working from `E:/Software Projects/shotlink`)

## What's In Progress

- Nothing actively in flight. The **liquid-glass main-screen redesign** is **IMPLEMENTATION COMPLETE** (Phases 1–7 plus motion, regression, polish). The **button-dead bug** that followed the redesign is **FIXED and VERIFIED**.
- **Resolve `.drb` export is DEFERRED for now** — implementation complete and tested; manual Resolve import verification is parked. Do not pick up unless the user asks.

## Current State

- **BUG FIXED (2026-11-10):** All four Link-page buttons (Add Video Files…, Refresh, + Add Shot, Edit Shot) and every other pane button were dead after the redesign. Root cause was NOT the button wiring — all handlers/XAML were already correct. The title-bar drag handler `OnTitleBarPointerPressed()` (`src/Shotlink.Desktop/MainWindow.axaml.cs:437`) called `BeginMoveDrag(e)` on every left-button press in the content area, capturing the pointer into a drag session and stealing clicks from child controls' routed events (this also made listbox selection highlight linger). Fix: added `IsOverInteractiveControl()` to skip drag over interactive controls (button, MenuItem, TabItem, TextBox, Slider, CheckBox, RadioButton, ToggleButton, ComboBox, ScrollViewer, Thumb) — it matches the clickable children but NOT the `Menu` container, so the left title-bar column still drags. Added `using Avalonia.Controls.Primitives;`. Build clean (0 warnings/0 errors); all three behaviors verified working. Temporary diagnostic code removed.
- Liquid-glass redesign complete: all three pages, title bar, tab strip, glass controls, window-open motion. Plan at [`plans/liquid-glass-main-screen.md`](plans/liquid-glass-main-screen.md).

## Recent Decisions

- **Export model:** shots become bins and linked files become clips; no timeline or sequence is exported. `ExportQuery`, `ExportableShot`, and `ExportableClip` provide ordered shots/clips and resolved media paths.
- **Native `.drb` strategy:** clone the supplied Resolve-authored ZIP/XML template and preserve opaque fields. See `plans/resolve-drb-export.md`.
- **`.drb` compatibility:** the embedded template targets DaVinci Resolve 21.1.1. Do not claim support for other Resolve versions without separate templates and import validation.
- **Liquid-glass approach:** Route A (native Avalonia primitives only — `TransparencyLevelHint="AcrylicBlur"` + `ExperimentalAcrylicBorder` with `ExperimentalAcrylicMaterial`, `BackgroundSource="Digger"`). Route B (`Fluid.Avalonia.Acrylic` NuGet) only with explicit approval — project rules forbid new dependencies without consent. See `plans/liquid-glass-main-screen.md` §2.
- **Redesign scope:** Desktop visual layer only. `Shotlink.Core` and `tests/` must NOT change. All ViewModels, entities, services, DI, converters, and `*.axaml.cs` event handlers stay intact.

## Landmines

- **Core must not reference Avalonia.** Keep UI changes in `src/Shotlink.Desktop/`. ViewModels stay in `Shotlink.Core.ViewModels`.
- **Database lifetime:** `DbContextOptions<ProductionContext>` may be singleton, but use a short-lived `ProductionContext` per operation.
- **SQLite initialization:** use migrations (`MigrateAsync`/test `Migrate()`), never `EnsureCreated`.
- **FileEntry identity:** Guid matched by normalized absolute path (`Path.GetFullPath`); re-scanning updates the row in place and preserves its Guid.
- **Delete semantics:** `Shot -> ShotClip` cascades; `FileEntry -> ShotClip` is Restrict (delete linked clips explicitly, don't rely on cascade).
- **Glass backdrop:** guard with `ActualTransparencyLevel` at runtime; on Linux/macOS it degrades. Set glass `ExperimentalAcrylicBorder.IsHitTestVisible="False"` so decorative layers never block clicks.
- **Font loading:** fonts resolve via `avares://` URIs in `FontFamily` resources; add TTFs under `src/Shotlink.Desktop/Assets/Fonts/` (already globbed by `Assets\**`).
- **Resolve template:** `ResolveDrbTemplateProvider.KnownPaths` must match the five actual embedded template entries.
- **Payload codec:** do not raw-replace bytes in the compressed `.drb`. Decompress Zstandard payload, update path/name TLV fields and UTF-8 lengths, recompress, update outer length.
- **Avalonia export dropdown:** use `MenuFlyout`, not `ContextMenu` (AVLN3000).
- **Title-bar drag handler:** `OnTitleBarPointerPressed()` is a *tunneling* `PointerPressed` handler. Never call `BeginMoveDrag(e)` over an interactive control — it captures the pointer and swallows the control's routed events (button click, listbox selection). Only empty title-bar chrome should drag; use `IsOverInteractiveControl()` to skip drag over controls, but match the clickable children, NOT the `Menu` container itself.

## Resume Here

1. Nothing required — the redesign and the button-dead fix are complete and verified.
2. **Open questions (plans §8) remain UNRESOLVED** — no user approval was given. Bundled fonts (Phase 4) and dialog glass parity (Phase 9) were therefore scoped out; the app uses existing system fonts and leaves dialogs untouched. The 4 questions still stand if the user wants to revisit them.
3. **Test failures are a permissions issue, not a code bug.** Every failing test throws `UnauthorizedAccessException` from `System.IO.Directory.CreateTempSubdirectory` (tests create temp DBs in `%TEMP%`, which is blocked in this sandbox). The passing tests are the ones that don't touch temp files. This is expected for this environment; the tests pass on a normal machine.
4. **`.drb` export is deferred** — do not work on it unless the user reopens it. If asked to verify later, manually import an app-generated `.drb` into Resolve 21.1.1 and report any import/hierarchy/media-link issue; if it fails, use the Resolve-generated template + test coverage in `plans/resolve-drb-export.md` to isolate the archive difference.

## Completed

- Page navigation, Shot page editor, CSV import, Transfer page, JSON bin manifest, folder-tree export, and native clip drag-and-drop are implemented.
- Resolve `.drb` reverse engineering and fixture validation informed the template-based exporter.
- Main-screen liquid-glass redesign is **fully implemented** (`plans/liquid-glass-main-screen.md`, Phases 1–13 minus the font/dialog scope items that need approval). Glass controls (`GlassCard`, `GlassPanel`), window backdrop with prism orbs, glass title bar, active-tab glass styling, and the staggered window-open fade-in are all in place.
- The Link-page button-dead bug is fixed (see Current State) with `IsOverInteractiveControl()` in `MainWindow.axaml.cs:445`.
- Verification: `dotnet build Shotlink.slnx` succeeds with 0 warnings and 0 errors. `dotnet test` shows 91/197 passing here — the 106 failures are all `UnauthorizedAccessException` on `%TEMP%` directory creation (blocked in this sandbox), unrelated to these changes.

## Environment & Setup

- .NET 10, EF Core 9 (SQLite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`). Tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- SQLite native patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` in the Core project file.
- EF migrations use `dotnet-ef`; the repository reports version 10.0.13 installed.
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; initialized lazily through `MigrateAsync`.
- Repo uses git worktrees (`.worktreeinclude` present); file states can shift between worktrees.
