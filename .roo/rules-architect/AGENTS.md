# Project Architecture Rules (Non-Obvious Only)

- Core is strictly UI-independent; Desktop is the only Avalonia project. Any new Core type must not depend on Avalonia.
- Persistence uses short-lived `DbContext` instances created from a shared singleton `DbContextOptions<ProductionContext>`; the DB is lazily initialized via `MigrateAsync` (not at startup).
- `FileEntry` identity is decoupled from filesystem location via a stable Guid matched by normalized absolute path — the schema stores the path as a match key, not as identity.
- Relationship delete semantics are intentionally asymmetric: `Shot -> ShotClip` cascades; `FileEntry -> ShotClip` is `Restrict` (to preserve unrelated clips when a file is removed).
- Services (`FileScannerService`, etc.) are stateless singletons; ViewModels are composition roots resolved from DI.
