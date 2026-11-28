# V1-06 Preserve and edit shot order

Users reorder shots by clicking up/down arrows on each row; the same order persists after reopening and appears in both exports (JSON manifest + Resolve `.drb`). "Copy to Folders" is a per-clip folder tree ordered by shot order as well.

## Acceptance criteria

1. Every shot row in the shot list shows an **up arrow** and a **down arrow**.
2. The **top** shot's up arrow is disabled (it cannot move up).
3. The **bottom** shot's down arrow is disabled (it cannot move down).
4. Arrows appear on **every page's shot list** (Shot, Link, Transfer) — because all three bind the same shared [`ShotListPane`](../src/Shotlink.Desktop/Views/ShotListPane.axaml), one change covers all three.
5. Moving a shot up/down swaps it with its neighbor in the **in-memory list** and **persists** the new order.
6. After reopening the project, shots appear in the user's reordered sequence.
7. Both exports emit bins/folders in the user's shot order (not creation order).
8. Reordering does not disturb linked clips, statuses, search filters, or selection.

---

## The core problem (why this is more than UI)

Shots currently have **no order column**. Ordering comes from `CreatedAt`:

- [`ShotListViewModel.LoadShotsAsync`](../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:272) loads `.OrderBy(s => s.CreatedAt)`.
- [`ExportQuery.LoadShotsAsync`](../src/Shotlink.Core/Projects/Export/ExportQuery.cs:47) loads `.OrderBy(s => s.CreatedAt)` and assigns `Order = order` as a **running index** (0, 1, 2…) over that list — so `Order` is currently meaningless and derived, not stored.

To persist a user-chosen order we must **add a real `Order` column to `Shot`** and add an EF Core migration. This is a DB schema change, so it follows the project's migration discipline (see Landmines).

---

## Landmines (read before implementing)

- **Migrations, not `EnsureCreated`.** [`DatabaseService.InitializeAsync`](../src/Shotlink.Core/Database/DatabaseService.cs:41) uses `MigrateAsync()`. Adding a column = a new migration. Tests apply schema via `context.Database.Migrate()` (e.g. [`TestDatabase`](../tests/Shotlink.Tests/Helpers/TestDatabase.cs:43), [`ExportQueryTests`](../tests/Shotlink.Tests/Projects/Export/ExportQueryTests.cs:51)), so a new migration is present in tests too.
- **`Order` is already a reserved column name on `ShotClip`.** The `Shot` table gains its own `Order` — distinct from `ShotClips.Order` (per-clip order, already used in [`ExportQuery`](../src/Shotlink.Core/Projects/Export/ExportQuery.cs:61) and [`ClipFolderExporter`](../src/Shotlink.Core/Projects/ClipFolderExporter.cs:110)). Keep them conceptually separate.
- **`Shot` constructor auto-sets `CreatedAt`.** New shots need an initial `Order` (see seeding below).
- **`ShotItemViewModel` holds no order today.** The row's display order is the order of the `Shots`/`FilteredShots` collections. Reorder logic must update both the collection order and the DB.
- **Core must not reference Avalonia.** Arrow *commands* live in Core ViewModels; arrow *rendering/enablement* lives in the Desktop XAML template.
- **`ExportableShot.Order` is currently a running index.** After this change it should reflect the stored `Shot.Order`.
- **`ClipFolderExporter` bypasses `ExportQuery`.** It loads shots directly with `.OrderBy(s => s.Id)` ([`ClipFolderExporter.cs:90`](../src/Shotlink.Core/Projects/ClipFolderExporter.cs:90)). To keep "Copy to Folders" in shot order, this must switch to the persisted order too.

---

## Implementation plan

### Step 1 — Entity + migration (Core)

1. Add `public int Order { get; set; }` to [`Shot`](../src/Shotlink.Core/Entities/Shot.cs). Place it after `CreatedAt`.
2. Generate a migration with `dotnet-ef migrations add 005_Shot_Order` (from `src/Shotlink.Core`, matching the existing `dotnet-ef` workflow).
3. Migration `Up`: `AddColumn<Order>("INTEGER", notNull: true)` on `Shots`. **Seed existing rows** so the column is not null: set `Order = row_number` over `CreatedAt` ascending (stable baseline = current behavior). In SQLite:
   ```sql
   -- inside Up(), after AddColumn:
   migrationBuilder.Sql(
     "UPDATE Shots SET Order = (SELECT COUNT(*) FROM Shots AS o WHERE o.CreatedAt < Shots.CreatedAt) WHERE ...");
   ```
   A simpler, robust seed: add the column, then run a windowed update ordered by `CreatedAt` assigning 0..N-1. Because SQLite's `UPDATE ... ROW_NUMBER()` support varies, prefer a **C# seed**: open a context, read shots ordered by `CreatedAt`, assign `Order = index`, `SaveChangesAsync()`. Keep it in the migration's `Up` via a small custom `Migration` subclass, or — matching the codebase style — do it in a tiny post-migration hook. **Confirm the cleanest approach with the user; a C#-based seed inside the migration is the safest cross-version choice.**
4. Migration `Down`: drop the column.

### Step 2 — Load in stored order (ShotListViewModel)

