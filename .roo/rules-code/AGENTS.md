# Project Coding Rules (Non-Obvious Only)

- Never add an Avalonia reference to `Shotlink.Core`. If a ViewModel needs UI, keep the logic in Core and inject/ wire the UI in Desktop.
- Create a fresh `ProductionContext` per operation (`await using var context = new ProductionContext(_dbOptions)`). Never reuse a `DbContext` across calls or tasks — EF Core tracking/concurrency breaks.
- Distinguish existing vs. new entities before `SaveChanges`; `FileEntry` re-scans must update the existing row (Guid preserved) and never insert a duplicate.
- For `FileEntry` deletes, resolve linked `ShotClip` rows first — the relationship is `Restrict`, not cascade. `Shot` deletes DO cascade to `ShotClip`.
- Use `[RelayCommand]` / `[ObservableProperty]` (CommunityToolkit) for ViewModels; they derive from `ObservableObject` (`BaseViewModel`).
- Add EF migrations in `Shotlink.Core/Migrations/` via the migration tooling; never hand-roll schema edits that bypass `MigrateAsync`.
- `DbContextOptions<ProductionContext>` is registered as a singleton — pass it around, don't build a new `SqliteConnectionStringBuilder` per call.
