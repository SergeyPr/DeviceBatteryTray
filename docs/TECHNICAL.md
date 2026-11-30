# Technical notes

Details behind the [README](../README.md): where battery levels come from, how devices are kept
asleep, and what the app is (and is not) allowed to do.

## Battery sources

| Source | Typical devices | Device traffic |
|---|---|---|
| Windows Bluetooth battery property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` | Classic Bluetooth audio (HFP), LE devices with the Battery Service | none: the value is cached by Windows |
| Standard HID battery usage (Generic Device Controls `0x06:0x20`, Battery System `0x85:0x65`) | Bluetooth keyboards and mice that declare it, e.g. Keychron K2 | one HID GET_REPORT, only when allowed (below) |
| Apple "proximity pairing" BLE advertisements (manufacturer `0x004C`, type `0x07`) | AirPods | none: the earbuds broadcast it anyway; the app only listens |
| Switch Pro "device info" reply (subcommand `0x02`) | Bluetooth controllers acting as a Nintendo Switch Pro Controller, e.g. 8BitDo Ultimate 2C Bluetooth | one output report and its reply, **only with the user's permission**, when allowed (below) |

When Windows has a level for a device, it is used and no HID request is sent: it costs the device
nothing, and some devices declare a HID battery field without filling it (the 8BitDo Ultimate 2C
Wireless over Bluetooth always reports 0 there, while its Battery Service gives the real level). The
HID field is read only for devices Windows has no level for, such as the Keychron K2.

Replies whose report ID differs from the requested one are rejected; some keyboards answer
GET_REPORT with unrelated reports in rotation.

## AirPods advertisements

Windows keeps no battery level for AirPods. The earbuds broadcast their state several times a second
in a BLE advertisement, which the app receives with a passive `BluetoothLEAdvertisementWatcher`
(passive mode sends no scan requests, so nothing is transmitted at all).

- **When:** only while a classic Bluetooth Apple device is connected, for 10 seconds right after it
  connects, on "Refresh now", and otherwise every 5 minutes (`PollPolicy.ShouldScanAdvertisements`).
- **Layout** (after the company id; not documented by Apple, confirmed on AirPods 4, model `0x201B`):
  `[0]` type `0x07`, `[1]` length, `[3..4]` model (little-endian), `[5]` status (bit `0x20`: left
  bud in the low nibble of `[6]`), `[6]` bud levels as nibbles, `[7]` charging flags (high nibble:
  left/right/case) and case level (low nibble). A nibble of 0..10 is 0..100 %, 15 means not
  reported. The encrypted rest of the payload is never read.
- **Which earbuds are yours:** advertisement addresses are random, so a sender is accepted only if
  its model equals the PID in the connected device's id (`BTHENUM\{...}_VID&0001004C_PID&201B`), it was
  heard at least twice, and its signal is at least -80 dBm; the strongest such sender wins.
- **Case:** the case level is only broadcast while a bud is in the open case. The last value is kept
  and the tooltip shows its time when it is older than the bud levels.
- **Privacy:** nearby people's earbuds are heard too. The app never logs addresses or payloads, only
  the parsed levels of the matched device.

## Switch Pro controllers

A controller that connects over Bluetooth as a Nintendo Switch Pro Controller declares no battery in
its HID description and Windows keeps no level for it. Its simple input report (`0x3F`) has no battery
either; the level comes only in reply to a request. This is the one case where the app writes to a
device, and only after the user's consent.

- **Consent:** the menu item **Allow battery requests** appears only in the menu of a detected
  controller that passed every identity check below. **Turning it on is the user's consent to these
  requests and acceptance of the risk** (see the README). One permission covers all such controllers;
  it is stored as `SwitchProRequests` in `settings.json` and can be withdrawn from the same item.
  Without it the controller is shown greyed out with no level, and nothing is sent.
- **Identity checks, all required before any write** (`SwitchProProtocol`):
  1. The HID interface belongs to the Bluetooth HID service with vendor source USB-IF, VID `057E`,
     PID `2009` (`{00001124-...}_VID&0002057E_PID&2009`). USB is excluded: there the controller needs
     a handshake the app never sends.
  2. Its descriptor, read from Windows without device traffic, is exactly a Pro Controller's: top-level
     usage Gamepad (`0x01:0x05`), input reports of 362 bytes including vendor reports `0x21` and `0x30`
     (page `0xFF01`), output reports of 49 bytes including vendor report `0x01`. The check is repeated
     on the handle that is written to.
  3. The reply is accepted only as report `0x21` with ACK `0x82`, subcommand `0x02` and controller
     type `0x03` (Pro Controller).
- **The request** (`SwitchProProtocol.DeviceInfoRequest`), the only bytes the app can send:
  `01 <counter 0..F> 00 01 40 40 00 01 40 40 02` followed by zeros to 49 bytes: output report `0x01`,
  neutral rumble data (the motors stay still), subcommand `0x02` "request device info", which only
  reads. Subcommands that change the controller (input mode, SPI flash writes such as `0x11`/`0x12`)
  are not in the code. `DeviceWriteGuardTests` fails if any code other than `SwitchProSource` writes
  to a stream or if a device-write function (`WriteFile`, `DeviceIoControl`, `HidD_SetFeature`,
  `HidD_SetOutputReport`) is imported.
- **The reply:** byte 2, high nibble: level 0..8 in steps of 2 (bits 3..1) and charging (bit 0). Shown
  as 100 / 75 / 50 / 15 / 5 %: the upper levels follow SDL (level / 8); "critical" (2) and "empty" (0)
  sit below the default low and critical thresholds so the usual warnings appear. Bytes after the
  controller type hold its Bluetooth address and are never read or logged.
- **When:** the same rules as a HID request (below). Tested with Steam and a game running: Steam and
  the game left the controller in its simple report mode, the request did not interrupt the input
  stream, and no input glitch was noticed.

## Power-safe polling

The app must never wake a sleeping device or keep it awake.

- Every minute it reads only state Windows already holds (connection flags, cached battery levels).
- A HID request, or a Switch Pro request (with permission), is sent only to a connected device, and
  only right after it reconnects (the user just woke it) or while the user has been active in the
  last 60 seconds.
- At most one successful request per device per 30 minutes (configurable), with a 5-minute
  back-off after a failed attempt. Manual "Refresh now" follows the same rules.
- A sleeping classic Bluetooth device keeps its HID collections in Windows but reports
  "not connected" (`{83DA6326-97A6-4088-9453-A1923F573B29} 15`); that flag gates requests.

## Device pictograms

The type comes from the device container category Windows assigns (`Input.Keyboard`,
`Input.Mouse`, `Audio.Speakers`, ...) or, for classic Bluetooth, the Class of Device. The user can
override it per device. Pictograms are glyphs from the Segoe Fluent Icons font (Segoe MDL2 Assets
on Windows 10), drawn in the taskbar's ink colour; muted amber and red mark low and critical charge.
All states: [icon-preview.png](icon-preview.png).

## Security properties

- No network code: no update checks, telemetry or uploads. `NoNetworkGuardTests` fails if the app
  references a `System.Net*` or `System.Diagnostics.Process` assembly, imports a DLL other than
  `cfgmgr32`, `hid`, `kernel32`, `user32`, `shell32`, or uses any WinRT namespace outside
  `Windows.Devices.Bluetooth(.Advertisement)`, `Windows.Foundation(.Collections)` and
  `Windows.Storage.Streams` (WinRT has its own networking that bypasses `System.Net`).
- No child processes, no installer, no auto-update.
- Native DLLs load from System32 only (`DefaultDllImportSearchPaths`).
- Devices are opened with zero access rights and nothing is written to them, with one exception the
  user must allow: the Switch Pro device-info request ([Switch Pro controllers](#switch-pro-controllers)),
  the only code that opens a device for writing.
- No third-party packages in the app; MSTest is used by the test project only. The only extra
  reference is Microsoft's Windows SDK projection (`Microsoft.Windows.SDK.NET.Ref`), which the
  `net10.0-windows10.0.19041.0` target framework brings in; its version is pinned with
  `WindowsSdkPackageVersion`, so a new one is never picked up silently (update it by hand). It adds
  about 25 MB to the exe.
- The exe carries its version and source commit (shown in the menu header), so a binary can be
  traced to the exact source it was built from.

## Files and registry entries

| Location | Content |
|---|---|
| `%APPDATA%\DeviceBatteryTray\settings.json` | language, interval, thresholds, hidden devices, icon types, Switch Pro battery-request permission |
| `%LOCALAPPDATA%\DeviceBatteryTray\log.txt` | local diagnostics, capped at 256 KB |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DeviceBatteryTray` | only when "Start with Windows" is on |

