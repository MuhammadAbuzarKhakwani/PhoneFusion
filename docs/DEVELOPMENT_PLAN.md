# PhoneFusion development plan

Built against *PhoneFusion Scope and Feature Specification v1.3* (29 December 2026).
IDs beginning F, D, OS, E, S and M are the spec's. This plan adds gap IDs (G1 to G25) and six extra proof tests (S10 to S15).

Work is split into four lanes that match the spec's roles: **W** Windows, **A** Android, **P** protocol and networking, **Q** quality and evaluation. With fewer people, one person takes several lanes; section 10 says what that does to scope.

---

## 0. Where the Operating Systems items stand (31 December 2026)

| Item | State in the running app | Where to see it |
|---|---|---|
| OS1 supervisor, job object, pipes | Live. Priority class and affinity can be set on a running child; a kill is timed to the restart | OS live views, Processes |
| OS2 statistics agent | Live while the dashboard is open | Dashboard |
| OS3 transfer scheduler | Live since files can be sent to the phone: FCFS, SJF, SRTF (default), RR, priority with ageing, LJF, LRTF on the real queue, with measured response, waiting and turnaround time. One link, so one worker | OS live views, Scheduling |
| OS4 bounded buffers and pipeline | Live: two hand-built bounded buffers per file in progress (monitor or semaphores, selectable) | OS live views, In parallel |
| OS5 buffer pool | Live: 29 blocks of 256 KiB (the plan said 1 MiB; 256 KiB gives the scheduler a finer time slice on a slow link) | OS live views, In parallel |
| OS5 block cache | Not used by the app. Replay only | OS concepts, page replacement |
| OS7 lock manager | Live for prevention: the transfer path's two locks are ranked and order is enforced. Detection and recovery are shown by a demonstration, because the product cannot be made to deadlock | OS live views, Deadlock |
| OS6, OS8, the two-way file protocol (Files/), the readers-writer trust list | Not connected | Tests only |

Sending is laptop to phone only, through `adb exec-in`; the credit-based protocol of section 3.5 is not what carries it.

## 1. What this plan can and cannot guarantee

The plan is built so that the graded goal is reached even when individual assumptions fail:

- Every Must feature has a fallback that is decided by a test in week 2, before anything is built on it.
- Every milestone ends in a gate with a pass condition and a pre-agreed action if it fails.
- The OS core (OS1 to OS4) and experiments E1 to E5 and E10 are scheduled first inside their milestones, so a late milestone loses product polish, never the Operating Systems content.
- Every spec item is mapped to a week (section 4). Nothing is left unscheduled.

Three things no plan can guarantee, and the spec already says so in section 6.5:

- Android behaviour on phones nobody has tested. Tests S1 to S15 turn those unknowns into recorded pass or fallback results in week 2.
- The limits Android imposes on every third-party product: the one-time Developer options step, black frames for protected apps, redacted one-time passwords, no biometric unlock from the laptop.
- Facts dated after mid-2026. The scrcpy 5.x flags and Android 17 behaviours in this plan come from the spec and from the scrcpy 3.x command line. Week 1 includes checking every flag against the pinned release's own documentation.

---

## 2. Gaps found in the spec and how this plan closes them

These are the points where the spec is silent, internally inconsistent, or rests on something that will not work as written.

