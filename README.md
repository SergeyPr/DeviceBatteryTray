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
   Every release is an exe built and tested by GitHub Actions; its build tag (e.g. `2026.11.30_01`)
   is shown in the app menu, and the release page shows how to verify the file.
3. Copy it to `C:\Program Files\DeviceBatteryTray\` and start it.
4. Windows 11 hides new tray icons at first. Turn them on in
   **Settings > Personalization > Taskbar > Other system tray icons**.
5. Click any icon for the menu: refresh, choose which devices to show, change an icon type,
   allow battery requests for a Switch Pro controller, start with Windows, language.

Prefer to build it yourself? Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run:

```powershell
dotnet publish src/DeviceBatteryTray/DeviceBatteryTray.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

## Which devices work

- Bluetooth devices whose battery level Windows already shows in **Settings > Bluetooth & devices**.
- Devices that report their battery through the standard HID battery field, for example the
  Keychron K2 over Bluetooth.
- AirPods: the app listens to the status the earbuds broadcast on their own (left, right, case).
- Game controllers that connect over Bluetooth as a Nintendo Switch Pro Controller, for example the
  8BitDo Ultimate 2C Bluetooth, **only after you allow it** (below).

Other devices that need a vendor-specific protocol are not supported yet.

### Switch Pro controllers: your permission is required

These controllers report their battery only when asked. Asking means sending the controller a
request, which the app otherwise never does for any device. So such a controller first appears
greyed out, without a level, and its menu gets the item **Allow battery requests**.

**By turning on "Allow battery requests" you give your consent to these requests and accept the
risk that comes with them.** The app is provided without warranty (see the [licence](LICENSE)).

What you allow:

- The permission covers every controller of this type, now and later, until you turn it off from
  the menu of any such controller. It is kept in the app's settings across restarts.
- The app sends one fixed read-only request (the controller's "device info", without vibration) and
  only to a device that connects over Bluetooth as a Pro Controller (`057E:2009`) and whose HID
  description matches one exactly. No other device ever receives it.
- At most once per 30 minutes (the app's poll interval), and only while the controller is on and
  you are using the computer, or right after the controller connects.
- The controller reports five levels, shown as 100, 75, 50, 15 and 5 %, and whether it is charging.

Details: [docs/TECHNICAL.md](docs/TECHNICAL.md#switch-pro-controllers).

### Tested devices

| Device | Connection | What is shown |
|---|---|---|
| Keychron K2 | Bluetooth | keyboard level (HID battery field) |
| JLab JBuds Party | Bluetooth | speaker level (from Windows) |
| Sennheiser Accentum Wireless | Bluetooth | headphones level (from Windows) |
| Apple AirPods 4 | Bluetooth | lower of the two buds; each bud and the case in the tooltip |
| 8BitDo Ultimate 2C Bluetooth | Bluetooth (as a Switch Pro Controller) | controller level in five steps and charging, after you allow battery requests |
| 8BitDo Ultimate 2C Wireless | Bluetooth mode | controller level (from Windows); set the icon type to Gamepad in its menu |

Known not to work: 8BitDo Ultimate 2C Wireless with its 2.4 GHz receiver (the receiver does not
report the controller's battery to Windows).

## For developers

```powershell
dotnet test DeviceBatteryTray.slnx
```

How it works, security guarantees and the code map: [docs/TECHNICAL.md](docs/TECHNICAL.md).

## License

[MIT](LICENSE)
