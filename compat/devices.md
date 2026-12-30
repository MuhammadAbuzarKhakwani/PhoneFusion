# Test devices and results

One section per phone. Results are what was observed on that phone with the build named; nothing here is inferred.

## Laptop

| Item | Value |
|---|---|
| CPU | Intel Core i5-8350U, integrated graphics |
| RAM | 16 GB |
| OS | Windows 11 Pro (build 26200) |
| Engine | scrcpy 5.2, GPU decoding through Direct3D 11 (d3d11va) |

## Motorola moto g stylus (2025), Android 15

| Item | Value |
|---|---|
| Build | V2VA35.29-49, API 35, arm64-v8a |
| Screen | 1220 x 2712, 120 Hz |
| Video encoders reported | H.264 (hardware c2.qti.avc), H.265 (hardware), AV1 (software c2.android.av1) |
| Link tested | USB |

### Observed on 29 December 2026, commit after `031f8e0`

| Check | Result | Detail |
|---|---|---|
| Mirror starts from PhoneFusion with no console (M1 gate) | Pass | Engine and ADB run as children of the app; window titled PhoneFusion |
| GPU decoding | Pass | Renderer direct3d11, decoding d3d11va |
| Phone screen switched off during the session | Pass | Engine reports "Device display turned off" |
| Frame rate | Up to about 98 fps observed while the screen was changing | Engine's own counter; not yet a controlled measurement (that is E1 and S7) |
| OS1 kill test: engine process killed | Pass | Window back 4.5 s after the kill (target 5 s). Exit noticed in 0.5 s, restart delay 1.0 s, engine start 3.0 s |
| OS1: app killed with a live session | Pass | No engine or ADB process left behind |
| S5: app on its own virtual display | Pass | Settings started on a new 1080x1920 display (id 9) while the phone's own display showed another app |
| S13: two engine processes at once | Pass | Mirror plus one app window, second started without audio; both kept running for the 14 s observed. The 30-minute run is still to do |
| App start to first frame | 6.7 s on an idle machine | About 2.9 s of that is loading the tray menu; engine start to first frame is about 3 s (target for hotkey-to-window is 2 s) |

### Observed later on 29 December 2026, commit `e578a2d`

| Check | Result | Detail |
|---|---|---|
| Open phone to first frame | About 1.2 s on an idle machine | Was about 3 s before children were given a hidden console |
| Recovery after an engine kill | 1.5 to 2.3 s over three kills | Was 4.5 s |
| Auto-reconnect after the cable is re-plugged | Pass | Window reopened with no action in the app |
| Phone front camera in a laptop window | Pass | 1920x1440 at 30 fps; picture checked by capturing the window |
| Phone back camera in a laptop window | Pass | 30 fps; black while the phone lay on its back, confirmed working by the user once turned over |
| Sound through the laptop | Pass, reported by the user | Not measured by instrument: nothing was playing during the automated check |
| Sound on the phone only | Pass | No audio session is opened on the laptop |
| Mouse drag and control | Pass, reported by the user | |
| Two engines started in the same instant | Fail, then fixed | Connections crossed and both exited once; starts are now spaced 1.2 s apart |
| Phone lost after six forced app restarts in three minutes | Seen once | Phone stopped appearing to ADB until re-plugged. Cause not established |
| Time for a newly started app to see the phone | 4 to 6 s | The private ADB server has to take over the USB connection |

### Observed on 30 December 2026: first run of the phone-side code

| Check | Result | Detail |
|---|---|---|
| Fingerprint unlock (Windows Hello releases the PIN, PhoneFusion types it) | Pass, reported by the user | First attempt failed: `wm dismiss-keyguard` raised the phone's fingerprint prompt, not the PIN pad. A swipe up reaches the pad. The PIN pad itself shows black in the window (Android protects it from capture) |
| OS2 statistics agent as the shell user | Pass | Started with `app_process` from `/data/local/tmp`. Reports 8 cores with speeds, memory and swap, battery and temperature, and 40 processes with state, priority, nice value and scheduling group (top-app, foreground, background, and others). First sample 0.8 s after start |
| Agent's own cost | About 16% of one core while sampling every second | To reduce: fewer files read per sample, or a longer interval when the dashboard is hidden |
| Pressure stall figures | All 0.00 | Not yet established whether that is a quiet phone or files the agent could not read |
| S1 (part): install the companion over ADB with permissions granted | Pass | `adb install -r -g`, notification permission and battery whitelist all accepted with no prompt on the phone. Notification-listener access is not tested yet: the app has no listener |
| S14: start the companion's service from the laptop | Pass | `am start-foreground-service`; service is foreground with the connected-device type |
| Control connection through an ADB forward | Pass | Handshake in 49 ms; heartbeats both ways for 8 s; round trip at or below the 16 ms timer resolution |

### Observed later on 30 December 2026: dashboard

| Check | Result | Detail |
|---|---|---|
| Live dashboard (F17) fed by the agent | Pass | Battery, per-core use and speed, memory split, swap, network rate, 40 busiest processes with scheduling group; checked by capturing the window |
| Companion link kept up by the app itself | Pass | Connected 1.5 s after the phone was detected, with no manual step |
| Agent's cost after tuning | About 6% of one core | Was 14 to 16%. The process table is now scanned every third sample and the battery is read from two kernel files instead of starting a command each second |
| Pressure stall figures (`/proc/pressure/*`) | Not available | Permission denied even to the shell user on this phone. The dashboard says so instead of showing zero. The spec's "memory pressure" item cannot be met from these files on this model |
| Process names | Pass | Full package or class names from the command line; the kernel's short name is only 15 characters and reads "main" for anything started with app_process |
| Fingerprint unlock when the sensor is touched late | Fail, then changed | With 26 s between the prompt and the touch, the phone had put its PIN pad away and the PIN went nowhere. The pad is now brought back before typing. Not yet re-tested |

### Not yet tested on this phone

S1 to S4, S6 to S12, S14, S15; wireless links; audio; typing in a non-Latin script; anything needing the companion app.

### Notes

- Only one ADB server can hold a USB phone at a time. A second server on another port sees the phone as absent or loses it. The connection doctor needs a check for another `adb.exe` running (Android Studio, another mirroring tool).
- The engine mirrors the main screen through a virtual display of its own (id 8 here), in addition to any app display.
- The first engine start after the files are unpacked took 13 s before its first output line; later starts took under 1 s. Probably the antivirus scanning new executables; to confirm.
