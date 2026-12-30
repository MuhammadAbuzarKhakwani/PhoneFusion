# PhoneFusion compatibility

What has been tested, what is expected to work and why, what is known not to work, and what depends
on the phone, the computer or the network. Measurements and dates are in `compat/devices.md`; this
file is the summary a person deciding whether to try PhoneFusion needs.

The words are used strictly:

- **Tested** means it was run by this project on real hardware and the result was observed.
- **Expected** means there is a stated reason to think it works, and nobody on this project has tried it.
- **Not working** means it was tried and failed, or the platform rules it out.

## 1. Tested

One phone and one laptop. Nothing else.

| | |
|---|---|
| Phone | Motorola moto g stylus (2025), Android 15 (API 35), arm64 |
| Computer | Laptop, Intel Core i5-8350U with integrated graphics, 16 GB, Windows 11 Pro build 26200, 64-bit |
| Engine | scrcpy 5.2, unmodified, with the ADB it ships |

On that pair:

| Feature | Result |
|---|---|
| Phone screen in a window, mouse and keyboard control | Works, by cable and over Wi-Fi |
| Sound on the laptop, or left on the phone | Works (reported by ear, not measured by instrument). Both at once is offered in the menu and has no recorded test |
| Phone front and back camera in a laptop window | Works |
| Recovery when the engine is killed or the cable is re-plugged | Works, window back in about 2 s |
| Move from cable to Wi-Fi without a restart; start with no cable when the phone is already listening | Works |
| Find the phone through its own hotspot | Works |
| Phone app installed over the cable with no prompt on the phone; control link | Works |
| Dashboard with the phone's processor, memory, battery and process figures | Works. Memory-pressure figures are refused by this phone and shown as unavailable |
| Two-finger touchpad swipes as finger swipes | Works on a Synaptics touchpad, checked mostly by replaying recorded strokes |
| Fingerprint unlock through Windows Hello | Works, with a fallback path that is slower; the first two quick attempts once failed for a reason not found |
| Calls through the laptop | Experimental. Caller to laptop was captured; laptop to caller was heard by one of six methods. Speech both ways with the finished feature is not confirmed, and echo is not solved |

Delay between a touch and the picture changing: median 75 to 84 ms by cable and on a direct Wi-Fi link.
Several engine settings were tried and none lowered it.

The package made by `scripts/package.ps1` was checked on the same laptop only: built, unpacked to
another folder, started far enough to write its start-up report. It has **not** been run on a second
computer or with a second phone.

## 2. Expected to work, not tested

| What | Why it is expected | What could still go wrong |
|---|---|---|
| Windows 10, version 2004 (build 19041) or later, 64-bit | The app is built against that Windows version, and the package carries its own .NET 10 runtime, which supports Windows 10 | Never started on Windows 10. Fingerprint unlock needs Windows Hello to be set up |
| Windows 11 on other hardware | Same system as the test laptop | Picture decoding uses Direct3D 11; a computer without a working graphics driver falls back to slower software decoding |
| Other Android 13, 14, 15 and 16 phones | Same Android interfaces as the test phone; the engine supports them | Maker changes to Android: see section 4 |
| Android 8 to 12 phones | The phone-side programs are built for Android 8.0 (API 26) and later; the engine supports Android 5.0 and later | Fewer features (table below). The touch injector reaches into Android's internals, which differ between versions; it has only run on Android 15 |
| A computer where another user, or a non-administrator, runs it | Nothing is installed machine-wide and nothing asks for administrator rights | Company-managed computers often block unsigned programs |

Features by Android version. The first three rows are the engine's documented limits; the last two
come from this project's own code.

| Feature | Needs |
|---|---|
| Screen, mouse, keyboard | Android 5.0. Typing uses a virtual hardware keyboard, which the engine's documentation says may fail on old versions |
| Phone sound on the laptop | Android 11. On Android 11 itself the phone must be unlocked when the window opens |
| Phone camera in a window; sound on laptop and phone at once | Android 12 for the camera; Android 13 for both at once |
| Phone app, dashboard, touchpad swipes, lock detection, fingerprint unlock | Android 8.0 |
| Calls through the laptop | Android 13, and a phone whose audio hardware offers the call's send and receive paths to the system (section 4) |

PhoneFusion reads the phone's Android version when it connects and lists in the status window what
that version rules out.

## 3. Known not to work

