# PhoneFusion

Use an Android phone from a Windows laptop as a window on the desktop. Operating Systems semester project.

On a Mac, an iPhone appears in a window with nothing to set up. Android and Windows have no built-in equivalent
that works for any phone on any PC: Microsoft's Phone Link mirrors the screen only on selected phone models, and
the open tool scrcpy mirrors any phone but is a bare command-line viewer. PhoneFusion builds the missing layer on
top of an unmodified scrcpy (supervision, wireless set-up, unlock, touch, a dashboard, sending files), and that
layer is made of operating-system mechanisms. `docs/apple-parity.md` compares the two feature by feature.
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

## OS concepts and where to see them

Everything here is read from the running app unless it says otherwise. Tray icon, **OS live views** (or the
tiles on the dashboard) opens four views, drawn four times a second:

| View | What it shows, live | Course topic |
|---|---|---|
| Scheduling | Files sent to the phone (**Send files to phone…**, or drop them on the window) share one link. A Gantt chart drawn from the real writes; measured response, waiting and turnaround time per file; pre-emptions marked. The recorded arrivals and sizes are replayed under FCFS, SJF, SRTF, Round Robin, priority with ageing, LJF and LRTF, and the policy with the lowest average wait is named, with its figures (simulated rows are labelled). One click switches policy | CPU scheduling (Labs 5, 6) |
| In parallel | The threads and the `adb exec-in` child process of every file in progress; the two bounded buffers per file filling and emptying; which stage is blocked; the fixed buffer pool. The buffers can be built from a monitor or from two semaphores and a mutex | Threads, producer-consumer, semaphores, monitors (Labs 7, 10); fixed-size allocation |
| Deadlock | The transfer path's two ranked locks and their wait-for graph (prevention by lock order, in force). A button makes two real threads deadlock with ordering off: the cycle is found on the real graph and one thread backs off; with ordering on the request is refused. Headed as a demonstration | Deadlock (Labs 7, 9) |
| Processes | PhoneFusion's children with PID, parent, priority class, affinity, CPU time and memory read back from Windows. Set a child's priority class or cores. End a child and see the exit code, the back-off delay, the new PID and the measured recovery time | Processes, wait and exit status (Labs 3, 4) |

**OS concepts** (tray) is the written record behind the views: for each concept the problem, the mechanism, the
files, the evidence and the lab, plus a lab-by-lab table that lists what is *not* used (Banker's algorithm, memory
fits, disk scheduling, and the block cache, which is replay only). **Guided tour** in the live window steps through
eight things to say and click. **Save OS report…** writes all of it, with the figures of the moment, to one HTML file.

`PhoneFusion.exe --os-preview` opens the same windows without a phone (stand-in child processes, files "sent" to a
temporary folder; a banner says so). `--os-preview-shots=<folder>` draws every page to PNG files.

Sending files: each file is written by its own `adb exec-in` process to `/sdcard/Download/PhoneFusion/` under a
temporary name, its SHA-256 is compared with `sha256sum` on the phone, and only then is it renamed. A name already
on the phone is never overwritten (`name (1).ext`). While the pointer is over the phone window, sending rests after
every chunk so that touches and video come first (`TransfersYieldToPhoneWindow` in the settings file).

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
