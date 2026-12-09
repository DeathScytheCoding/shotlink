<div align="center">

# Shotlink

### A clearer way to organize the footage behind every shot.

**Shotlink is a Windows desktop app that connects your shot list to the real media files that cover it.** See which shots still need footage, find clips in shot order, and hand off an organized record of your coverage.

</div>

---

## What Shotlink is (and is not)

Shotlink is an **organizer**. It bridges filming and editing: you keep a shot list, add the media files you shot, link clips to shots, and review what is still missing. It is **not** an editor and does not build timelines.

**Version 1.0 supports Windows only.** (Linux and other platforms are future work.)

## What you can do

- **Build a shot list** – create, edit, delete and reorder shots, or import them from a CSV (name, notes, minimum clips).
- **Add media** – add video files to a project; Shotlink reads duration, resolution and codec with FFprobe when available.
- **Link clips to shots** – a shot can have several clips. Shot status (Missing / Incomplete / Complete) follows the minimum clip count.
- **Find things** – search shots by name, notes or linked clip file name; filter by status or "has missing media"; search and filter media by linked/unlinked.
- **Recover from moved media** – *Relink Missing…* finds moved files by name, previews matches, and keeps all shot links.
- **Preview clips** in the built-in video player and open a clip's folder in Explorer.
- **Hand off** with the two supported exports (see below).

## The project file versus your media

A Shotlink project is a single **`.shotlink` file** (an SQLite database). It stores your **organization data**: shots, notes, clip links, and the **paths** and metadata of your media. It **does not contain the media itself** – your video files stay where they are. Moving or deleting a media file does not change the project, but the clip will show as missing until you relink it.

Application state such as the recent-projects list is stored separately in `%APPDATA%\Shotlink\recent-projects.json`, never inside a project.

## Safe backups

Back up the two things separately:

1. **The project file.** Close Shotlink (or use *Save*), then copy the `.shotlink` file somewhere safe. It is one file; copying it while the app is saving is not recommended.
2. **Your media.** Back up your footage with your normal media workflow. Shotlink never copies, moves or deletes source media (except the optional *Copy to Folders* export, which copies).

To restore: put the media back (same paths if possible), open the backed-up `.shotlink`, and use *Relink Missing…* for anything that moved.

## Exports

There are two different export workflows. **Neither creates a native editing timeline** (no EDL, XML or AAF in v1.0).

| Export | What it produces | Use it for |
| --- | --- | --- |
| **Shotlink Bin Manifest (.json)** | A human-readable, scriptable record of shots, their clips, paths and metadata. Media is referenced, not copied. | Scripts, spreadsheets, handoff notes. See [the manifest schema](docs/manifest-schema.md). |
| **Copy to Folders** | A folder tree with one subfolder per shot containing copies of its linked media. | Giving an editor media already sorted by shot. See [Copy to Folders](docs/copy-to-folders.md). |

Both follow the shot order you set in the app.

## FFprobe

Shotlink reads technical metadata with **FFprobe**, which is **not bundled** with v1.0. See [FFprobe setup](docs/ffprobe.md). Without it, files are still added and linked, but duration, resolution and codec are blank.

## Technology

.NET 10, Avalonia UI, SQLite with Entity Framework Core, FFprobe, LibVLC (preview player).

## Building

```
dotnet build Shotlink.slnx
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj
dotnet run --project src/Shotlink.Desktop
```

---

<div align="center">

**Shotlink** · Organize the clips. Connect the shots. Keep the edit moving.

</div>