| ID | Gap | Why it matters | Resolution | Where |
|---|---|---|---|---|
| G1 | Clipboard, notifications with no window open, the tray icon and F29 are Must, but they need a long-running background host. The only background component in the spec is OS8, which is Should | Must features would depend on a Should | One tray-hosted process is built in M1 as a Must. The core is a library behind an interface from day one; OS8 later moves that interface onto a named pipe without a rewrite | M1, M9 |
| G2 | F3, F29, F21 to F24, F28, F30, the threat model, fuzz tests, accessibility, the Windows Hello prompt and the compatibility table appear in no milestone in spec section 12 | Unscheduled work is silently dropped | All placed in section 4 | Section 4 |
| G3 | All eleven experiments sit in week 14. E7 needs 24 hours idle, E8 needs 24 hours idle per phone, E9 needs five new people | One week cannot hold them; and results cannot feed the defaults they are meant to choose | Each experiment runs as soon as its feature exists (section 8). Week 14 is for clean re-runs and charts only | Section 8 |
| G4 | "Eleven experiments" is a success criterion, but E11 measures OS5, which is Should and scheduled "if on schedule" | A success criterion depends on a cuttable item | The buffer pool is built in M5 (the pipeline needs it anyway). The cache and its trace simulator are a two-day library with no dependency on the phone drive; built in M7 regardless of F28 | M5, M7 |
| G5 | The stock engine window is another process's window. PhoneFusion cannot give it a per-app taskbar identity, intercept drops, or draw the "protected app" explanation over it | F9, F10, F15 and the FLAG_SECURE notice all assume control of the window | Window-hosting spike in week 1 (section 5.3). Preferred: the engine window is borderless and re-parented into a PhoneFusion window | M1 |
| G6 | The stock engine handles a dropped file itself with a plain ADB push. That bypasses the file channel, checksums, OS3 and OS4 | The Must acceptance test (verified, cancellable 1 GB transfer) would not exercise the team's code | The host window is the only drop target; the engine window's own drop acceptance is switched off. Verified in the hosting spike | M1, M5 |
| G7 | TLS 1.3 "from platform libraries": Windows 10's TLS stack does not support TLS 1.3, and Android 8 and 9 do not enable it by default | The spec's platform range and its security rule contradict each other | TLS 1.3 where both ends have it; otherwise TLS 1.2 restricted to ECDHE with AES-GCM or ChaCha20. Negotiated version shown in the connection doctor and stated in the report | M2 |
| G8 | Automatic Wi-Fi mode (`adb tcpip`) is not encrypted, leaves a port open to the network, and is lost on reboot. The threat table says video is protected by "the authenticated ADB transport" | Video and keystrokes would cross shared Wi-Fi in the clear | Reorder the wireless rungs: TLS wireless debugging first (encrypted, discoverable by mDNS), `adb tcpip` only on networks the user marks as private, and never on a network the probe classes as shared. Threat model updated | M2 |
| G9 | "Come back after a reboot: 0 actions" needs wireless debugging switched back on, which is F23 (Should) | A step budget marked "met for every task" depends on a Should | F23's phone-side toggle is treated as part of M2. S3 decides in week 2 whether it works; if not, the budget for "after reboot" is restated as "plug in the cable" and the report says so | M1, M2 |
| G10 | Two app windows means two engine processes | Audio would play twice; each process also registers its own virtual keyboard | Exactly one process per phone owns audio; the others start without it. One session record per window in the supervisor | M3 |
| G11 | "Keyboard layout matched during setup" has no known shell command | The non-Latin typing acceptance test depends on it | Test S10. Fallback: the wizard opens the phone's physical-keyboard settings page in the mirrored window and highlights the choice | M1, M3 |
| G12 | Clicking a toast must "open the right app". Opening the exact conversation needs the notification's own intent to run on a virtual display | May not be permitted for a display the app does not own | Test S11. Fallback: launch the app's main screen on a new virtual display. Acceptance wording ("the right app") is still met | M1, M4 |
| G13 | The file browser is specified over MediaStore, which shows only media and the app's own files | "Browse phone storage" would miss documents and downloads from other apps | Grant all-files access by shell command during setup and list it on the consent screen (test S12). Fallback: serve listings from the shell-side agent, which can read shared storage | M1, M5 |
| G14 | The dashboard promises frame rate, bitrate, dropped frames and a latency estimate, but the stock engine client has no API | F17 is Must | Frame rate and skipped frames from the engine's FPS log lines on its output pipe; bitrate from the child process's I/O counters; latency shown as an estimate built from control-channel round trip, frame interval and configured buffers, and labelled as such | M4 |
| G15 | Adaptive quality assumes bitrate can change mid-session | If the pinned engine cannot, F21 as written is impossible | Check in week 1. If not: step changes by restarting the session with hysteresis (at most one change per 30 seconds) | M9 |
| G16 | Setup "stores keys on both sides" but does not say how. Any app on the phone can send a broadcast or connect to a localhost port | A malicious app could pair itself during setup | The pairing token is delivered to a component that only the shell user may call (guarded by a permission that ordinary apps cannot hold). The token is single use and expires in 60 seconds | M2 |
| G17 | "My devices accept from each other" does not say how two phones come to trust each other | D3 auto-accept has no mechanism | The laptop is the hub: it sends each paired phone the public keys of the user's other phones over the control channel. Two phones with no laptop pair directly with the comparison code and a "this is my device" switch | M6 |
| G18 | Windows can only advertise a short manufacturer-data payload, and only on adapters that support it | A beacon designed for Android alone will not fit | One beacon format for all peers: manufacturer data, 22 bytes or fewer. The laptop falls back to scan-only plus mDNS where advertising is unsupported | M6 |
| G19 | Wi-Fi Direct credentials are exchanged over a BLE link that has no encryption of ours | Anyone nearby can read the group password | Accepted and documented: joining the group grants nothing, because every connection inside it still requires mutual TLS. Nothing else crosses BLE | M7 |
| G20 | D10 serves a file to a browser. A self-signed certificate would show a warning; plain HTTP is not encrypted | Contradicts "encrypted transfers" | Plain HTTP on a hotspot or LAN, single-use unguessable link in the QR code, sender must confirm each download, page says the link is not encrypted. Documented as the one exception | M9 |
| G21 | 30 MB/s over USB | USB 2 cables carry ADB at roughly 20 to 35 MB/s before TLS | Target applies to USB 3. E5 records the plain ADB baseline on each cable so the result is judged against what the cable can do | M5 |
| G22 | Android 12 to 15 restrict starting and running background services by type | The companion would be killed or refused on newer phones | Service type "connected device", backed by a companion-device association; started by the laptop over ADB or by the association, never by a bare background start | M2 |
| G23 | Dragging a file out of the browser onto the desktop before it has been downloaded | Standard drag and drop expects a file that exists | Virtual-file drag (contents supplied on drop). Fallback if unstable: double-click or "Save to laptop" downloads, then the finished file is draggable from the quick panel | M5 |
| G24 | A single connection that multiplexes control and bulk data suffers head-of-line blocking; the spec also asks for parallel streams | A lost packet in a file stream would delay a notification | Control has its own connection. Each file worker has its own connection. Frames still carry a channel number so the format is uniform | M2 |
| G25 | The project folder sits inside a git repository rooted at the Desktop, and its name contains a semicolon | Unrelated personal files in the repo; semicolons break PATH handling in several build tools | Create a clean folder (for example `PhoneFusion`) with its own repository before week 1 | Before M1 |

