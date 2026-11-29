# Technical notes

Details behind the [README](../README.md): where battery levels come from, how devices are kept
asleep, and what the app is (and is not) allowed to do.

## Battery sources

| Source | Typical devices | Device traffic |
|---|---|---|
| Windows Bluetooth battery property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` | Classic Bluetooth audio (HFP), LE devices with the Battery Service | none: the value is cached by Windows |
| Standard HID battery usage (Generic Device Controls `0x06:0x20`, Battery System `0x85:0x65`) | Bluetooth keyboards and mice that declare it, e.g. Keychron K2 | one HID GET_REPORT, only when allowed (below) |
| Apple "proximity pairing" BLE advertisements (manufacturer `0x004C`, type `0x07`) | AirPods | none: the earbuds broadcast it anyway; the app only listens |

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

## Power-safe polling

The app must never wake a sleeping device or keep it awake.

- Every minute it reads only state Windows already holds (connection flags, cached battery levels).
- A HID request is sent only to a connected device, and only right after it reconnects (the user
  just woke it) or while the user has been active in the last 60 seconds.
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
- Devices are opened with zero access rights; nothing is ever written to a device.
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
| `%APPDATA%\DeviceBatteryTray\settings.json` | language, interval, thresholds, hidden devices, icon types |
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
| `ci.yml` | push to `main`, pull requests | builds, runs all tests, keeps the exe as a 14-day artifact; lints all YAML with `yamllint` (rules in `.yamllint`: invalid YAML and duplicate keys fail, style findings are warnings only; the tool is pinned by hash in `.github/yamllint/requirements.txt`) |
| `release.yml` | **Actions > Release > Run workflow**, enter the version from `<Version>` in `DeviceBatteryTray.csproj` | checks the version (format, equal to the project version, tag not taken) and that CI passed on `main`, creates tag `vX.Y.Z`, builds and tests that tag, checks the exe carries `X.Y.Z+<commit>`, writes `SHA256SUMS.txt`, creates a signed [build provenance attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations), publishes the GitHub release |

- Only official GitHub actions are used, each pinned to an exact commit; Dependabot proposes
  updates as pull requests.
- Every job gets the minimum permissions it needs; only the release jobs can write.
- The SDK version is pinned in `global.json`, so CI and local builds use the same compiler.
- C# style: `.editorconfig` sets 4-space indentation and a 120-character line guide for editors;
  the build does not enforce the line length, and older lines longer than that are wrapped when touched.
- To release: change `<Version>` in `src/DeviceBatteryTray/DeviceBatteryTray.csproj` in a commit
  (semantic versioning: patch for fixes, minor for new features, major for incompatible changes),
  wait for CI on `main`, then run Release with the same version. Any other version is refused, so a
  local build of the released commit always reports the same version as the release.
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
| When to ask a device | `Battery/PollPolicy.cs` |
| Merging and state | `Battery/BatteryPoller.cs` |
| Tray icons and menu | `Ui/TrayIcon.cs`, `Ui/TrayIconManager.cs`, `Ui/IconRenderer.cs`, `Ui/TrayApplicationContext.cs` |

To add a device-specific source, implement discovery and reading next to
`Battery/HidBatterySource.cs`, merge its readings in `Battery/BatteryPoller.cs`, and gate every
request that reaches the device through `Battery/PollPolicy.cs`.
