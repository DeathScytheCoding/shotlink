# Project Debug Rules (Non-Obvious Only)

- App logs go to a timestamped file in `logs/` beside the executable plus the Debug provider; check the log file for errors that never surface in the terminal.
- `FileScannerService` calls an external `ffprobe` process; set `FFPROBE_PATH` or put `ffprobe` on `PATH`. Test failures around metadata usually mean ffprobe isn't resolvable — use `FakeFfprobe` (`.bat` on Windows) to stub it.
- SQLite "database is locked" / "table already exists" errors almost always mean a `DbContext` is being shared or `EnsureCreated` is mixed with the migration pipeline.
- `ShotListViewModel.DbOptions` clears its `Shots` collection whenever the store changes, so a stale/empty list often means a project-store swap isn't wired (production options vs. active project options).
- Avalonia launcher modal (`LauncherModal`) is shown via `Dispatcher.UIThread.Post` — blocking the init callback with a synchronous DB call deadlocks the UI.
