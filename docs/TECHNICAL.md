# Technical notes

How the app gets battery levels, what it may send to devices, and how it is built and released.
User-facing information is in the [README](../README.md).

## Battery sources

| Source | Devices | Sent to the device |
|---|---|---|
| Windows Bluetooth battery property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` | classic Bluetooth audio (HFP), LE devices with the Battery Service | nothing: Windows caches the value |
| Standard HID battery usage (`0x06:0x20` Generic Device Controls, `0x85:0x65` Battery System) | keyboards and mice that declare it, e.g. Keychron K2 | one HID GET_REPORT, [when allowed](#power-safe-polling) |
| Apple proximity-pairing BLE advertisements (manufacturer `0x004C`, type `0x07`) | AirPods | nothing: the app only listens |
| Switch Pro "device info" reply (subcommand `0x02`) | controllers acting as a Switch Pro Controller, e.g. 8BitDo Ultimate 2C Bluetooth | one request, only with the user's permission, [when allowed](#power-safe-polling) |
| Keychron Ultra-Link 8K HID status | Keychron M6 8K over its 2.4 GHz USB receiver | up to two status requests, only with the user's permission, [when allowed](#power-safe-polling) |

- When Windows has a level for a device, it is used and no HID request is sent. Some devices declare a
  HID battery field without filling it: the 8BitDo Ultimate 2C Wireless over Bluetooth always reports
  0 there, while its Battery Service gives the real level.
- In a Bluetooth container, battery values on child nodes belong to their Bluetooth root in the Windows
  device tree. For a service with no root in its parent chain, its Classic or LE transport can identify the
  root only when that container has exactly one root of that transport. The app uses readings from
  connected roots when Windows reports one, and can display cached values when the device is offline.
- HID replies with a report ID other than the requested one are rejected; some keyboards answer
  GET_REPORT with unrelated reports in rotation.

## AirPods advertisements

Windows keeps no level for AirPods. The earbuds broadcast their state several times a second; the app
receives it with a passive `BluetoothLEAdvertisementWatcher`, which transmits nothing.

- **When:** only while a classic Bluetooth Apple device is connected: for 10 seconds right after it
  connects, on "Refresh now", and otherwise every 5 minutes.
- **Layout** (after the company id; undocumented, confirmed on AirPods 4, model `0x201B`): `[0]` type
  `0x07`, `[1]` length, `[3..4]` model (little-endian), `[5]` status (bit `0x20`: left bud in the low
  nibble of `[6]`), `[6]` bud levels as nibbles, `[7]` charging flags (high nibble: left/right/case)
  and case level (low nibble). A nibble of 0..10 is 0..100 %, 15 means not reported. The encrypted
  rest is never read.
- **Which earbuds are yours:** addresses are random, so a sender is accepted only if its model equals
  the PID of the connected device (`BTHENUM\{...}_VID&0001004C_PID&201B`), it was heard at least twice
  with at least -80 dBm; the strongest such sender wins.
- **Case:** reported only while a bud is in the open case; the last value is kept and the tooltip shows
  its time when it is older than the bud levels.
- **Privacy:** other people's earbuds are heard too; the app logs no addresses or payloads.

## Switch Pro controllers

A controller connected over Bluetooth as a Nintendo Switch Pro Controller declares no battery field,
Windows keeps no level for it, and its simple input report (`0x3F`) has none. The level comes only in
reply to a request sent with the user's permission.

- **Permission:** the menu item **Allow battery requests** appears only for a controller that passed
  the identity checks. Turning it on is the user's consent (see the README). It covers all such
  controllers and is stored as `SwitchProRequests` in `settings.json`. Without it the controller is
  shown greyed out and nothing is sent.
- **Identity checks before any write** (`SwitchProProtocol`):
  1. Bluetooth HID service with VID `057E`, PID `2009` (`{00001124-...}_VID&0002057E_PID&2009`). USB is
     excluded: there the controller needs a handshake the app never sends.
  2. The descriptor, read from Windows, is exactly a Pro Controller's: Gamepad (`0x01:0x05`), 362-byte
     input reports including vendor reports `0x21` and `0x30` (page `0xFF01`), 49-byte output reports
     including `0x01`. Checked again on the handle that is written to.
  3. Only a reply with report `0x21`, ACK `0x82`, subcommand `0x02` and controller type `0x03` is
     accepted.
- **The request** sent to the controller: `01 <counter 0..F> 00 01 40 40 00 01 40 40 02`,
  zero-padded to 49 bytes: output report `0x01`, neutral rumble data (motors stay still), subcommand
  `0x02` "device info", which only reads. Write and reply share a 1-second timeout.
- **The reply:** high nibble of byte 2: level 0..8 in steps of 2 and a charging bit. Shown as
  100 / 75 / 50 / 15 / 5 %: the upper steps follow SDL (level / 8); "critical" and "empty" fall below
  the default thresholds so the usual warnings appear. The controller's address after the type byte is
  never read or logged.
- Steam and games keep the controller in its simple report mode; the request does not interrupt input
  (tested with Steam and a game running).

## Keychron M6 8K

The Ultra-Link 8K receiver is shared by several Keychron devices. With the user's permission,
the app checks for a live M6 8K link before requesting the battery percentage.

- **Permission:** independently enabled under **Devices > Keychron M6 8K — Allow battery requests**
  and stored as `KeychronM6Requests` in `settings.json`. The app shows a battery entry only after a
  valid reading. Revocation cancels the outstanding poll and prevents new requests.
- **Identity:** USB VID/PID `3434:D028`, HID usage page/usage `FFC1:0001`, 64-byte input and output
  reports, and declared output IDs `B3` and `B5` and input IDs `B4` and `B6`. Discovery uses a
  zero-access handle. Before writing, the app checks the same descriptor and VID/PID again on the
  handle it will use.
- **Receiver state:** send `B5 03` followed by 62 zero bytes. Accept a 64-byte report starting with
  `B6 03`. Three five-byte slots start at offsets 3, 8 and 13. A live M6 8K slot contains `34 34 49 D0 01`
  (little-endian VID/PID and live flag). Without a matching live slot, the sequence ends here. The
  receiver answers from its own slot table without involving the mouse, so this query is the
  Keychron-specific connection check (see [Power-safe polling](#power-safe-polling)).
- **Mouse status:** send `B3 06` followed by 62 zero bytes. Accept a 64-byte report starting with
  `B4 06`. The low seven bits of byte 20 are the percentage (0–100), and bit 7 is the charging flag.
  The app displays the percentage. Other report IDs, command echoes and lengths are ignored while
  waiting for the expected reply. The two requests and replies share a 1.2-second timeout.
- **References:** `B3 06` matches Keychron Launcher's traffic as documented in
  [oBusk/squeak](https://github.com/oBusk/squeak/blob/HEAD/docs/protocol.md), whose captures also show
  the receiver dropping the link when the M6 sleeps. The `B5 03` receiver-slot query and slot layout come
  from [keychron-battery-dkms](https://github.com/csutcliff/keychron-battery-dkms/blob/main/keychron_battery.c#L267-L324).
  That Linux driver does not require a fixed receiver-state reply ID; this app accepts only `B6 03`.
- **Hardware check:** the contributor verified the descriptor and a battery reading with a Keychron
  M6 8K in 2.4 GHz mode through an Ultra-Link 8K, both on factory firmware: receiver USB revision `0106`
  (Keychron Launcher: V0.1.6), mouse USB revision `0102` (read over its USB-C cable).

## Power-safe polling

The app must never wake a sleeping device or keep it awake.

- Every minute it reads only what Windows already holds (connection flags, cached levels).
- For the Keychron M6 8K, the connection flag is the Ultra-Link 8K receiver's slot table: with the
  user's permission the app asks the receiver (`B5 03`) on every poll. The receiver answers from its own
  state and drops the link when the mouse sleeps, so the check never reaches the mouse.
- A standard HID, Switch Pro or Keychron mouse status request goes only to a connected device, and only
  right after it connects (the user just woke it) or while the user has been active in the last
  60 seconds. For the M6 8K, "connected" means a fresh receiver reply reporting a live link, and "just
  connected" means that link was absent on the previous check.
- Scheduled reads use the configured poll interval (30 minutes by default, `PollMinutes` in
  `settings.json`). "Refresh now" can bypass the interval, but still respects the connection and
  recent-input checks, the 1-minute minimum attempt gap, and the 5-minute failure back-off.
- A sleeping classic Bluetooth device keeps its HID collections in Windows but reports "not connected"
  (`{83DA6326-97A6-4088-9453-A1923F573B29} 15`); that flag gates requests.

## Device pictograms

The type comes from the device container category (`Input.Keyboard`, `Audio.Speakers`, ...) or, for
classic Bluetooth, the Class of Device; the user can override it per device. Glyphs come from Segoe
Fluent Icons (Segoe MDL2 Assets on Windows 10) in the taskbar's ink colour. All states:
[icon-preview.png](icon-preview.png).

## Security properties

- **No network:** `NoNetworkGuardTests` fails if the app references `System.Net*` or
  `System.Diagnostics.Process`, imports a DLL other than `cfgmgr32`, `hid`, `kernel32`, `user32`,
  `shell32`, or uses a WinRT namespace outside `Windows.Devices.Bluetooth(.Advertisement)`,
  `Windows.Foundation(.Collections)` and `Windows.Storage.Streams` (WinRT networking bypasses
  `System.Net`).
- **Device writes only with permission.** Switch Pro and Keychron M6 8K are the two exceptions to
  read-only access. Standard HID devices are opened with zero access rights.
  `DeviceWriteGuardTests` allows stream writes only in `SwitchProSource` and `KeychronSource`
  and rejects imports such as `WriteFile`, `DeviceIoControl`, `HidD_SetFeature` and `HidD_SetOutputReport`.
- No child processes, no installer, no auto-update; native DLLs load from System32 only.
- No third-party packages; MSTest is used by tests only. The Windows SDK projection that the
  `net10.0-windows10.0.19041.0` target brings in is pinned with `WindowsSdkPackageVersion` (adds about
  25 MB to the exe).
- The exe carries its version and commit; release builds show their build tag in the menu header.

## Files and registry entries

| Location | Content |
|---|---|
| `%APPDATA%\DeviceBatteryTray\settings.json` | language, poll interval, thresholds, hidden devices, icon types, Switch Pro and Keychron permissions |
| `%LOCALAPPDATA%\DeviceBatteryTray\log.txt` | local diagnostics, capped at 256 KB |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\DeviceBatteryTray` | only when "Start with Windows" is on |

