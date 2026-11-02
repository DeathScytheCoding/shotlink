# Project Documentation Rules (Non-Obvious Only)

- `Shotlink.Core` is the UI-independent layer (Entities, Services, ViewModels, Models, Database, Logging, DI); `Shotlink.Desktop` is the Avalonia UI that references Core. `Shotlink.Tests` is the xUnit suite.
- `Shotlink.Core.Models.Shot` / `ShotList` are placeholder types, not EF entities — the real entity is `Shotlink.Core.Entities.Shot`.
- `IShotListService` may exist as an interface without an implementation; verify before assuming an implementation exists.
- The `.slnx` solution (not `.sln`) drives the build; `src/` and `tests/` are the two top-level groups.