## Localisation

UI text lives in `src/DeviceBatteryTray/Ui/Strings.resx` (English) and `Strings.<lang>.resx`
(fr, es, de, ru, uk, be). The language follows the Windows display language, falls back to
English, and can be changed from the menu. `LocalizationTests` fails if a translation is missing
or a format placeholder is lost.

## Build and release

| Workflow | Trigger | Does |
|---|---|---|
| `build.yml` (Build) | push to `main`, pull requests | lints all YAML with `yamllint` (rules in `.yamllint`: invalid YAML and duplicate keys fail, style findings are warnings only; the tool is pinned by hash in `.github/yamllint/requirements.txt`); builds, runs all tests, checks the exe carries `X.Y.Z+<commit>`, writes `SHA256SUMS.txt`. On `main` also: a signed [build provenance attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations), the exe kept as a 90-day artifact, and a **build tag** (below). Pull requests: no tag, 14-day artifact |
| `release.yml` (Release) | **Actions > Release > Run workflow > Use workflow from > Tags**, pick a build tag; nothing to type | checks the tag, its commit (on `main`), its Build run and that `vX.Y.Z` is free; downloads that run's exe, verifies its checksum and attestation, creates tag `vX.Y.Z` on the same commit and publishes the GitHub release with that exe |

**Build tags.** Every successful Build of `main` tags its commit `yyyy.mm.dd_nn`: the UTC date and a
two-digit number counting that day's builds (`2026.11.30_01`, `2026.11.30_02`, ...). The tag is
annotated with the version (`<Version>` of that commit) and the Build run; the exe of that build shows
the tag in its menu, e.g. `DeviceBatteryTray 1.2.0 (2026.11.30_01)`. Builds of `main` run one at a time,
so two builds never get the same number; a cancelled build uses no number.

