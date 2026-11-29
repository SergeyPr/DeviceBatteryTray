# DeviceBatteryTray

**Battery levels of your wireless keyboard, mouse, headphones and speakers, right in the Windows taskbar.**

![Tray icons on a dark and a light taskbar](docs/icons.png)

## Features

- **One icon per device.** A keyboard looks like a keyboard, a mouse like a mouse, in the same
  style as the Windows system icons.
- **Colour only when it matters.** Amber when the battery is low, red when it is critical.
- **Exact level on hover.** The tooltip shows the percentage and when it was last read; for
  AirPods also each bud and the case.
- **Gentle on batteries.** A sleeping device is never woken up just to read its level.
- **Private.** No internet access, no telemetry, no automatic updates.

## Languages

English, Français, Español, Deutsch, Русский, Українська, Беларуская.

The app follows the Windows display language and falls back to English. You can switch at any
time from the menu: **Language**.

## Getting started

1. You need Windows 10 version 2004 or later, or Windows 11. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
2. Download `DeviceBatteryTray.exe` from [Releases](../../releases/latest).
   Every release is built by GitHub Actions from a tagged commit; the release page shows how to
   verify the file.
3. Copy it to `C:\Program Files\DeviceBatteryTray\` and start it.
4. Windows 11 hides new tray icons at first. Turn them on in
   **Settings > Personalization > Taskbar > Other system tray icons**.
5. Click any icon for the menu: refresh, choose which devices to show, change an icon type,
   start with Windows, language.

Prefer to build it yourself? Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run:

```powershell
dotnet publish src/DeviceBatteryTray/DeviceBatteryTray.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

## Which devices work

- Bluetooth devices whose battery level Windows already shows in **Settings > Bluetooth & devices**.
- Devices that report their battery through the standard HID battery field, for example the
  Keychron K2 over Bluetooth.
- AirPods: the app listens to the status the earbuds broadcast on their own (left, right, case).

Devices that need a vendor-specific protocol are not supported yet.

### Tested devices

| Device | Connection | What is shown |
|---|---|---|
| Keychron K2 | Bluetooth | keyboard level (HID battery field) |
| JLab JBuds Party | Bluetooth | speaker level (from Windows) |
| Sennheiser Accentum Wireless | Bluetooth | headphones level (from Windows) |
| Apple AirPods 4 | Bluetooth | lower of the two buds; each bud and the case in the tooltip |

Known not to work: 8BitDo Ultimate 2C with its 2.4 GHz receiver (the receiver does not report the
controller's battery to Windows).

## For developers

```powershell
dotnet test DeviceBatteryTray.slnx
```

How it works, security guarantees and the code map: [docs/TECHNICAL.md](docs/TECHNICAL.md).

## License

[MIT](LICENSE)
