# Project Documentation Rules (Non-Obvious Only)

## Entity vs Model Types
"src/Shotlink.Core/Entities/" contains the EF Core entities, while "src/Shotlink.Core/Models/" contains placeholder types for future functionality. The actual EF entity is `Shotlink.Core.Entities.Shot`, not the Models version. Don't conflate them in tests or documentation.

## ViewModels Location
ViewModels receive context options and create a new `ProductionContext` for each operation, typically using:
```csharp
await using var context = new ProductionContext(_dbOptions);
```

Preserve the short-lived DbContext pattern. Do not share a DbContext instance across unrelated operations or concurrent tasks.

## FileEntry Identity Rules
- FileEntry has a stable Guid matched using the normalized absolute file path, currently based on `Path.GetFullPath`.
- Re-scanning a file should find the existing FileEntry, update it in place, and preserve its Guid.
- Paths are used to locate files and match existing records; they must not replace database IDs as identities.
- Preserve the current path-comparison and normalization behavior unless a change is explicitly required.

## Database Schema Changes
**FileEntry identity rules are critical:**
- FileEntry has a stable Guid matched using the normalized absolute file path, currently based on `Path.GetFullPath`.
- Re-scanning a file should find the existing FileEntry, update it in place, and preserve its Guid.
- Paths are used to locate files and match existing records; they must not replace database IDs as identities.
- Preserve the current path-comparison and normalization behavior unless a change is explicitly required.

## Services and Dependency Injection
`FileScannerService` implements `IFileScannerService` and is intended to be stateless and registered as a singleton.

Its known behavior:
- Recursively scans a selected folder for video files with the extensions `.mp4`, `.mov`, `.mxf`, `.avi`, `.mkv`, `.webm`, and `.m4v`.
- Skips reparse points, including symlinks and junctions, to avoid traversal loops.
- Reads filesystem metadata through `FileInfo`.
- Retrieves media duration, dimensions, and codec through an external `ffprobe` process, using JSON output and the first video stream.
- Locates ffprobe through `FFPROBE_PATH`, then `PATH`.
- Uses a 30-second per-file timeout.
- A per-file metadata failure returns null metadata and must not abort the entire scan.

The `AddShotlinkCore()` registration method is known to register `DbContextOptions<ProductionContext>` as a singleton and `IFileScannerService` as a singleton. `App.Services` is the static `IServiceProvider`.

ViewModels receive the context options and create a new `ProductionContext` for each operation, typically using:

```csharp
await using var context = new ProductionContext(_dbOptions);
```

Preserve the short-lived DbContext pattern. Do not share a DbContext instance across unrelated operations or concurrent tasks.
