# PhoneFusion

**Your Android phone, in a window on your Windows laptop.** Click it, type on it, swipe it with the touchpad, hear it, send files to it. Plug the cable in once, and after that it connects over Wi-Fi.

![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![Android 8+](https://img.shields.io/badge/Android-8%2B-3DDC84)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
![Kotlin](https://img.shields.io/badge/Kotlin-phone%20side-7F52FF)
![Status: early](https://img.shields.io/badge/status-early%20%2F%20student%20project-orange)

![PhoneFusion's live OS monitor, connected to a phone over Wi-Fi](docs/images/os-monitor.png)

On a Mac, an iPhone simply appears in a window. On Windows, Microsoft's Phone Link mirrors the screen only on selected phones, and [scrcpy](https://github.com/Genymobile/scrcpy) mirrors almost any phone but is a command-line viewer. PhoneFusion builds the missing layer on top of an unmodified scrcpy.

It is also an **operating systems project you can watch working**. Process supervision, CPU scheduling, bounded buffers and deadlock prevention do real jobs inside the app, and it draws them live.

[Capabilities](#capabilities) · [Quick start](#quick-start) · [Inside the OS](#watch-the-operating-system-ideas-work) · [Limitations](#limitations) · [Roadmap](#roadmap) · [Contributing](#contributing)

## Capabilities

| | What you get |
|---|---|
| **Screen and control** | The phone in a resizable window, with mouse and keyboard. Open it with **Ctrl+Alt+P** |
| **Touchpad swipes** | Two-finger movement on the touchpad becomes a finger swipe on the phone |
| **Wireless** | After one cable connection the session moves to Wi-Fi by itself, or to the phone's own hotspot |
| **Sound** | Play the phone's sound on the laptop, or leave it on the phone |
| **Camera** | The phone's front or back camera in a laptop window |
| **Fingerprint unlock** | Windows Hello releases your encrypted PIN and PhoneFusion types it on the phone. Off until you set it up |
| **Send files** | Drop files on the window. Each one is checked with SHA-256, and nothing on the phone is overwritten |
| **Self-recovery** | If the mirror crashes or the cable is re-plugged, the window comes back |
| **Live dashboard** | The phone's processor, memory, battery and processes |

No account, and nothing is sent to the internet: PhoneFusion talks only to your phone.

### Measured on the test phone

| | Result |
|---|---|
| Touch to visible change | 75 ms by cable, 84 ms over Wi-Fi (medians) |
| Mirror process killed to a new one running | 427 ms in one recorded run; window visible again in about 2 s |
| Opening the phone to the first frame | About 1.2 s |

These come from one phone and one laptop. Details are in [compat/devices.md](compat/devices.md).

## Quick start

There is no ready-made download yet, so for now you build it from source.

**You need** 64-bit Windows 10 (2004 or later) or 11, the [.NET 10 SDK](https://dotnet.microsoft.com/download), an Android phone and a USB cable that carries data.

**1. Get the code and the mirroring engine**

```powershell
git clone https://github.com/MuhammadAbuzarKhakwani/PhoneFusion.git
cd PhoneFusion
powershell -ExecutionPolicy Bypass -File scripts\fetch-engine.ps1   # downloads and verifies scrcpy 5.2
```

**2. Build the phone-side programs.** These are used for swipes, the dashboard and fingerprint unlock. The script installs a JDK and the Android SDK for your user only, then prints the build commands to run.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-android-tools.ps1 -AcceptLicenses
```

`-AcceptLicenses` accepts Google's Android SDK licence terms.

**3. Prepare the phone, once.** In Settings, About phone, tap **Build number** seven times. In Developer options, switch on **USB debugging**. Plug the phone in and tap **Allow**. Some makers need an extra switch: see the [user guide](packaging/Read%20me%20first.txt).

**4. Run it**

```powershell
dotnet run --project desktop\PhoneFusion.App
```

PhoneFusion starts in the notification area. Press **Ctrl+Alt+P** to open the phone.

**No phone at hand?** This opens the OS views with stand-in processes, and a banner says so:

```powershell
dotnet run --project desktop\PhoneFusion.App -- --os-preview
```

## Watch the operating system ideas work

Files sent to the phone share one link, so the link is treated as the processor and each file as a process. Below, a small file really does overtake a large one:

![Gantt chart of four files sent under shortest remaining time first](docs/images/scheduling.png)

| View | What it shows, live |
|---|---|
| **Scheduling** | A Gantt chart of the real writes, with response, waiting and turnaround times. Switch between FCFS, SJF, SRTF, Round Robin, priority with ageing, LJF and LRTF, and compare them on the same files |
| **In parallel** | Threads, bounded buffers filling and emptying, which stage is blocked, and the fixed buffer pool. Buffers are built from a monitor or from semaphores |
| **Deadlock** | Prevention by lock order in the app, plus a demonstration in which two real threads deadlock, are detected and recover |
| **Processes** | Every child with its PID, priority, cores and memory. End one and watch it come back |

<details>
<summary><b>More screenshots</b></summary>

**In parallel:** the reader and hash threads blocked on full buffers

![Bounded buffers and buffer pool](docs/images/in-parallel.png)

**Processes:** the mirror was terminated and restarted in 0.43 s

![Process supervision and recovery](docs/images/recovery.png)

</details>

A guided tour in the app explains each view, and **Save OS report…** writes it all to one HTML file. Topics that are *not* used, such as the Banker's algorithm, are listed openly in the app.

## How it works

```mermaid
flowchart LR
  subgraph PC["Windows laptop"]
    A["PhoneFusion<br/>supervisor and scheduler"] --> B["adb server"]
    A --> C["mirror (scrcpy)"]
    A --> D["touch"]
    A --> E["statistics agent link"]
    A --> F["one process per file"]
  end
  subgraph PH["Android phone"]
    G["screen server"]
    H["touch injector"]
    I["statistics agent"]
    J["Download/PhoneFusion"]
    K["companion app"]
  end
  C <-->|"USB or Wi-Fi"| G
  D --> H
  E --> I
  F --> J
  A <-->|"heartbeat"| K
```

Every child process is created suspended, placed in one Windows job object and then resumed, so none can outlive the app.

## Limitations

This is an early student project. Please read this before relying on it.

- **Tested on one phone and one laptop only:** a Motorola moto g stylus (2025) with Android 15, and Windows 11. Other Android 8+ phones and Windows 10 are expected to work, but have not been tried.
- **USB debugging is required.** It gives a computer you allow full control of the phone, so only allow computers you trust.
- **The Wi-Fi link is not encrypted**, and it stays open until the phone restarts. Use it on your home network or the phone's hotspot, not on public Wi-Fi.
- **After the phone restarts, plug the cable in once.** Android forgets the wireless setting.
- **Files go from laptop to phone only.**
- **Some screens show black:** the PIN pad, banking apps and paid video. Android blocks them from every mirroring tool.
- **One phone at a time.** No iPhone, no Windows on ARM build.
- **Phone calls through the laptop are unfinished** and off by default.
- **Fingerprint unlock** has been tried only with a numeric PIN on a Motorola lock screen.

The full list, including notes for each phone maker, is in [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

## Roadmap

Plans, not promises:

- [ ] Test on more phones and a second computer
- [ ] A ready-made download with signed Android packages
- [ ] Files from the phone to the laptop
- [ ] Phone notifications on the laptop
- [ ] Encrypted wireless connection
- [ ] Each phone app in its own window, from a launcher
- [ ] Finish calls through the laptop
- [ ] PhoneFusion Drop: sharing between nearby devices with no cable or account

The original design is in the [development plan](docs/DEVELOPMENT_PLAN.md) and the [specification](docs/PhoneFusion%20-%20Scope%20and%20Feature%20Specification.pdf).

## Contributing

**The most useful thing you can do is try it on your phone.** [Open an issue](https://github.com/MuhammadAbuzarKhakwani/PhoneFusion/issues) with the phone model, Android version, Windows version, and what worked or didn't. Logs contain your phone's serial number and network address, so remove those before posting.

For code, open an issue first for anything large, and run the tests before a pull request:

```powershell
dotnet test desktop\PhoneFusion.slnx
```

If you like the idea, a star helps other people find it.

<details>
<summary><b>Repository layout</b></summary>

| Folder | Contents |
|---|---|
| `desktop/PhoneFusion.App` | The Windows app: windows, tray icon, hotkey, dashboard, OS views |
| `desktop/PhoneFusion.Core` | Session supervisor, job object, restart policy, ADB, engine launch, unlock |
| `desktop/PhoneFusion.Transfer` | Scheduler, bounded buffers, buffer pool, lock manager, file sending |
| `desktop/PhoneFusion.Protocol`, `proto/` | Control connection, framing and message schema |
| `desktop/PhoneFusion.Experiments`, `experiments/` | Experiment runner and raw results |
| `desktop/PhoneFusion.Tests` | Automated tests |
| `android/core`, `android/agent`, `android/app` | Kotlin: shared code, statistics agent and touch injector, companion app |
| `engine/` | Pinned scrcpy version, fetched by script |
| `packaging/`, `scripts/` | Release package contents and build scripts |
| `docs/`, `compat/` | Plan, specification, presentation and test results |

</details>

<details>
<summary><b>Making a package for another computer</b></summary>

Build the Android packages first (step 2 above), then:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package.ps1 -Version 0.1.0
```

This writes a folder and a zip to `dist\` with the app, its own .NET runtime, the engine, the Android packages, licences and per-user install scripts. `PhoneFusion.exe --preflight` writes the start-up checks to a text file.

</details>

## Team

An Operating Systems Lab semester project by:

- Muhammad Abuzar Khakwani ([@MuhammadAbuzarKhakwani](https://github.com/MuhammadAbuzarKhakwani))
- Muhammad Dawood ([@MuhammadDawood-1](https://github.com/MuhammadDawood-1))
- Muhammad Bilal Khan Lodhi
- Abdullah Malik

## Credits and licence

The picture, sound and basic input come from [scrcpy](https://github.com/Genymobile/scrcpy) by Genymobile and Romain Vimont (Apache License 2.0), used unmodified with the ADB, FFmpeg and SDL in its release. All third-party components are listed in [THIRD-PARTY-NOTICES](packaging/licenses/THIRD-PARTY-NOTICES.txt).

PhoneFusion's own code does not have a licence yet. Until one is added, please ask before reusing it.