---

## 3. Design decisions fixed before coding

### 3.1 Repository layout

```
/desktop      PhoneFusion.sln
    Core          supervisor, device manager, ladder, session state (no UI references)
    Protocol      framing, generated protobuf code, TLS, flow control
    Transfer      OS3 scheduler, OS4 pipeline, OS5 pool and cache, OS7 lock manager
    App           WPF: tray host, windows, wizard, doctor, dashboard, settings
    Tests         unit and loopback integration tests
/android      companion (app), agent (shell-side statistics program), shared protocol module
/proto        .proto files: the single source for both sides
/engine       pinned scrcpy release, unmodified, with licence texts
/compat       compatibility table (JSON), per-brand guide content
/experiments  harness scripts, raw data (CSV), chart notebooks
/docs         protocol specification, threat model, user guide, report
```

### 3.2 Process model on the laptop

- **Tray host** (one per user, starts with Windows): device manager, ladder, control channel, notifications, clipboard, transfers. Has no main window.
- **Private ADB server**: child of the host, on its own port, run in the foreground so its output is a pipe the supervisor reads.
- **Engine processes**: one per open window, plus at most one windowless control-only process per phone when no window is open.
- All children are inside one Windows job object with kill-on-close. Create each child suspended, assign it to the job, then resume, so a child can never escape by starting its own children first.

### 3.3 Process model on the phone

- **Engine server**: started by the engine client through ADB, as the shell user.
- **Statistics agent** (OS2): a small Kotlin program pushed to the phone's temporary directory and run as the shell user with `app_process`, the same way the engine starts. It writes one protobuf record per second to its output, which the laptop reads through ADB.
- **Companion app**: an ordinary app with one foreground service. It listens for the control and file connections. The laptop starts it over ADB if it is not running.

### 3.4 Session model

A *device* has many *windows*. Each window is one engine process bound to one virtual display and one phone app. The supervisor keeps, per device: link in use, list of windows (app, size, position), which process owns audio, preset. This record is written to disk on every change and is what F19 restores from.

### 3.5 Protocol shape (v1)

- Frame: 4-byte length, 1-byte channel, 1-byte type, 4-byte sequence, then payload. Control payloads are protobuf with a 64 KiB limit. File chunk payloads are raw bytes with a 1 MiB limit; their metadata travels in a preceding protobuf header frame.
- The phone is the TLS server; the laptop always dials. Both sides present a self-signed certificate; each side accepts only fingerprints in its trust list.
- First message after the handshake: protocol version, app version, capability bits. Nothing else is parsed until it validates.
- Heartbeat every 2 seconds on the control connection; three misses close the session.
- File integrity: SHA-256 per chunk; the file's identity is the SHA-256 of the ordered chunk hashes, so chunks can arrive out of order over parallel connections.
- Flow control: the receiver grants credits in chunks; a sender with no credit blocks in the pipeline, which is where OS4's back-pressure becomes visible.

---

## 4. Traceability: every spec item to a milestone

| Item | Milestone | Item | Milestone | Item | Milestone |
|---|---|---|---|---|---|
| F1 | M2 | F16 | M5 | D1 to D3 | M6 |
| F2 | M2 | F17 | M4 | D4 | M6 (LAN), M7 (direct) |
| F3 | M2 | F18 | M3 | D5 | M6, resume in M7 |
| F4 | M2, extended each milestone | F19 | M1 (restart), M5 (full) | D6, D7 | M6 |
| F5 | M1 | F20 | M1 (tray), M5 (installer, settings), M9 (Store) | D8, D9 | M9 |
| F6 | M3 | F21 | M9 | D10, D11 | M9 |
| F7 | M3 | F22 | M9 | D12 to D14 | after M9 only |
| F8 | M3 | F23 | M2 (toggle), M9 (polish) | OS1 | M1, completed M5 |
| F9 | M3 | F24 | M9 | OS2 | M4 |
| F10 | M3 (two windows), M9 (pinning) | F25 to F27 | after M9 only | OS3, OS4 | M5 |
| F11 | M4 | F28 | M7 or M9 | OS5 | M5 (pool), M7 (cache) |
| F12 | M4 if S11 work is small, else M9 | F29 | M3 (control-only mode), M5 (measured) | OS6 | M7 or M9 |
| F13 | M4 | F30 | M9 | OS7 | M6 |
| F14 | M9 | S1 to S15 | M1 | OS8 | M9 |
| F15 | M5 | E1 to E11 | section 8 | Threat model, fuzz tests | M2 start, M6 extend, M9 final |

---

## 5. Iteration 0: Foundations and proof (M1, weeks 1 to 2)

**Goal.** Mirroring starts from a PhoneFusion window with no console, and every risky assumption has a recorded answer.

### 5.1 Week 1 tasks

