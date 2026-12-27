---
name: try-windows-app
description: Build and open the Windows Pickup Lab app with a separate test library, so the real library can't be touched. Use when someone wants to run, try, see or test their change on a Windows PC.
---

# Try the Windows app safely

Needs Windows and the .NET 10 SDK. From the repo folder:

    powershell -ExecutionPolicy Bypass -File windows/build/try-app.ps1

It builds the app and opens it with its own test library in `%LOCALAPPDATA%\PickupLabTest`. The built-in sample pickups
are there. Add `-Section reports` (or `library`, `compare`, `batch`…) to open on a page, if that page exists.

- **Never start `PickupLab.exe` or `dotnet run` directly:** that opens the person's real library.
- If Pickup Lab is already open, leave it alone. If the build can't replace a file because an earlier test copy is still
  open, ask the person to close that window.
- Leave the Tonefinder's address blank unless the person asks to test with the real device. Starting a measurement or
  deleting a file on it is always their click, not yours.
- Tell the person exactly what to click and what they should see. Then ask what happened. Report it as tested only if
  they, or you, saw it work.