- In [`LoadShotsAsync`](../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:272): replace `.OrderBy(s => s.CreatedAt)` with `.OrderBy(s => s.Order)`.
- Update the `SearchShots()` doc comment ("stored order (CreatedAt)" → "stored order (Order)").
- The `Shots`/`FilteredShots` collections are already rebuilt in query order, so rows now appear in persisted order automatically.

### Step 3 — Reorder commands (ShotListViewModel)

Add two `[RelayCommand]` methods that swap `Shot.Order` between a shot and its neighbor:

```csharp
[RelayCommand]
public async Task MoveShotAsync(Guid shotId, int delta)  // delta = -1 up, +1 down
{
    // 1. Find the shot and its neighbor in the ordered Shots collection.
    // 2. Reject if neighbor is null (top with delta -1, bottom with delta +1).
    // 3. In DB: read both shots (tracked), swap their Order values, SaveChangesAsync.
    // 4. Swap the two ShotItemViewModels in Shots (and re-run SearchShots()).
    // 5. Mark project dirty; keep a selection when sensible.
}
```

- `CanMoveShotAsync(shotId, delta)` returns false when the neighbor doesn't exist — this is what **disables** the top up-arrow and bottom down-arrow.
- Swap the two in-memory rows by position so the ListBox re-renders in the new order.
- Use a short-lived `ProductionContext` per call (existing pattern). Do not share a context across calls.

### Step 4 — Exports use persisted order (Core)

- [`ExportQuery.LoadShotsAsync`](../src/Shotlink.Core/Projects/Export/ExportQuery.cs:47): change `.OrderBy(s => s.CreatedAt)` → `.OrderBy(s => s.Order)`. The `order` running index can stay (or be replaced by `shot.Order`) — the **list order** is what the exporters render.
- [`ClipFolderExporter.ExportAsync`](../src/Shotlink.Core/Projects/ClipFolderExporter.cs:90): change `.OrderBy(s => s.Id)` → `.OrderBy(s => s.Order)` so "Copy to Folders" matches.

### Step 5 — Arrow UI (Desktop — ShotListPane)

Add up/down buttons inside the [`DataTemplate`](../src/Shotlink.Desktop/Views/ShotListPane.axaml:42) for `ShotItemViewModel`. Two options; pick one with the user:

- **Option A (recommended, MVVM-clean):** expose per-row `CanMoveUp`/`CanMoveDown` on `ShotItemViewModel` (derived from the parent's reorder logic) and bind `IsEnabled="{Binding CanMoveUp}"` / `IsEnabled="{Binding CanMoveDown}"` with `Click` handlers calling the parent command. This keeps enablement reactive and testable.
- **Option B (code-behind):** mirror the existing per-clip unlink pattern in [`ShotListPane.axaml.cs`](../src/Shotlink.Desktop/Views/ShotListPane.axaml.cs) — walk the visual tree to find the `ShotItemViewModel`, then call `MoveShotAsync`. Simpler but less declarative.

Render two small buttons (up/down glyphs) per row, e.g. next to the clip count. Use existing `ToolTip.Tip` convention. The `IsEnabled` binding handles the disabled-endpoint behavior; no manual "top/bottom" logic in XAML.

### Step 6 — Tests (Core + Desktop)

Core (xUnit, using `TestDatabase` + `ProductionContext`):

- `MoveShotAsync_SwapsOrder_AndPersists`: seed 3 shots, move middle up, reload, assert DB order changed.
- `MoveShotAsync_TopUp_IsRejected`: move top shot up → no order change, returns failure.
- `MoveShotAsync_BottomDown_IsRejected`: move bottom shot down → no order change.
- `LoadShotsAsync_UsesStoredOrder`: seed out-of-order shots, assert `Shots` loads in `Order`.
- `ExportQuery_UsesStoredOrder`: seed out-of-order shots, assert `ExportableShot` list is in `Order`.
- `ClipFolderExporter_UsesStoredOrder`: seed out-of-order shots, assert folder order.

Desktop (if Option A): `ShotItemViewModel.CanMoveUp/CanMoveDown` reflect neighbor existence.

### Step 7 — Update docs / roadmap

- Update kanban row V1-06 text to match new acceptance criteria.
- Update roadmap V1-06 status → Implemented (date).
- Update `ShotItemViewModel` / `ShotListViewModel` XML docs where order is referenced.

---

## Verification

1. `dotnet build Shotlink.slnx` — clean.
2. `dotnet test` — full suite green (new + existing tests).
3. Manual: open app, create 4 shots, reorder via arrows, verify top up-arrow and bottom down-arrow are disabled, close/reopen project, verify order persists, run both exports, verify bin/folder order matches.

---

## Open questions for the user

1. **Arrow rendering approach:** Option A (per-row `CanMoveUp/CanMoveDown` bound in XAML) or Option B (code-behind command calls)? Option A is recommended.
2. **Migration seed strategy:** For existing databases, seed `Order` from `CreatedAt` order. Confirm this baseline is acceptable (it preserves current visual order on upgrade).
3. **Keyboard shortcuts:** FUT-05 plans arrow-key/shortcut shot movement. Should V1-06 wire the up/down arrows to also respond to keyboard shortcuts, or leave that for FUT-05?
4. **Arrow placement:** next to the clip-count/status badge (current plan), or as a dedicated control row above the shot name?
