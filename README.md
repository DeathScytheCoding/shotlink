<div align="center">

# Shotlink

### A clearer way to organize the footage behind every shot.

**Shotlink is a desktop video-production workspace for connecting media clips to the shots they belong to.** Keep footage organized, preserve useful technical metadata, and build a dependable foundation for edit-ready workflows.

[![.NET](https://img.shields.io/badge/.NET-desktop-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia UI](https://img.shields.io/badge/UI-Avalonia-8B44AC)](https://avaloniaui.net/)
[![SQLite](https://img.shields.io/badge/data-SQLite-003B57?logo=sqlite&logoColor=white)](https://www.sqlite.org/)
[![FFprobe](https://img.shields.io/badge/media-FFprobe-007808)](https://ffmpeg.org/ffprobe.html)

</div>

---

## The idea

Video projects quickly accumulate clips, takes, and versions. Finding the right piece of footage—and remembering which shot it belongs to—shouldn’t depend on folder names or memory.

Shotlink brings clips and named shots together in one organized desktop workspace. Scan media folders, inspect clip details, and link footage to the shots in your project. Keep those relationships and their metadata in a local SQLite database, ready to support the production workflow from media intake through edit handoff.

## What you can do

- **Organize footage around shots** — create named shots that reflect the structure of your production.
- **Bring in media from folders** — scan selected folders to discover video clips and add them to your library.
- **See useful clip details** — extract technical metadata from media with FFprobe.
- **Link clips to shots** — use drag and drop to associate footage with the right named shot.
- **Keep project information together** — store clip metadata, shot records, and their relationships in SQLite through Entity Framework Core.
- **Prepare for editorial handoff** — export an Edit Decision List (EDL) from the organized shot and clip data.

## A simple production workflow

1. **Create your shot list.** Add named shots to represent the scenes or coverage in your production.
2. **Scan your footage.** Point Shotlink to media folders and let FFprobe gather clip details.
3. **Connect clips and shots.** Drag clips onto the shots they belong to and build a structured view of your coverage.
4. **Keep everything in sync.** Shotlink stores the media information and clip-to-shot relationships in a SQLite database.
5. **Export for the edit.** Generate an EDL from your organized project to carry shot selections into editorial workflows.

## Designed for a focused desktop workflow

Shotlink is built as a cross-platform desktop application with **.NET** and **Avalonia UI**. Its data layer uses **SQLite** with **Entity Framework Core**, while **FFprobe** supplies technical information about video files. This combination keeps the workflow responsive and the project catalog portable and locally stored.

## Built around your footage

| Part of the workflow | How Shotlink helps |
| --- | --- |
| Shot organization | Create and manage clear, named shots |
| Media intake | Scan folders for video clips |
| Clip information | Extract technical details with FFprobe |
| Shot linking | Drag and drop clips onto shots |
| Project data | Store metadata and relationships in SQLite using EF Core |
| Editorial handoff | Export an EDL for downstream editing |

## Technology

- **Application:** .NET desktop
- **User interface:** Avalonia UI
- **Database:** SQLite
- **Data access:** Entity Framework Core
- **Media metadata:** FFprobe
- **Editorial exchange:** EDL export

## Project vision

Shotlink aims to make the relationship between footage and the planned edit easy to understand and maintain. By organizing media around named shots and preserving clip details alongside those links, it gives production teams a practical bridge between a folder of source footage and a structured editorial workflow.

---

<div align="center">

**Shotlink** · Organize the clips. Connect the shots. Keep the edit moving.

</div>