| Lane | Task | Output |
|---|---|---|
| All | Instructor sign-off on building on scrcpy and on the contribution boundary (spec section 8). Ask which OS topics carry most marks | Written confirmation in `/docs` |
| All | Clean repository (G25), branch rules, GitHub Actions building the desktop solution, the APK and the protobuf code on every push | Green pipeline |
| W | Pin the engine release into `/engine`. Read its documentation and record the exact flag for each need: new virtual display, start app, no video, no audio, no window, borderless, UHID keyboard and mouse, screen off, keep awake, codec, frame rate, bitrate, buffers, FPS printing, window title and position | `/docs/engine-flags.md`. Also answers G15 |
| W | OS1 first version: create the private ADB server and one engine process in a job object, read their output pipes, record exit codes, restart on exit with back-off (1, 2, 4 seconds; stop after 5 failures in 60 seconds and open the doctor) | Kill the engine in Task Manager: it returns. Kill PhoneFusion: no ADB or engine process survives |
| W | Tray host skeleton (G1) with one global hotkey that opens a mirror window | Hotkey opens the phone |
| W | Window-hosting spike (section 5.3) | Decision recorded |
| A | Companion skeleton: foreground service, listens on a port, answers a ping. Agent skeleton: prints CPU totals once per second when run as shell | Both reachable through an ADB port forward |
| P | `/proto` first draft: hello, heartbeat, notification, clipboard, app list, statistics, file offer, chunk header, credit. Framing code with unit tests on both sides and shared test vectors | Loopback test passes in CI |
| Q | Test-phone inventory: brand, model, Android version, skin version. Laptop inventory. 240 fps camera rig for E1 | `/compat/devices.md` |

### 5.2 Week 2: proof-of-claim tests

Run each on every phone. Record pass, fail, or pass with conditions, plus the Android and skin version. The result selects the build path for later milestones.

| ID | Procedure | If it fails |
|---|---|---|
| S1 | Install the companion with ADB including runtime grants. Allow its notification listener with the notification service's shell command. Add it to the battery whitelist. Grant the remaining permissions with the package manager. Confirm the listener receives a test notification and that no "restricted settings" block appears. If it does appear, try the app-ops override for restricted settings before declaring failure | Wizard deep-links to each setting and waits |
| S2 | Three sub-tests per phone. (a) After USB authorisation, switch on wireless debugging and connect with no pairing step. (b) Time how long TLS wireless debugging and `adb tcpip` each survive: 30 minutes asleep, a Wi-Fi off and on, a network change, a reboot. (c) Confirm the wireless debugging port is found by mDNS | QR pairing; cable after reboot |
| S3 | Grant the companion the secure-settings permission. From the app, switch USB debugging and wireless debugging off and on. Test on a network the phone has already approved for wireless debugging and on a new one. Confirm the laptop reconnects untouched, including after a reboot | Debugging stays on; pause tile and reminder; the "after reboot" budget is restated (G9) |
| S4 | With the phone locked: wake it, type the PIN in a mirrored lock screen, then start an app on a virtual display with the physical screen off | Unlock on the phone once per session |
| S5 | Create a virtual display, start an app on it, resize it, try desktop mode. Note the lowest Android version where each works | Full-screen mirroring on that model |
| S6 | Leave the companion idle for 24 hours with the screen off. Check the service is alive and a notification still arrives on the laptop | Per-brand autostart guide; connect on app open |
| S7 | Run the engine at 60 and 120 fps with each encoder the phone lists; note which combinations start and which stutter | 60 fps Balanced preset |
| S8 | Run a windowless control-only engine session for 2 hours and record battery use. Copy on the phone and check the laptop clipboard. From the companion in the background, set the phone clipboard and paste in a phone app | Clipboard sync only while a window is open |
| S9 | Package a minimal build as MSIX with the engine and ADB inside; run the Store's certification kit; submit a private listing | Direct installer with one "Run anyway" prompt |
| S10 (new) | Try to set the physical keyboard layout for the engine's virtual keyboard from the shell-side agent. Type a paragraph in English and one non-Latin script | Guided manual step in the wizard (G11) |
| S11 (new) | From the notification listener, send a notification's own intent with the virtual display as its target | Launch the app's main screen instead (G12) |
| S12 (new) | Grant all-files access by app-ops shell command; list a folder that MediaStore does not show | Listings served by the shell-side agent (G13) |
| S13 (new) | Run two engine processes on two virtual displays, one with audio and one without, for 30 minutes | One app window at a time; F10 dropped to Stretch |
| S14 (new) | From the laptop, start the companion's service over ADB while the phone is asleep and the app has been swiped away | Wizard asks the user to open the app once after a reboot |
| S15 (new) | Create the companion-device association by shell command and check a presence callback fires when the laptop's Bluetooth comes into range | F22 needs one extra tap on the phone, or is dropped |

Also in week 2: **E1 first pass** with the stock engine over USB, to prove the measuring rig and to give a baseline before any of our code is in the path.

### 5.3 Window-hosting spike (G5, G6)

Try in this order and stop at the first that passes every check.

1. **Re-parent.** Start the engine borderless; make its window a child of a PhoneFusion window.
2. **Companion frame.** Leave the engine window top-level and borderless; a PhoneFusion frame window owns it and moves and resizes with it.
3. **Stock window.** Use the engine's window as it is, titled and positioned by flags; drops go to a PhoneFusion drop strip and the tray icon.

