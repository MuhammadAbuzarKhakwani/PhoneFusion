# PhoneFusion against Apple's iPhone features

A feature-by-feature record of where PhoneFusion stands against what Apple offers between an iPhone
and a Mac. "Working" means it has been run on a real phone. "Built" means the code exists and is tested
on the laptop but is not yet connected end to end. Last updated 29 December 2026.

## iPhone Mirroring

| Apple feature | PhoneFusion | State |
|---|---|---|
| Phone screen in a window, controlled by mouse | Same | Working (Motorola, Android 15, USB) |
| Typing with the computer's keyboard | Same, through a virtual hardware keyboard | Working for English; other scripts not yet tested |
| Phone sound through the computer | Same, with a choice Apple does not give: laptop, phone, or both | Laptop route working; "both" starts without error but has not been listened to |
| Resizable window | Same | Working |
| Rearranging the home screen from the computer | Same (it is ordinary control of the screen) | Working |
| Phone stays locked and dark while in use | Phone screen is switched off, but the phone is unlocked and the power button wakes it | Working; cannot be made identical (see limits) |
| Open a phone app from the computer's launcher | Each phone app in its own window, opened from a search box | Proven possible on this phone (Settings opened on its own display); the launcher itself is not built |
| Notifications on the computer, click to open the app | Windows notifications from the phone | Not built (needs the phone app) |
| Reply to a message from the notification | Same | Not built |
| Drag files in and out of the phone window | Same | File transfer engine built and tested (1 GB verified); not yet connected to the window or the phone |
| Shared clipboard | Same | The engine syncs text automatically; not yet tested by hand |
| Connects by itself, wirelessly | After one cable setup, connect over Wi-Fi without touching the phone | Not built |
| Ask for a password or fingerprint per session | Windows Hello prompt | Not built |
| Live Activities in the menu bar | No direct equivalent on Android | Not planned |

## Related Apple features

| Apple feature | PhoneFusion | State |
|---|---|---|
| Continuity Camera: phone camera on the computer | Phone's front or back camera in a laptop window | Working. Using it as the webcam inside a video-call app needs a Windows virtual camera and is not built |
| Choosing between the computer's and the phone's camera | Camera menu: phone back, phone front, or laptop camera | Working (the laptop choice opens the Windows Camera app) |
| AirDrop | PhoneFusion Drop | Not built; reuses the file transfer engine |
| Phone calls and text messages on the computer | None | Outside the project's scope by decision |

## What Apple can do and no outside product can

These follow from Android's rules, not from missing work. They apply equally to every other tool that
is not made by the phone's manufacturer.

| Apple | Why PhoneFusion cannot match it | What it does instead |
|---|---|---|
| No setup at all | Android gives screen control only to the system, the phone maker, or the debugging connection | One 60-second step, once: switch on USB debugging and tap Allow |
| Phone remains locked | The phone must be unlocked for apps to run | Screen switched off; a persistent notice on the phone |
| Unlock with fingerprint or face from the computer | Biometrics never leave the phone's secure hardware | PIN typed from the laptop, or unlock on the phone |
| Banking apps and paid video | The app forbids capture; the window shows black | Explain it in the window (Apple has the same limit for paid video) |
| One-time passwords in notifications | Android 15 and later hide them from every outside app | Show that a code arrived; open the app to read it |

## Where PhoneFusion can do more than Apple's

- Works with any Android phone and any Windows laptop, with no account.
- Sound can stay on the phone, go to the laptop, or play on both.
- Several phone apps in separate windows at once.
- A live dashboard of the phone's CPU, memory and processes (planned).
- Quality presets, including the phone's full 120 frames a second.