| What | Why |
|---|---|
| iPhone, iPad | PhoneFusion is built on Android's debugging connection. There is no equivalent on iOS |
| 32-bit Windows; Windows 8.1 and older | The package is 64-bit only and its .NET runtime does not run on those systems |
| Windows on ARM | Not built for it. The 64-bit Intel build may run under Windows 11's emulation; untested |
| Using the phone without ever enabling USB debugging | Android offers no other way for a computer to see and control the screen. It is a one-time step on the phone and cannot be done from the computer |
| Wi-Fi after a phone restart, without the cable | Android forgets the network debugging setting at every restart. Plug the cable in once |
| The lock screen's PIN pad, banking apps, paid video | Android hides these screens from every capture. The window shows black. Seen on the test phone's PIN pad |
| A second phone at the same time | The app uses the first ready phone it finds. Not designed for two |
| Phone and another ADB program at once on the cable | Only one ADB server can hold a phone on USB. Android Studio or another mirroring tool can take it away. The status window says when another ADB is running |
| Memory-pressure figures on the dashboard | Refused to the debugging user on the test phone; shown as unavailable |

## 4. Depends on the phone maker

None of this could be tried here. It comes from the makers' documentation and the engine's own
troubleshooting notes, and it is where "any Android phone" stops being true.

| Maker | What differs |
|---|---|
| Xiaomi, Redmi, POCO | Needs two extra switches in Developer options, "USB debugging (Security settings)" and "Install via USB", which may require a Xiaomi account and a SIM card. Without them the screen shows but clicks are ignored and the phone app cannot be installed |
| OPPO, realme, OnePlus | May need "Disable permission monitoring" in Developer options for control and for the phone app's permissions |
| Samsung | Auto Blocker (on by default on recent models) greys out USB debugging until it is switched off. Samsung's own USB driver may be needed on Windows |
| Huawei, Honor | May need "Allow ADB debugging in charge only mode". Some models need the maker's driver suite |
| Any maker with aggressive battery saving | The phone app is asked to be exempt from battery optimisation, but some makers stop background apps anyway. The link then reconnects each time; lock detection may lag |
| Any maker | Where the USB debugging switch lives. The app and "Read me first.txt" carry the paths for the common makes |

Features that depend on hardware or on the maker's build of Android:

- **Calls through the laptop.** Needs the phone's audio hardware layer to expose the telephony send and
  receive paths, which the maker decides. The test phone exposes them and the feature is still not
  confirmed both ways there. Expect it not to work on most phones. It is on by default; switch it off
  with `"CallsThroughLaptop": false` in `%LOCALAPPDATA%\PhoneFusion\settings.json`.
- **Fingerprint unlock.** Types the PIN on the phone's lock screen after one upward swipe. A lock screen
  laid out differently (a pattern, a password with a different confirm key, a maker's own lock screen)
  may not accept it. Only a numeric PIN on a Motorola lock screen has been tried.
- **Video encoder.** Each phone has its own hardware encoder. The engine picks one automatically; some
  phones need a different encoder or a smaller picture, which PhoneFusion does not yet offer in its menu
  beyond the quality presets.
- **Touchpad swipes.** Depend on what the laptop's touchpad driver sends. Tuned on one Synaptics touchpad.
- **USB driver.** Most current phones are recognised by Windows without a download. Where they are not,
  the status window says that Windows sees the phone but has no driver for it.

## 5. Depends on the network

- Over Wi-Fi the median delay matched the cable in our tests, but the worst moments did not: through a
  busy 2.4 GHz home extender, single commands took up to half a second. On the phone's own hotspot the
  worst was about 0.1 s. Smoothness over Wi-Fi is the network's, not PhoneFusion's, to give.
- Networks that keep devices apart from each other (guest Wi-Fi, many university and office networks)
  will not let the computer reach the phone. Use the cable or the phone's hotspot.
- The Wi-Fi connection is Android's network debugging on port 5555. It is not encrypted and stays open
  until the phone restarts. Android still asks before letting a computer in that it has not allowed
  before. Use it on a home network or the phone's hotspot. `"Wireless": false` in the settings file
  keeps PhoneFusion on the cable.

## 6. Depends on the computer

- **Unsigned.** The package is not code-signed. Windows SmartScreen shows "Windows protected your PC" on
  first start and some antivirus products quarantine tools that control phones (the bundled `adb.exe`
  in particular). The app reports missing engine files by name when that happens.
- **Windows Hello.** Fingerprint unlock is offered only where Windows Hello is set up.
- **Ctrl+Alt+P** may already belong to another program; the tray icon does the same.
- **First start** after unpacking was slow once on the test laptop (13 s before the engine answered),
  probably the antivirus scanning new programs.

## 7. What the package does not yet include

- Release builds of the two Android packages. The package carries debug builds (signed with the
  standard debug key). They install and run the same way; a public release would need a signing key
  kept by the project.
- An installer in the Windows sense (MSI or MSIX) and automatic updates. The package is a folder with
  an optional per-user copy-and-shortcut script.
- A second tested phone. Until at least two more makes have been through the steps in "Read me
  first.txt", every line in sections 2 and 4 is a prediction.
