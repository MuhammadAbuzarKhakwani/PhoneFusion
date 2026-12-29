# Engine flags used by PhoneFusion

Checked against `scrcpy --help` of the pinned release (5.2) on 30 December 2026.
All flags are produced in one place: `desktop/PhoneFusion.Core/Engine/EngineOptions.cs`.
After an engine upgrade, re-run the check and update this table.

| Need | Flag | In 5.2 |
|---|---|---|
| Choose the phone | `--serial` | yes |
| Window title, position, size | `--window-title`, `--window-x`, `--window-y`, `--window-width`, `--window-height` | yes |
| Borderless window (for hosting) | `--window-borderless` | yes |
| Control-only session | `--no-video`, `--no-audio`, `--no-window` | yes |
| App on its own virtual display | `--new-display`, `--start-app` | yes |
| Resizable virtual display | `--flex-display` | yes |
| Keep app content when the display closes | `--no-vd-destroy-content` | yes |
| Phone screen off, phone kept awake | `--turn-screen-off`, `--stay-awake` | yes |
| Any-language keyboard, virtual mouse | `--keyboard=uhid`, `--mouse=uhid` | yes |
| Quality presets | `--max-fps`, `--max-size`, `--video-bit-rate`, `--video-codec` | yes |
| Buffering (experiment E3) | `--video-buffer`, `--audio-buffer`, `--audio-output-buffer` | yes. Note: the video flag is `--video-buffer`, not `--display-buffer` |
| Frame-rate log lines for the dashboard | `--print-fps` | yes |
| App list | `--list-apps` | yes |
| Recording | `--record` | yes |

ADB: the private server is started as `adb -P <port> nodaemon server` and clients find it through
`ANDROID_ADB_SERVER_PORT`. The engine is pointed at the bundled ADB with the `ADB` variable.
Both verified by `EngineIntegrationTests`.

Still to check with a phone attached: exit codes on window close versus device loss; whether bitrate
can change mid-session (plan item G15).
