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

## Two-finger touchpad swipe, measured 2026-12-30 (moto g stylus 2025, Synaptics touchpad)

Delays, measured not estimated:
- Command path laptop -> phone injector -> laptop: median 2.3-7.1 ms, worst 32 ms (20 round trips per start).
- Injected touch to visible change in the phone window: median 75 ms, p95 83 ms (n=30).

What the touchpad sends for one flick (from the app's own trace): finger events every 7 ms for 35-90 ms,
a pause of 20-45 ms, then Windows' glide every 16 ms for up to 0.8 s, adding 5-10 times the finger movement.
Treating the glide as finger movement was the cause of "laggy", skipped pages and half-landed videos.

Findings on the phone:
- The launcher ignores a flick whose first touch point jumps far in the instant after the press, when the
  points arrive in real time (the same points sent in one burst are accepted). Six shapes were tried; only
  that one failed. The saved-up first movement is now released over the following points.
- Touch points are stamped with the touchpad's timing: the first write after a pause took about 30 ms and
  squeezed a stroke.

Replay of recorded strokes through the app (no person at the touchpad):
- Home screen: left/right flicks, strong and light: one page per flick, 6 of 6, then again 4 of 4 matching
  Android's own `input swipe` step for step (feed, back, next page, back).
- One earlier run showed three flicks in a row with no page change after the news feed had been opened by a
  slow drag; not reproduced, cause unknown.
- Settings list: light and strong flicks fling, slow drag follows, no assistant, no notification shade.
- Not tested: a person's fingers on the touchpad with this version; short-video feeds.

## Wireless, measured 2026-12-30 (moto g stylus 2025; laptop and phone on the same 2.4 GHz 802.11n extender)

- Setup over the cable once ("adb tcpip 5555" + connect), then the session moves to Wi-Fi by itself: pass.
  Mirror, sound, touch injector, control link and fingerprint unlock (saved PIN found under the cable serial) all ran over Wi-Fi.
- Restart of the app with the phone already listening: connects without restarting the cable connection: pass.
- Command round trip over Wi-Fi: median 5-7 ms; p95 12-160 ms and worst about 0.5 s, varying run to run.
- Injected touch to visible change over Wi-Fi: median 84 ms, p95 100 ms, worst 277 ms (n=30). Cable: 75 / 83.
- Home-screen flicks over Wi-Fi: one page per flick, 6 of 6, even when the touch points arrived in a bunch
  up to 0.4 s late (they carry the laptop's timing).
- The spikes are in the network: laptop to router alone showed worst 595 ms, 6 of 299 probes over 50 ms, 1 lost.
- A Wi-Fi "low latency" lock held by the companion's service was tried: Android reports it as not in force
  for an app that is not in the foreground (isFg=false), and the figures did not improve. Removed.
- Not tested: starting with no cable at all (the cable stayed in during these runs); a phone restart
  (expected: the cable is needed once again); a different network.

## Direct link through the phone's hotspot, measured 2026-12-30 (laptop joined the phone's hotspot; 2.4 GHz channel 11, 97% signal)

| | Through the extender | Direct (hotspot) |
|---|---|---|
| Laptop to phone probe: median / p95 / over 50 ms | 4.7 ms / 50 ms / 5-32% | 2.9 ms / 7.8 ms / 2.3% |
| Command round trip: median / p95 / worst | 5-7 / 12-160 / about 500 ms | 5.5 / 7.9 / 75 ms |
| Touch to visible change, 8 Mbps 1920 px: median / p95 / worst | 84 / 100 / 277 ms | 84 / 92-100 / 101 ms |
| Same, lightened for Wi-Fi (4 Mbps, 1280 px) | not measured | 75-76 / 84-100 / 101 ms |

Cable for comparison: 75 / 83 ms.

- App started with no cable: found the phone on its hotspot address in about 6 s: pass.
- Cable pulled out mid-session on the home network: session continued after about 1 s: pass (seen in the log).
- Android's forced low-latency and high-performance Wi-Fi commands need root on this phone: refused for the shell user.
- Not tested: a 5 GHz hotspot; swipes by hand on the direct link; going back to the home network without the cable.

## Looking for delay to remove, 2026-12-30 (direct Wi-Fi link, injected touch to visible change, n=40 per run)

| Engine settings | Median | p95 |
|---|---|---|
| 1280 px, 4 Mbps, 60 fps cap (current) | 75-84 ms | 84-100 ms |
| No fps cap, phone asked for 120 Hz | 75 ms | 92 ms |
| + Qualcomm encoder low-latency mode, priority 0 | 76 ms | 92-94 ms |
| + 1024 px | 75 ms | 76-92 ms |

None moved the median: about 75 ms is the floor of this pipeline with this measuring method (which itself
steps in 8 ms, one refresh of the laptop's 120 Hz screen). Early runs in the series had p95 near 380 ms from
the 2.4 GHz link; later runs did not. The phone's min_refresh_rate was set to 120 for the trial and put back to 60.

First touch after a 2 s pause over Wi-Fi, 20 touches per run: keep-warm off: max 1325 ms and 109 ms;
keep-warm on: max 100 ms and 92 ms; medians the same (76-84 ms). Suggestive, not conclusive at this sample size.

Instant click ring: drawn by the laptop on the first screen refresh after the request and gone in about
270 ms (captured frame by frame). Triggered through the test hook; not yet seen with a real click.

## Up and down swipes after the glide was removed, 2026-12-30

Reported by the user: swiping up (app drawer) and down (notifications) on the home screen stopped working.
Cause, from the log of their own swipes: gentle strokes moved the virtual finger only 4-8% of the screen.
The glide that used to carry such strokes is now ignored, and the scaling was too low for slow movement.
Scaling changed to 1.0 of the screen per 1000 units below 3.5 units/ms, 6% of the excess above it.

Replay on the home screen over Wi-Fi, 14 strokes, 14 as expected: up (gentle, drag, light, strong) opens the
app drawer; down (same four) opens the notifications; sideways gentle stays on the page; sideways light and
strong move exactly one page each, including two strong flicks in a row. One stroke per command, 14 of 14.
Also fixed: a single late finger event could end a stroke early, and the remainder turned a second page.
Not tested: the user's own fingers with this scaling.

## Lock screen: black picture and slow unlock, 2026-12-30

- Black picture after a swipe on the locked phone: reproduced. A swipe up brings the PIN pad, and Android 15
  hides the pad from screen capture (the mirror shows black with only the navigation bar). Not a fault of the
  mirror and not avoidable while the pad is up. With a saved PIN, swipes on the locked phone are now kept from
  the phone and raise the fingerprint prompt instead.
- Slow unlock after the fingerprint: asking the phone whether its PIN pad is showing takes about 1 s per
  question (measured 992-1125 ms), and the old path asked at least once, often several times.
  One injected swipe brings the pad within 120 ms; digits typed by the injector 300 ms after the swipe all
  landed in the PIN field (3 of 3 runs: awake a while, asleep, just woken; three digits typed, counted, deleted).
- Quick unlock in a real use: fingerprint accepted to PIN typed 0.5 s, unlocked confirmed 1.5 s after the
  fingerprint. Old path the same evening: 2.6 s, 6.7 s and one failure. The first two quick attempts did not
  open the phone (cause not found) and fell back to the old path; the fallback remains.

## Call audio through the laptop: feasibility probe, 2026-12-30 (no call made)

Asked of the phone by the agent running as the debugging user (Android 15, API 35):
- The debugging user holds CALL_AUDIO_INTERCEPTION, CAPTURE_AUDIO_OUTPUT, MODIFY_AUDIO_ROUTING, ANSWER_PHONE_CALLS, CALL_PHONE.
- Telephony audio devices: 1 output (send path), 1 input (receive path). The audio policy lists telephony_tx, telephony_rx and an in-call music output.
- AudioManager.isPstnCallAudioInterceptable(): true.
- Asking for the far-end recorder and the into-call player outside a call: both refused with "not available in mode MODE_NORMAL",
  that is, refused for not being in a call, not for lack of permission.
Not tested: anything during a real call. Whether sound actually flows both ways is unknown until then.
Windows' own hands-free API was refused to an ordinary program (access denied by system); that route is not used.

## Call audio through the laptop: tests during real SIM calls, 2026-12-31

- Caller to laptop (the system's call-downlink recorder, 16 kHz): works. 33.5 s and 30.2 s captured in two runs,
  loudness per second 1000-11000 on a 16-bit scale in the first.
- Laptop to caller, six ways tried in one call, each marked by its own beep pattern; the person at the far end
  reported hearing groups of 5 and 6 only:
  1-4. the system's own call-uplink player at 16, 48 and 8 kHz, with and without incall_music_enabled: accepted, not heard;
  5-6. an ordinary player at 48 kHz with its preferred device set to the telephony output (voice and media usage): heard.
  (incall_music_enabled had been switched on from way 2 onwards; whether 5-6 need it was not separated.)
- Raw sound cannot be piped into "adb shell" on Windows: input stopped after 11 bytes, at the first 0x1A. Sent as Base64 lines.
- First run of the built feature: bridge started on a connected call; the phone-side program died once (exit 134, while the
  agent file was being replaced at start-up) and was restarted by the supervisor; a player into the call was then active.
  Not yet confirmed by ear with the built feature: speech in either direction, echo, delay.

## Call audio: the crackling found by a loop test, 2026-12-31

Loop test (no call needed): a known rising tone, 20 s at 16 kHz, sent through the same encoding, pipe and phone-side
steps as a call and returned by the phone.
- With the phone's sound returned as raw bytes through "adb shell": 322,156 samples came back for 320,000 sent (0.67% extra)
  and 319,943 differed; signal-to-noise -6.9 dB. On Windows the tool inserts a byte after every line-feed byte in its output,
  shifting every later sample. This was the "kch kch" the user heard on the laptop in the first real calls.
- With the return path as Base64 lines: 320,000 of 320,000 identical, three runs of three. Round trip typically under 30 ms;
  one piece in one run arrived 0.5 s late (the 2.4 GHz link).
- Measured in real calls before the fix: sound arrived at 100% of real time with gaps under 65 ms, so the link was never the fault.
- Both test phones were in one room in those calls, which adds an acoustic loop of its own; that part of the bad sound was the test set-up.
Not yet heard by anyone after the fix. Phone-microphone-off option: built, not yet confirmed to leave the laptop's voice in the call.

## Call audio after the fix, heard in a real call, 2026-12-31 (116 s; the user with both phones)

- Caller on the laptop: clear. No clipping, playback delay held at about 100 ms, no dry runs.
- Laptop microphone at the far end: clear, with the phone's own microphone switched off. So that option does not
  silence the laptop's voice on this phone; it is now the default.
- Echo: still heard. The microphone was closed only 11-38% of the time while the far end spoke (a 250 ms hold).
  Hold raised to 650 ms and the trigger lowered; not yet heard.

## Calls through the laptop: parked, 2026-12-31

Decision by the user: leave it in progress; calls use the phone's own microphone and speaker for now. The setting
CallsThroughLaptop is off by default. State when parked: both directions clear in a real call; Windows' echo
cancellation is not offered by the test laptop's sound driver (Conexant), so only the microphone-closing method
is available there; the last test's repeating echo came through the second phone's speaker in the same room and
its lag from the home Wi-Fi (gaps up to 1.1 s), so it says little about a real call. Open: echo handling, a
headphones switch, answer and hang-up controls, behaviour on other phones.

## The phone's own screen while mirrored, 2026-12-31

Reported: the phone's screen is forced off; it should go dark once, and using the phone by hand must work normally.
Reproduced with the power key: wake by hand, screen dark again 0.6 s later; next press put the phone to sleep
(Android believes a dark-but-awake screen is on); next press woke it and it went dark again. Unusable by hand.

Rule now: the laptop darkens the panel only after a wake it caused itself (a click on a sleeping phone, the
unlock). Any other wake leaves the screen on. A power-button press while the laptop had the panel dark is
answered by waking the phone with its screen on (sleep reason read from "dumpsys power": power_button).

Tested with the power key over adb, panel state read from SurfaceFlinger (powerMode):
- asleep, power pressed: awake, panel On, still On after 12 s; logged as woken from the phone itself: pass.
- screen on, power pressed: asleep and stays asleep: pass.
- panel dark by the laptop, power pressed: phone woken again with the panel On: pass.
- wake caused by a click in the laptop window: panel switched off again: pass (seen when the user clicked during the test).
Not tested: the real power button, tap-to-wake, lifting the phone, a notification lighting the screen (each should
count as "not the laptop" by the same rule). Touches on the panel while it is dark still reach the phone; not addressed.

## Sending files to the phone through the scheduler, 2026-12-31 (moto g stylus 2025, Android 15, over Wi-Fi, phone locked for part of it, mirror window open throughout)

Transport checked first. A file holding every byte value 64 times plus runs of 0x1A, CR, LF and NUL (17,084 bytes)
and 3 MB of random bytes, written with `adb exec-in "cat > file"`: SHA-256 on the phone equal to the laptop's in both
cases. So `exec-in` is binary-safe here, unlike `adb shell` (stops at 0x1A). One thing found: `exec-in` returned
before the phone had written the last bytes (a hash taken at once was that of an empty file, the size 16,382 of
17,084). The check therefore waits until the file has its full size before hashing.

Names: a file called `PF tést 'q' ünï 文件 $(x).txt` arrived under exactly that name (single-quote quoting; nothing expanded).
A zero-byte file arrived as a zero-byte file. Sending a name already present gave `notes (1).txt`, `notes (2).txt`.

Scheduling, measured (chunk 256 KiB; times in seconds; every file's SHA-256 matched):

| Run | Files, in order of arrival | Policy | Avg wait | Avg turnaround | Avg response | Switches | Pre-emptions | Link |
|---|---|---|---|---|---|---|---|---|
| A | 24 MB at 0 s; 2 MB, 600 KB, 20 KB at 2.3 s | SRTF | 1.26 | 3.49 | 0.55 | 4 | 1 | 3.0 MB/s |
| B | the same | FCFS | 0.79 | 1.78 | 0.79 | 3 | 0 | 6.7 MB/s |
| C | three of 4 MB together | RR, quantum 4 chunks, semaphore buffers | 1.06 | 1.63 | 0.30 | 11 | 9 | 7.0 MB/s |
| H | two of 4 MB at 0 s; 600 KB, 20 KB, 2 MB at 1.0 s | SRTF | 1.63 | 2.99 | 1.44 | 5 | 1 | 1.6 MB/s |

In A the 24 MB file was pre-empted at 2.4 s; the 20 KB file waited 0.10 s, the 600 KB file 0.42 s, the 2 MB file 1.70 s,
and the large file 2.84 s in all. Runs A and B cannot be compared with each other: the Wi-Fi link was more than twice
as fast during B (the 24 MB file was finished before the small ones had waited long). That is why the app compares
policies by replaying one recorded workload, and labels those rows as simulated.
Each file costs a few tenths of a second besides its bytes (claim a name, start the ADB process, wait for it to end):
the 20 KB file was on the link 0.26 to 0.55 s. The replay is given that cost, fitted from the delivered files.

Back-pressure and memory: over runs A to C 518 chunks went through the stage buffers; a producer found its buffer full
and blocked 328 times; at most 21 of the 29 pool blocks were in use at once; no rent ever waited.

120 MB file: delivered in 64.4 s at 1.86 MB/s, SHA-256 equal (checked independently with sha256sum on both sides);
PhoneFusion's working set stayed at about 200 MB, the same as before the transfer.
An earlier attempt at the same file failed at the end: the whole ADB connection over Wi-Fi was lost ("connection
terminated: write failed", heartbeats missed for 7.6 s). The file was reported as "could not be checked: device
offline", nothing was left under the final name, and the temporary file was removed when the phone came back 1 s later.
Cancelled part-way (4.7 MB of 120 MB written): the temporary file was gone from the phone afterwards and no ADB
process was left.

Reported by the user during the 120 MB runs: the mirrored screen lagged. Touches, video and the file share one Wi-Fi
link. Change made: while the pointer is over the phone window, sending rests after each chunk for twice the time the
chunk took (at most a third of the link). Checked by a unit test only; not yet measured on the phone.

Other checks in the same session: ending the mirror process from the Processes view: exit code 1 collected at
169 ms, delay 250 ms chosen, new process running at 427 ms. Priority class of the ADB server child set to Below
normal and affinity to 0x3 from the app; read back with PowerShell as BelowNormal and 3; set back afterwards.

Not tested: USB (all of the above was Wi-Fi), files over 120 MB, more than five files at once, two files with the
same name queued in the same instant, a phone with full storage, Android versions other than 15.

