# Security policy

Shotlink 1.0 is in release preparation. A supported public release and a private reporting channel have not yet been confirmed by the maintainer.

## Report privately

On the official repository, use **Security → Report a vulnerability** if private vulnerability reporting is enabled. Do not include sensitive details in public issues, discussions or pull requests. If the private option is unavailable, wait for the maintainer to provide a verified private contact before sending details.

Include the Shotlink version or commit, Windows version, steps to reproduce, expected and observed behavior, and whether project or media files changed. Use synthetic files and remove client names, personal paths, credentials and private notes. Agree on a private transfer method before sharing files.

The maintainer will confirm response targets when the public release is approved.

## Handling project data

Projects contain notes, paths and media metadata. Media remains separate. Review requested media locations when opening a received project; you can decline access and inspect the shot list. Review JSON exports and logs before sharing. The sharing preset omits notes and external absolute paths, but retains shot names and clip filenames.

Logs may be written to `%LOCALAPPDATA%\Shotlink\logs`; recent project history is stored under `%APPDATA%\Shotlink`. FFprobe is optional and runs from the configured executable path or an absolute directory on `PATH`. Preview uses LibVLC. Avoid opening unfamiliar projects or media on your normal workstation.

Obtain builds from the official release page and compare the SHA-256 checksum with the one published for that release before running them. Version 1.0 has no trusted publisher signature. If verification information is unavailable or does not match, wait for the maintainer to confirm the build.
