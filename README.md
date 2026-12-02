# DeviceBatteryTray

**Battery levels of your wireless keyboard, mouse, headphones, speakers and game controllers, right in the
Windows taskbar.**

A free, open-source Bluetooth battery level tray app for Windows 11 and 10: a headphones, mouse and keyboard
battery indicator in the taskbar that also shows AirPods battery and game controller battery on Windows.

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

The app needs no per-model support. A device of any brand works if it reports its battery in one of these
standard ways:

- **Bluetooth LE Battery Service** (GATT `0x180F`), found in many Bluetooth mice and keyboards.
- **Headset battery indicator** of the Hands-Free Profile (HFP), found in many headphones, headsets and
  speakers with a microphone.
- **Standard HID battery field** (usage `0x06:0x20` or `0x85:0x65`), e.g. in the Keychron K2. The app reads
  it even when Windows shows no level.

**Quick check:** Windows shows the first two in **Settings > Bluetooth & devices**. If you see a
percentage next to your device there, the app can show it too.

Three more kinds of devices work in their own way:

- AirPods: the app listens to the status the earbuds broadcast anyway.
- Controllers that connect over Bluetooth as a Nintendo Switch Pro Controller, **after you allow it**
  (below).
- Keychron M6 8K in 2.4 GHz mode through the Ultra-Link 8K USB receiver, **after you allow it** (below).

### Tested devices

| Tested device | Connection | Shown |
|---|---|---|
| Keychron K2 | Bluetooth | level (HID) |
| Keychron M6 8K (tested by the contributor) | 2.4 GHz via Ultra-Link 8K | level (HID), after you allow it |
| JLab JBuds Party | Bluetooth | level (Windows) |
| Sennheiser Accentum Wireless | Bluetooth | level (Windows) |
| Apple AirPods 4 | Bluetooth | lower bud; each bud and the case in the tooltip |
| 8BitDo Ultimate 2C Bluetooth | Bluetooth (as a Switch Pro Controller) | level in five steps and charging, after you allow it |
| 8BitDo Ultimate 2C Wireless | Bluetooth mode | level (Windows); set its icon type to Gamepad |

Not supported: the 8BitDo Ultimate 2C Wireless through its 2.4 GHz receiver, which does not pass the
battery level on. Other USB receivers may not pass it on either, or only to the maker's own app.

### Expected to work, not tested

**Not tested with this app:** the linked sources only indicate a battery report it can read. Use Bluetooth,
not a USB receiver; firmware, Windows version and connection mode can change the result.

| Type | Models | Basis |
|---|---|---|
| Mice | Microsoft [Bluetooth Mouse](https://support.microsoft.com/en-us/surface/accessories/use-microsoft-bluetooth-mouse), [Surface Mouse](https://support.microsoft.com/en-gb/surface/accessories/use-surface-mouse), Surface [Arc](https://support.microsoft.com/en-us/surface/accessories/use-surface-arc-mouse), [Mobile](https://support.microsoft.com/en-us/surface/accessories/set-up-surface-mobile-mouse) and [Precision](https://support.microsoft.com/en-us/surface/accessories/use-surface-precision-mouse) Mouse; Logitech [MX Master 3S](https://hub.sync.logitech.com/mx-master-3s/post/how-do-i-check-the-battery-level-on-my-mice-and-keyboard-WkcnD9dnohFqEyM) | Windows shows the level |
| Keyboards | [Keychron V6 Max](https://pmortensen.eu/world2/2024/11/04/the-battery-state-of-a-keychron-qmk-based-keyboard-can-be-displayed-in-the-operating-system/) | Battery Service, observed on Linux |
| Keyboards | Wireless keyboards with [ZMK firmware](https://zmk.dev/docs/features/battery) and a battery sensor | Level sent over Bluetooth; Windows may show an old value; split keyboards send one half by default |
| Headphones | Sony [WH-1000XM6](https://helpguide.sony.net/mdr/2984/v1/en/contents/TP1001856820.html), [WH-CH720N](https://helpguide.sony.net/mdr/2966/v1/en/contents/TP1000776818.html), [WH-CH520](https://helpguide.sony.net/mdr/2958/v1/en/contents/TP1000776818.html), [ULT WEAR](https://helpguide.sony.net/mdr/2981/v1/en/contents/TP1001293751.html) | HFP battery, shown on phones |
| Earbuds | Sony [WF-1000XM5](https://helpguide.sony.net/mdr/2963/v1/en/contents/TP1000781966.html), [WF-C710N](https://helpguide.sony.net/mdr/2986/v1/en/contents/TP1001827923.html) | HFP battery, shown on phones |
| Speakers | Sony [SRS-XG300](https://helpguide.sony.net/speaker/srs-xg300/v1/en/contents/TP1000669896.html), [SRS-XE200](https://helpguide.sony.net/speaker/srs-xe200/v1/en/contents/TP1000612940.html) | HFP battery, shown on phones |
| Controllers | Nintendo Switch Pro Controller (original, not for Switch 2), after you allow it | The tested 8BitDo Ultimate 2C Bluetooth connects as this controller |

### Device writes only with permission

Switch Pro controllers and the Keychron M6 8K through its Ultra-Link 8K receiver need explicit
permission to send their battery status requests. Both permissions are off by default and independent.

**By turning on "Allow battery requests" for Switch Pro or Keychron, you consent to the corresponding
requests and accept the risk that comes with them.** The app is provided without warranty
(see the [licence](LICENSE)).

- A Switch Pro controller first appears greyed out. Its device menu offers **Allow battery requests**.
- One permission covers all such controllers until you turn it off in any of their menus.
- The app sends the fixed Switch Pro device-info request (no vibration) only to a controller that
  passes every identity check and is connected, at most once per poll interval (30 minutes by default;
  **Refresh now** can ask sooner), and only while you use the computer or right after the controller
  connects.
- The level comes in five steps, shown as 100, 75, 50, 15 and 5 %, plus whether it is charging.
- With a compatible Keychron receiver plugged in, turn on **Devices > Keychron M6 8K —
  Allow battery requests**. The app then asks the receiver every minute whether an M6 8K is linked;
  the receiver answers on its own, without waking the mouse. The mouse itself is asked for its level
  only while it is linked, with the same timing as a Switch Pro controller. The mouse icon appears after
  its first valid level. Turning this setting off clears the reading and removes the icon.

Details: [Switch Pro controllers](docs/TECHNICAL.md#switch-pro-controllers) and
[Keychron M6 8K](docs/TECHNICAL.md#keychron-m6-8k).

## Planned

- **Xbox Wireless Controller** battery through the official Windows API `Windows.Gaming.Input`: read-only,
  nothing is sent to the controller.

## Testers wanted

Does your device work, or not? The author is grateful for either answer.
[Fill in a device report](../../issues/new?template=device-report.yml): only the device model is required.
Issues are public, so leave out personal details.

## For developers

```powershell
dotnet test DeviceBatteryTray.slnx
```

How it works, security, build and release: [docs/TECHNICAL.md](docs/TECHNICAL.md).

## License

[MIT](LICENSE)