- Only official GitHub actions are used, each pinned to an exact commit; Dependabot proposes
  updates as pull requests.
- Every job gets the minimum permissions it needs; only the tagging and release jobs can write.
  Code under test never holds a writing or signing token: the job that builds and tests is
  read-only, and the attestation and tagging jobs run only for `main` and run no repository code.
  Release accepts only an exe attested by `build.yml` for `refs/heads/main`.
- The SDK version is pinned in `global.json`, so Build and local builds use the same compiler.
- C# style: `.editorconfig` sets 4-space indentation and a 120-character line guide for editors;
  the build does not enforce the line length, and older lines longer than that are wrapped when touched.
- To release: change `<Version>` in `src/DeviceBatteryTray/DeviceBatteryTray.csproj` in a commit
  (semantic versioning: patch for fixes, minor for new features, major for incompatible changes),
  merge it to `main`, wait for its Build, then run Release from that build tag. The release
  publishes exactly the exe Build tested; it is not built again. A version can be released once: a
  later build with the same `<Version>` is refused until the version is raised. Build keeps the exe
  for 90 days; an older build tag cannot be released (push a new build instead).
- Release tags cannot be moved or deleted, and `main` cannot be force-pushed (repository rulesets).

Verify a downloaded release:

```powershell
Get-FileHash .\DeviceBatteryTray.exe -Algorithm SHA256   # compare with SHA256SUMS.txt
gh attestation verify .\DeviceBatteryTray.exe -R konstantinpovaliaev/DeviceBatteryTray
```

## Code map

| Area | Files |
|---|---|
| Device tree, properties | `Native/DeviceProperties.cs`, `Battery/DeviceTopology.cs` |
| HID battery reading | `Battery/HidBatterySource.cs`, `Battery/HidValueMath.cs` |
| AirPods advertisements | `Battery/AppleBleSource.cs` (listening), `Battery/AppleProximity.cs` (parsing, matching) |
| Switch Pro controllers | `Battery/SwitchProSource.cs` (discovery, the request), `Battery/SwitchProProtocol.cs` (identity checks, request bytes, parsing) |
| When to ask a device | `Battery/PollPolicy.cs` |
| Merging and state | `Battery/BatteryPoller.cs` |
| Tray icons and menu | `Ui/TrayIcon.cs`, `Ui/TrayIconManager.cs`, `Ui/IconRenderer.cs`, `Ui/TrayApplicationContext.cs` |

To add a device-specific source, implement discovery and reading next to
`Battery/HidBatterySource.cs`, merge its readings in `Battery/BatteryPoller.cs`, and gate every
request that reaches the device through `Battery/PollPolicy.cs`.
