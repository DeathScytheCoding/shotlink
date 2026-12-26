# Shotlink — Lessons

> What hurt while working here, so no agent has to learn it twice.

## Landmines

- Published GitHub releases are immutable. Attach every file to a draft and check it before publishing.
- Never squash a pull request that holds a tagged commit; the tag would point outside `main`.
- `FileEntry` rows cannot be deleted while clips link to them (delete behaviour is Restrict).

## Pitfalls and workarounds

- In a Linux container, `global.json` pins an SDK that may not be downloadable. Install `dotnet-sdk-10.0` from apt and
  run `dotnet` from another folder with absolute project paths.
- Building the solution on Linux needs `-p:EnableWindowsTargeting=true`.

- A team-managed Jira Scrum board shows only issues in a started sprint.
- Jira issues are created as Proposed; set the status with a transition afterwards.

## Dead ends (don't retry)

- none yet
