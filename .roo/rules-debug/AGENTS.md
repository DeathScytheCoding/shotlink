# Project Debug Rules (Non-Obvious Only)

## Webview Dev Tools Access
Webview dev tools accessed via Command Palette > "Developer: Open Webview Developer Tools" (not F12).

## IPC Message Handling
IPC messages fail silently if not wrapped in try/catch in `src/Shotlink.Core/Services/FileScannerService.cs`.

## Production Build Requirements
Production builds require proper manifest configuration; missing `app.manifest` entries can cause platform-specific issues.

## Database Migrations
Database migrations must run from the correct package directory, not root. Use scoped contexts per operation to avoid connection pooling issues.

## Extension Logs Location
Extension logs only visible in "Extension Host" output channel, not Debug Console.