## Localisation

UI text is in `src/DeviceBatteryTray/Ui/Strings.resx` (English) and `Strings.<lang>.resx` (fr, es, de,
ru, uk, be). `LocalizationTests` fails if a translation is missing or a format placeholder is lost.

## Build and release

| Workflow | Runs on | Does |
|---|---|---|
| `build.yml` (Build) | push to `main`, pull requests | YAML lint (`.yamllint`: errors fail, style is a warning), build, tests, checksum. On `main` also: signed [build provenance attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations), exe kept 90 days, build tag |
| `release.yml` (Release) | by hand, from a build tag | publishes that build's exe as release `vX.Y.Z` |

**Build tags.** Every successful Build of `main` tags its commit `yyyy.mm.dd_nn` (UTC date, two-digit
number of that day's build, e.g. `2026.11.30_01`), annotated with the version from `<Version>` and the
Build run. The exe of that build shows the tag in its menu. Builds of `main` run one at a time, so
numbers never collide. Run pages show the version and tag under the job graph.

**To release:**
1. Raise `<Version>` in `src/DeviceBatteryTray/DeviceBatteryTray.csproj` (semantic versioning: patch
   for fixes, minor for features, major for incompatible changes) and merge to `main`.
2. Wait for its Build; the run page shows the new build tag.
3. **Actions > Release > Run workflow > Use workflow from > Tags**, pick the tag, run. Nothing to type.

Release checks that the tag's commit is on `main`, its Build succeeded, the tag's version matches the
project, and `vX.Y.Z` is free; it then verifies the exe's checksum and attestation and publishes
exactly that exe, without building again. A version can be released once; a build older than 90 days
cannot be released.

**Pipeline security:**
- Official actions only, pinned to commits; Dependabot proposes updates. The SDK is pinned in
  `global.json`.
- The job that builds and tests is read-only, also for pull requests. Signing and tagging run in
  separate jobs, only for `main`, and run no repository code; Release accepts only an exe attested by
  `build.yml` for `refs/heads/main`.
- Repository rulesets: `main` cannot be force-pushed; release tags (`v*`) and build tags can be
  neither moved nor deleted, by anyone.

Verify a downloaded release:

```powershell
Get-FileHash .\DeviceBatteryTray.exe -Algorithm SHA256   # compare with SHA256SUMS.txt
gh attestation verify .\DeviceBatteryTray.exe -R konstantinpovaliaev/DeviceBatteryTray
```

## Code map

| Area | Files |
|---|---|
| Device tree, properties | `Native/DeviceProperties.cs`, `Battery/DeviceTopology.cs` |
| HID battery | `Battery/HidBatterySource.cs`, `Battery/HidValueMath.cs` |
| AirPods | `Battery/AppleBleSource.cs`, `Battery/AppleProximity.cs` |
| Switch Pro controllers | `Battery/SwitchProSource.cs`, `Battery/SwitchProProtocol.cs` |
| When to ask a device | `Battery/PollPolicy.cs` |
| Merging and state | `Battery/BatteryPoller.cs` |
| Tray icons and menu | `Ui/TrayIcon.cs`, `Ui/TrayIconManager.cs`, `Ui/IconRenderer.cs`, `Ui/TrayApplicationContext.cs` |

A new device source: discovery and reading next to `Battery/HidBatterySource.cs`, merging in
`Battery/BatteryPoller.cs`, and every request to the device gated by `Battery/PollPolicy.cs`.
C# style: `.editorconfig` (4 spaces, 120-character guide, not enforced by the build).