Checks: keyboard focus and typing; mouse including wheel and right-click; resize; display scaling at 100 and 150 percent on two monitors; a file dropped on the window reaches PhoneFusion and not the engine; a PhoneFusion overlay can be shown above the video; each phone app gets its own taskbar button and icon.

### 5.4 Gate M1

| Check | If not met |
|---|---|
| Mirror starts from the hotkey with no console; OS1 kill test passes | Do not start M2. This is the base of everything |
| S1 to S15 each recorded on every phone | Missing results are run before the feature that depends on them |
| At least two phones from different makers pass S1, S4 and S5 | Borrow or swap phones now; the three-phone success criterion is at risk |
| Instructor sign-off received | Escalate; reorder the OS core to match the marking weights |

---

## 6. Iteration 1: PhoneFusion Mirror (M2 to M5, weeks 3 to 10)

### 6.1 M2 Connection (weeks 3 to 4): F1, F2, F3, F4, F23 toggle

**Goal.** A new phone is set up with one cable and one tap, then reconnects over Wi-Fi untouched.

| Lane | Work |
|---|---|
| W | **Setup wizard (F1).** States: no device, unauthorised, authorised, consent shown, installing, granting, verifying, done. Brand detected from device properties selects the picture set and the Xiaomi extra-toggle step. Each grant is followed by a read-back check; a failed grant falls to the S1 fallback for that item only |
| W | **Connection ladder (F2).** One state machine per device: USB, TLS wireless debugging, `adb tcpip` (private networks only, G8), QR pairing. A device is recognised by its hardware serial across links. Plugging in mid-session triggers a move to USB |
| W | **Network probe (F3).** After mDNS finds the phone, attempt a TCP connect. Found but unreachable means client isolation: show the explanation with two buttons, hotspot guide and use USB. Classify the network as shared or private for G8 |
| W | **Connection doctor (F4).** A list of checks, each with a test, a plain-language result and a fix action: driver present, device seen, authorised, authorisation expired, Xiaomi toggle, companion installed, version match, listener granted, battery exemption, network reachability, TLS version (G7). New checks are added by every later milestone |
| A | Companion service with the correct foreground type and association (G22). Pairing receiver callable only by the shell user (G16). Boot receiver. With S3 passed: the toggle that switches debugging on when the laptop asks and off when the session ends (F23) |
| A | Android 17 local-network permission and notification permission requested in the wizard's flow, or granted over ADB where S1 showed that works |
| P | Key generation and storage: Android Keystore on the phone; a non-exportable key in the Windows key store on the laptop. Mutual TLS with fingerprint pinning, version fallback rule (G7), trust list with "forget this device" on both sides |
| P | Control connection with hello, capabilities and heartbeats. Reconnect with back-off (1, 2, 4, 8, then every 15 seconds) |
| Q | Scripted integration test against an Android emulator in CI: install, grant, connect, heartbeat. Start the threat model document. First fuzz test on the frame parser |

**Design notes.**
- The 7-day authorisation expiry is its own doctor state with its own message. The wizard offers to switch the expiry off and lists that on the consent screen.
- Capability exchange carries the companion's version; if it is older than the bundled APK, the laptop reinstalls it over ADB before continuing.
- The consent screen is generated from the same list the wizard executes, so the screen cannot drift from what is actually changed. "Remove PhoneFusion from this phone" walks the same list in reverse.

**Gate M2.**

| Check | If not met |
|---|---|
| Fresh phone to connected in under 3 minutes, phone actions limited to plug in and Allow, on two brands | Ship the S1 fallback path for the failing brand; record it in the compatibility table |
| Unplug: reconnects over Wi-Fi within 6 seconds with no phone action | Fall one rung; if no wireless rung is dependable on a phone, that phone is "USB only" in the matrix |
| Isolated network detected and explained | Must; fix before M3 |

### 6.2 M3 Apps and audio (weeks 5 to 6): F5 to F10, F18, F29 mode switch

**Goal.** A phone app opens in its own window with sound while the phone screen is off.

| Lane | Work |
|---|---|
| A | App list service: launchable packages, labels, icons as PNG with a content hash so the laptop caches them. Change notifications when an app is installed or removed |
| W | **Launcher (F9).** Hotkey opens a search box over the cached list; prefix and initials matching; Enter starts an engine process on a new virtual display with that app. Icon grid view. Warm start: ADB link held open and engine files already pushed, so window-ready time is the engine's own start time |
| W | **Windows (F10 first part).** Session record per window (section 3.4). Audio ownership rule (G10). Size and position remembered per phone and per app. Second window allowed only where S13 passed |
| W | **Unlock and private mode (F7).** If locked: show the lock screen mirrored, the user types the PIN, then switch the physical screen off and move to the app window. The PIN is never stored. Persistent phone notification while any session is active; a notice on next unlock after a session |
| W | **Keyboard (F6).** UHID keyboard by default. Layout step from S10's result. Text-injection fallback selectable per phone in the compatibility table |
| W | **Audio (F8).** Engine audio on the owning process; disabled with an explanation on Android 10 and below |
| W | **Presets (F18).** Battery saver, Balanced, Game as named sets of engine parameters; manual override. Values are placeholders until E3 and E4 run at the end of this milestone |
| W | **Control-only mode (F29).** When the last window closes or all are minimised, stop video processes and start the windowless control-only process if S8 passed. Reverse on restore |
| W | Protected-app notice: the agent reports when the focused window on a display is marked secure; the host shows the explanation overlay instead of a black frame |
| Q | Run **E3**, **E4** and **S7 follow-up** now and write the chosen preset values back. Run **E1** full (USB, 5 GHz, hotspot; 30 samples each). Typing test: one paragraph in English and one non-Latin script, compared character by character |

