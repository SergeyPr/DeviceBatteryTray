# DeviceBatteryTray

**Battery levels of your wireless keyboard, mouse, headphones, speakers and game controllers, right in the
Windows taskbar.**

![Tray icons on a dark and a light taskbar](docs/icons.png)

## Features

- **One icon per device**, in the style of the Windows system icons.
- **Colour only when it matters:** amber when the battery is low, red when it is critical.
- **Details on hover:** the level and when it was read; for AirPods each bud and the case.
- **Gentle on batteries:** a sleeping device is never woken up to read its level.
- **Private:** no internet access, no telemetry, no automatic updates.
- **Languages:** English, Français, Español, Deutsch, Русский, Українська, Беларуская. The app follows
  the Windows display language; change it in the menu under **Language**.

## Getting started

1. Windows 10 version 2004 or later, or Windows 11, with the
   [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).
2. Download `DeviceBatteryTray.exe` from [Releases](../../releases/latest); the release page shows how
   to verify it.
3. Copy it to `C:\Program Files\DeviceBatteryTray\` and start it.
4. Windows 11 hides new tray icons at first: turn them on in
   **Settings > Personalization > Taskbar > Other system tray icons**.
5. Click any icon for the menu: refresh, show or hide devices, icon type, start with Windows, language.

To build it yourself, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run:

```powershell
dotnet publish src/DeviceBatteryTray/DeviceBatteryTray.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

## Supported devices

- Bluetooth devices whose level Windows shows in **Settings > Bluetooth & devices**.
- Devices with the standard HID battery field, e.g. the Keychron K2.
- AirPods: the app listens to the status the earbuds broadcast anyway.
- Controllers that connect over Bluetooth as a Nintendo Switch Pro Controller, **after you allow it**
  (below).

| Tested device | Connection | Shown |
|---|---|---|
| Keychron K2 | Bluetooth | level (HID) |
| JLab JBuds Party | Bluetooth | level (Windows) |
| Sennheiser Accentum Wireless | Bluetooth | level (Windows) |
| Apple AirPods 4 | Bluetooth | lower bud; each bud and the case in the tooltip |
| 8BitDo Ultimate 2C Bluetooth | Bluetooth (as a Switch Pro Controller) | level in five steps and charging, after you allow it |
| 8BitDo Ultimate 2C Wireless | Bluetooth mode | level (Windows); set its icon type to Gamepad |

Not supported: the 8BitDo Ultimate 2C Wireless through its 2.4 GHz receiver, which does not pass the
battery level on.

### Switch Pro controllers need your permission

These controllers report their battery only when asked, and asking means sending the controller a
request, which the app does for no other device. Such a controller first appears greyed out without a
level, and its menu offers **Allow battery requests**.

**By turning on "Allow battery requests" you consent to these requests and accept the risk that comes
with them.** The app is provided without warranty (see the [licence](LICENSE)).

- One permission covers all such controllers until you turn it off in any of their menus.
- The app sends one fixed, read-only request (no vibration), only to a device that passes every
  identity check, at most once per 30 minutes and only while you use the computer or right after the
  controller connects.
- The level comes in five steps, shown as 100, 75, 50, 15 and 5 %, plus whether it is charging.

Details: [Switch Pro controllers](docs/TECHNICAL.md#switch-pro-controllers).

## For developers

```powershell
dotnet test DeviceBatteryTray.slnx
```

How it works, security, build and release: [docs/TECHNICAL.md](docs/TECHNICAL.md).

## License

[MIT](LICENSE)
