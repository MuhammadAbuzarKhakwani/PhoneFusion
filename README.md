# PhoneFusion

Use an Android phone from a Windows laptop as a window on the desktop. Operating Systems semester project.
Scope: `docs/PhoneFusion - Scope and Feature Specification.pdf`. Plan: `docs/DEVELOPMENT_PLAN.md`.

## Build and run

Needs the .NET 10 SDK on Windows 10 or 11.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\fetch-engine.ps1   # once: downloads and verifies scrcpy 5.2
dotnet test desktop\PhoneFusion.slnx
dotnet run --project desktop\PhoneFusion.App
```

PhoneFusion starts in the notification area. With a phone plugged in and USB debugging allowed,
press **Ctrl+Alt+P** or click the tray icon to open the phone.

## Package for another computer

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 0.1.0
```

Writes `dist\PhoneFusion-<version>-win-x64\` and the same as a zip: the app with its own .NET runtime, the engine,
the two Android packages (taken from `android\*\build\outputs`; the script does not run Gradle), licences, a
"Read me first" for the person receiving it, and per-user install and uninstall scripts. Nothing has to be
installed on the target computer. The script builds in `dist\_build`, so it can run while a development copy is
in use, refuses to zip if it finds the developer's phone serial, addresses or account names in any file, and
starts the packaged app once with `--preflight` to confirm it finds its own engine and phone packages.

`PhoneFusion.exe --preflight[=file]` writes the start-up checks to a text file and exits. It takes no one-copy
lock and starts no ADB. What is tested and what is only expected to work: `docs/COMPATIBILITY.md`.

## Layout

| Folder | Contents |
|---|---|
| `desktop/PhoneFusion.Core` | Session supervisor (OS1): job object, child processes, restart policy, private ADB server, engine launch |
| `desktop/PhoneFusion.Protocol` | PhoneFusion Protocol: framing, control connection with handshake and heartbeats |
| `proto/` | Protocol schema shared by the Windows and Android sides |
| `desktop/PhoneFusion.Transfer` | OS core for transfers: bounded buffers (OS4), buffer pool (OS5), scheduler with four policies (OS3), read-hash-send pipeline, file channel (sender and receiver with checksums, flow control and resume), block cache with FIFO, LRU and Clock replacement, lock manager with ordering and deadlock detection (OS7) |
| `desktop/PhoneFusion.Experiments` | Experiment runner: `e10` (scheduling policies), `e11` (cache replacement, buffer pool), `race` (race condition with and without the guard), `deadlock` (prevention and detection), `e5-loopback` (large-file transfer over loopback) |
| `desktop/PhoneFusion.App` | Tray host, hotkey, status window |
| `desktop/PhoneFusion.Tests` | Unit tests and a real-engine integration test |
| `engine/` | Pinned scrcpy release, unmodified (Apache 2.0), fetched by script |
| `android/core` | Kotlin: protocol framing, generated protobuf classes, kernel-statistics parsers (tested on the JVM) |
| `android/agent` | Statistics agent (OS2), run as the shell user with app_process |
| `android/app` | PhoneFusion Companion: foreground service and control server |
| `compat/` | Test devices and what was observed on each |
| `packaging/` | What goes into the release package beside the program: the end user's read-me, starters, install scripts, licence texts |
| `experiments/` | Raw results (CSV) and tuning scripts |

## Third-party software

The mirroring engine is [scrcpy](https://github.com/Genymobile/scrcpy) by Genymobile, Apache License 2.0,
shipped unmodified together with ADB, FFmpeg and SDL exactly as in its release. PhoneFusion starts and
supervises it as a child process; it does not modify or reimplement it.