**Gate M3.**

| Check | If not met |
|---|---|
| App in its own window, audio on the laptop, phone screen off, on two brands | A brand where virtual displays fail is marked "full-screen mirroring" (S5 fallback). If no phone passes, F9 becomes "launch on main display" and the examiner is told why |
| Typing test with zero missed or repeated characters | Switch that phone to the fallback input mode; note the non-Latin limit |
| Hotkey to usable window in 2 seconds | Profile the start sequence; keep the engine server alive between windows |

### 6.3 M4 Integration (weeks 7 to 8): F11, F12, F13, F17, OS2

**Goal.** Notifications, clipboard and the dashboard each work in the demo script.

| Lane | Work |
|---|---|
| A | **Notification listener.** Post, update and removal events with key, package, title, text, time, actions and whether a reply action exists. Removal on the laptop calls cancel on the phone and the reverse. Redacted content passed through unchanged |
| W | **Toasts (F11).** One Windows notification per phone notification, tagged with the phone's key so updates replace and removals clear. Click runs S11's result. Per-app mute and an exclusion list. Activation handled by the tray host, so it works with no window open |
| W A | **Quick reply (F12)** if S11 showed the listener path is sound: text box on the toast, reply sent through the notification's reply action |
| W A | **Clipboard (F13).** Phone to laptop through the engine. Laptop to phone through the companion where S8 passed, otherwise on paste in a window. Every change carries a sequence number and origin; a change that arrives back at its origin is dropped. This is the ownership token named in spec section 8.2 |
| A | **Statistics agent (OS2).** Per-core CPU from the kernel's counters, memory split (free, cached, swap), pressure stall figures for CPU, memory and I/O, process table with state, priority and scheduling group, battery and temperature, network byte counters. One-second sampling; paused when the dashboard is hidden |
| A | **Denied-access demo.** A screen in the companion that tries the same reads as an ordinary app and shows the refusals. This is the evidence for the "Kernel interfaces" row in spec section 8.2 |
| W | **Dashboard (F17).** Phone panels from the agent; stream panel from G14's sources. Latency labelled "estimate" |
| Q | Run **E2**: E1 repeated under CPU stress on phone then laptop, then with the engine at raised priority and pinned cores through OS1. The agent records the encoder's scheduling group throughout. Stress test: 500 clipboard changes alternating sides, zero echoes. Race demo: the same test with the sequence guard off, showing the loop |

**Gate M4.**

| Check | If not met |
|---|---|
| Notification on the laptop within 1 second; click opens the app; dismiss clears both sides | Must. If a brand kills the listener, apply S6's fallback and record it |
| Copy and paste both ways within 0.5 seconds | If S8 failed, the laptop-to-phone direction works on paste in a window only; say so in the interface |
| Dashboard CPU and memory move when a heavy app starts | Must; OS2 is never cut |

### 6.4 M5 Files and beta (weeks 9 to 10): F15, F16, F19, F20, OS3, OS4, OS5 pool

**Goal.** Iteration 1 beta. Every Must feature passes acceptance on three phones.

Build order inside the milestone matters: the OS core first, the interface second.

| Order | Lane | Work |
|---|---|---|
| 1 | P | **OS4 bounded buffer.** Two implementations behind one interface: mutex with two condition variables, and mutex with two counting semaphores. No library queue types. Close and cancel semantics so every blocked thread wakes and exits. Unit tests with many producers and consumers; a deliberately unguarded variant kept for the race demonstration |
| 2 | P | **OS5 buffer pool.** Fixed number of 1 MiB buffers; a stage that cannot rent one waits. Counters for rents, waits and peak use |
| 3 | P | **Pipeline.** Sender: read, hash, send. Receiver: receive, hash, write. Stages joined by OS4 buffers and fed by OS5. Two I/O models selectable at run time (blocking threads, asynchronous completion) and two read modes (buffered, memory-mapped) for E5 |
| 4 | P | **OS3 scheduler.** Jobs are files, the unit is a chunk, worker connections are the processors. Policies behind one interface: first come first served, shortest job first, round robin with a quantum in chunks, priority with ageing. Per job: arrival, first chunk sent, completion; from these, response, waiting and turnaround time. A replay mode with a virtual clock and a simulated link so E10 is repeatable without a phone |
| 5 | P A | **File channel.** Worker connections with credit flow control. Partial file plus a record of verified chunks; resume sends that record; atomic rename when the file hash matches. On the phone, files are written as pending entries in Downloads and published only after verification |
| 6 | W | **Files to the phone (F15).** Drop on any window or the tray icon, and a "Send to phone" entry. Progress list with cancel. A dropped APK offers to install through ADB |
| 7 | W A | **Files from the phone (F16).** Side panel browser using S12's result, thumbnails, drag out by G23's method |
| 8 | W | **Self-healing complete (F19, OS1 complete).** Supervisor restores every window from the session record after an engine exit, a link loss or a laptop sleep. Freeze detection: window not responding, or ADB transport lost while the process is alive. Priority class and core affinity controls exposed for E2 |
| 9 | W | **Product shell (F20).** Settings, light and dark themes, start with Windows, log export, driver check, removal from the phone, installer. Keyboard-only operation and screen-reader names checked on every screen |
| 10 | Q | Run **E5** and **E10**; write the chosen worker count, chunk size and default policy into the defaults. Run **E8** on each phone. First soak: 2 hours with memory sampled every minute. Measure **F29**: laptop CPU and memory when connected and idle |

