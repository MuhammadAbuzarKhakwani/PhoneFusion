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

### Not yet tested on this phone

S1 to S4, S6 to S12, S14, S15; wireless links; audio; typing in a non-Latin script; anything needing the companion app.

### Notes

- Only one ADB server can hold a USB phone at a time. A second server on another port sees the phone as absent or loses it. The connection doctor needs a check for another `adb.exe` running (Android Studio, another mirroring tool).
- The engine mirrors the main screen through a virtual display of its own (id 8 here), in addition to any app display.
- The first engine start after the files are unpacked took 13 s before its first output line; later starts took under 1 s. Probably the antivirus scanning new executables; to confirm.