**Gate M5 (the iteration 1 beta).** Run the ten acceptance criteria in spec section 4.1 on three phones and record each as pass or fail.

| Outcome | Action |
|---|---|
| All pass on three phones | Start iteration 2 in week 11 |
| One or two criteria fail on one phone | Record in the compatibility matrix with the fallback; start iteration 2 |
| Any criterion fails on every phone, or OS3 or OS4 is incomplete | Iteration 2 does not start. Week 11 is spent here. Drop is reduced to LAN only (spec cut order) |

---

## 7. Iteration 2: PhoneFusion Drop (M6 to M7, weeks 11 to 13)

### 7.1 M6 Drop core (weeks 11 to 12): D1, D2, D3, D5, D6, D7, D4 on LAN, OS7

**Goal.** Two phones on one network exchange files with consent and checksums; the laptop is a peer.

| Lane | Work |
|---|---|
| P | **Beacon (D1, D2, G18).** Manufacturer data: 1 byte version and mode, 8 byte nonce, 8 byte tag. In My devices mode the tag is a keyed hash of the nonce under a key shared at pairing, so only paired devices recognise it. In Everyone mode the tag is random and the name is fetched after connecting. Nonce and address rotate every 15 minutes. Hidden mode stops advertising. Everyone mode switches itself off after 10 minutes |
| P | **mDNS** service record carrying the same payload for devices on one network |
| P | **First contact (D6).** TLS with unknown self-signed certificates, then a six-digit code derived from both certificate fingerprints shown on both screens. On confirmation the fingerprints enter the trust lists. My devices distribution through the laptop (G17) |
| P | **Offer and accept (D3).** After the handshake the sender sends names, sizes, types and one thumbnail. Nothing is created on disk until Accept. Decline closes the connection. Own devices accept automatically |
| A | Drop service in the companion: share-sheet target, device list, receive notification with Accept and Decline, progress, history. Works with none of Mirror's special permissions, so a second phone needs no laptop |
| W | **Laptop as a peer (D7).** BLE scan and, where the adapter supports it, advertising. Receive prompt as a toast with Accept and Decline. Send from the tray and the quick panel |
| P | **Transfer (D5).** The iteration 1 file channel, with the sender now dialling the receiver. Phone to phone uses the Kotlin pipeline on both ends |
| P | **OS7 lock manager.** A fixed rank for every lock; in debug builds, a wrapper that records owners and waiters and reports any cycle. Tie-break for simultaneous two-way operations: the device with the lower identifier proceeds, the other waits. A test that provokes a deadlock with ordering switched off, to show detection |
| Q | Extend fuzz tests to offer and first-contact messages. Threat model updated with G19 and G20. Visibility tests: Hidden is invisible; My devices is visible only to paired devices |

**Gate M6.** Two phones on one network exchange a file with consent; declining leaves nothing behind; the laptop sends a folder of photos and every file passes its checksum. If discovery over BLE is unreliable on a phone pair, that pair uses mDNS only and the matrix says so.

### 7.2 M7 Drop direct (week 13): D4 direct, D5 resume, OS5 cache, OS6 if on schedule

| Lane | Work |
|---|---|
| A P | **Wi-Fi Direct.** The receiver creates a group with a generated name and password; these cross to the sender over a BLE connection (G19); the sender joins; mutual TLS then runs inside the group as on a LAN. **Hotspot fallback**: local-only hotspot, credentials shown as a QR code |
| P | **Resume.** Walking out of range pauses; on return the verified-chunk record restarts the transfer where it stopped. Tested by switching Wi-Fi off mid-transfer |
| P | **OS5 block cache.** Keyed by file and block number; FIFO, least recently used and Clock behind one interface; an access-trace recorder; a simulator that replays a trace at any cache size. Built whether or not the phone drive is (G4) |
| W | **OS6 phone drive (F28)** only if M6 closed on time: answer directory listings and ranged reads through the cache. Otherwise deferred to M9 or cut |
| Q | Run **E6** at 1, 5 and 10 metres with Quick Share on the same phones as the baseline. Run **E11** on recorded traces. Start the 24-hour idle part of **E7** |

**Gate M7 (the iteration 2 beta).** Run the five acceptance criteria in spec section 5.2. If Wi-Fi Direct fails between the two test phones, try a second pair; if it still fails, the demo uses the hotspot fallback and Wi-Fi Direct is reported as limited to tested pairs (spec risk table).

---

## 8. Experiments calendar

Each experiment runs when its subject first works, so its result can set a default. Week 14 repeats each one cleanly on the final build.

| ID | First run | Needs | Feeds |
|---|---|---|---|
| E1 | Week 2 (stock baseline), week 6 (full) | 240 fps camera, three links | Latency targets; the research question |
| E3, E4 | Week 6 | Presets, encoder list from S7 | Preset values (F18) |
| E2 | Week 8 | OS1 priority and affinity, OS2 scheduling-group readout | Default priority class |
| E5 | Week 10 | Pipeline with both I/O models; plain ADB push baseline | Worker count, chunk size, I/O model |
| E10 | Week 10 | OS3 replay mode; one confirming run on a real link | Default scheduling policy |
| E8 | Week 10, repeated week 15 | Self-healing complete | Reliability table; compatibility matrix |
| E9 | Weeks 11 to 12 (five new people), week 15 (three more, after fixes) | Iteration 1 beta | Wizard fixes; median setup time |
| E7 | Weeks 12 to 14 | One-hour sessions per preset; 24-hour idle run | Overhead table; F29 and D11 claims |
| E6 | Week 13 | Drop on LAN and direct | Drop comparison table |
| E11 | Week 13 | OS5 cache and trace simulator | Cache policy and size |

Rules for every run: raw data saved as CSV under `/experiments` with the build number, phone, link and date; at least 30 samples where the spec says so; median and 95th percentile reported; the chart is generated by a script from the CSV, never drawn by hand.

---

## 9. Closing milestones (weeks 14 to 16)

### M8 Experiments (week 14)
Clean re-run of E1 to E11 on the release-candidate build. Results table complete. Each performance target in spec section 9.3 marked met, missed (with the measured value), or revised.

### M9 Hardening (week 15)
Fix first, then add. Order of work:

1. Defects from E8, E9 and the soak test.
2. Two-hour soak with no crash and flat memory, on the final build.
3. Compatibility matrix and per-brand guides finalised.
4. Store submission (S9 result) or the direct installer.
5. Should items, in this order and only while the build stays stable: OS8 process split, F23 polish, F12, F21, F30, F24, F14, F28 with OS6, F22, D8 to D11.

### M10 Hand-in (week 16)
Report (design, OS concept analysis from spec section 8, threat model, results, limits), protocol specification, user guide, compatibility matrix, recorded demo, slides. The demo script is the two acceptance lists, run in order.

---

## 10. Scope by team size

The Must work is roughly 150 person-days by this plan's own estimate (M1 10, M2 20, M3 20, M4 20, M5 25, M6 20, M7 12, M8 to M10 about 25). That figure is an estimate, not a measurement.

| Team | Realistic outcome |
|---|---|
| Four people | Everything Must in both iterations, the OS core through OS5, all eleven experiments, and the first few Should items in M9 |
| Three people | As above with OS6 to OS8 and most Should items cut |
| Two people | Iteration 1 in full; Drop on LAN only (M6 without Wi-Fi Direct); E6 reduced to LAN |
| One person | Iteration 1 Must features with OS1 to OS4, experiments E1 to E5 and E10; Drop presented as a designed protocol with a LAN prototype. Raise spec decision 6 ("is iteration 2 graded") with the instructor in week 1 |

Cut order when a gate slips (the spec's, with this plan's additions in bold): Stretch items; D8 to D11; Mirror Should items with no OS topic; OS6 to OS8; Wi-Fi Direct. **F23's toggle stays as long as S3 passed, because the reboot budget depends on it. The OS5 cache simulator stays, because E11 depends on it.** Never cut OS1 to OS4, E1 to E5 or E10.

---

## 11. Decisions

### Decided (30 December 2026)

| Decision | Choice | Reason |
|---|---|---|
| Wireless link order (G8) | Encrypted wireless debugging first; `adb tcpip` only on networks marked private | It is the only wireless mode that is encrypted and can return after a reboot |
| TLS version (G7) | TLS 1.3 where both ends support it, otherwise TLS 1.2 with ECDHE and AES-GCM or ChaCha20 | Keeps Windows 10 and Android 8 to 9 in scope without third-party cryptography |
| Baseline scope | Plan to the two-person row of section 10: iteration 1 in full, Drop on LAN only. Wi-Fi Direct, OS6 to OS8 and the Should list are added only if gate M5 closes on time | Safe at any team size; a larger team adds scope at a gate, nobody has to cut at one |
| Window hosting (section 5.3) | Aim for option 1 (re-parent); the week 1 spike confirms or falls to option 2 | Only option that gives per-app taskbar identity, drop interception and overlays |
| Order of the OS core | OS1, OS4, OS3, OS2, then OS5 | Process management, synchronisation and scheduling carry the most weight in a typical OS course; reorder if the instructor says otherwise |
| Repository | New folder `PhoneFusion` with its own git repository; the spec PDF and this plan move into its `/docs` | Removes the semicolon and the Desktop-wide repo |
| Test phones | Start with whatever phones are on hand; borrow to reach three makers by week 2 | Week 2 tests are per phone, so more phones can be added later |

### Still needed from people, before week 1

| Decision | Why it cannot wait |
|---|---|
| Instructor accepts building on scrcpy with the section 8 boundary | The whole plan rests on it |
| Whether iteration 2 is graded | Decides how much of weeks 11 to 13 can be given back to iteration 1 |
| Who registers the Microsoft Store and Android limited-distribution accounts | S9 needs the Store account in week 2 |
