<p align="center"><img src="docs/logo.png" width="112" alt="MK RGB logo"></p>

# MK RGB

Lights, sensors and fans for Windows PCs in one app, with a live 3D view of your PC.

![The Lights page](docs/lights.jpg)
![The Scenes page](docs/scenes.jpg)

- **Lights**: 20 effects, layers, a different look per device, single-light painting, scenes and automatic scene changes. Effects can follow music, the screen, a temperature or Counter-Strike 2.
- **Your PC in 3D**: the 3D view follows your parts, such as the graphics card, memory sticks and many liquid coolers. Whatever it can't recognize gets a plain part.
- **Cooler screens**: on some coolers with a screen, pick from looping videos and ready-made screens with temperatures or a clock, show your own picture, GIF or video, or build your own screen in the editor. See [which ones](docs/cooler-screens.md). This part is new and not tried on real coolers yet.
- **Sensors**: every sensor once a second, charts up to the length of your history, warnings, and spreadsheet export.
- **Fans**: fixed speeds or temperature curves. A fan must pass a test before it can be controlled, and a hot PC or a lost sensor always means full speed.
- **Rules**: switch scenes by program, time, temperature or battery. Your own scene comes back afterwards.

On the first start it asks what is plugged into the motherboard's light headers, because fans and strips can't tell how many lights they have.

Two apps can't control the same lights, so MK RGB closes other RGB apps (SignalRGB, Armoury Crate, Synapse, G HUB and more) when it starts and when you press Look again. Unsaved changes in them can be lost. Apps that can also run fans or a pump, such as iCUE and NZXT CAM, stay open until you choose them. Turn it off, or pick the apps, in Settings.

`Ctrl+K` finds anything. `Ctrl+Alt+M` goes to the next scene. `Ctrl+Alt+L` turns the lights on or off. You can change these, and add keys for brightness, in Settings. The lights can also turn off while you are away.

Nothing is sent anywhere. The only exception is the check for a new version, which asks GitHub and is off until you turn it on or press the button.

## Install

Needs 64-bit Windows 10 or 11. Get the Setup EXE from the [latest release](https://github.com/MKonline08/mk-rgb/releases/latest). It installs the app, its Windows service, OpenRGB and the PawnIO driver, and updates an older version. See [installation](docs/installation.md) for details and for what is not tested yet.

## How it is built

| Folder | What it does |
| --- | --- |
| `src/MkRgb.Core` | Effects, renderer, sensor history, settings, fan curves and rules. No hardware access. |
| `src/MkRgb.Hardware` | Talks to OpenRGB and LibreHardwareMonitor. |
| `src/MkRgb.Service` | Windows service `MkRgbHardware`. Reads sensors and controls fans, with its own safety checks. |
| `src/MkRgb.App` | Tray app, render thread, and the interface in `ui/` (plain HTML, CSS and JavaScript with three.js in WebView2). |

A device is only sent a frame that visibly differs from its last one, and a still picture lets the render thread sleep completely. Closing the window removes the whole interface from memory.

Sensor history is one file per day in `%LOCALAPPDATA%\MK RGB\history`. Settings are in `studio.json` next to it. Settings and history from version 0.1 are read once and never changed.

## Performance

Measured on a Ryzen 5 9600X with an RTX 3060 Ti. Percentages are of one processor core.

| | 1.0.3 | 1.1.0 |
| --- | --- | --- |
| One reading of all sensors (without administrator rights) | 32 ms of processor time, 97 ms wait | 3.9 ms, 4.5 ms wait |
| Hardware service, window closed | 3.2% | 1.6% (1.1% in 1.1.1) |
| Window open on Lights | 80%, 52 pictures a second | 34%, 60 pictures a second |

- An empty window that only changes color 60 times a second already costs 26% in the browser part, against 39% with the whole 3D PC in the same run.
- Asking the NVIDIA driver for the share of the power limit takes 15 ms of processor time, and each PCIe speed takes a 31 ms wait. These and the load of each graphics engine are read every 10 seconds, or every second while the Sensors page is open. Drives and memory sticks warm up slowly, but reading two of each takes 18 ms, more than half of what is left. They are read every 10 seconds too, and every second while the Sensors page is open or a fan curve is on. Processor, graphics card and motherboard temperatures and all fan speeds are always read every second.
- A graphics card's few LEDs cost OpenRGB more than all other devices together, about 5 ms of processor time a picture. In 1.1.2 a card gets at most 30 pictures a second, which took OpenRGB from 20% to 14% with a moving effect on five devices.

## Build and test

Needs the .NET 10 SDK.

```powershell
dotnet test tests/MkRgb.Tests -c Release
```

To try the interface without hardware, start the app with made-up lights and open <http://localhost:5178>:

```powershell
dotnet run --project src/MkRgb.App -c Release -- --simulate --data .\artifacts\try --dev 5178
```

`tests/ui-check.js` clicks through the whole interface. Copy it into the built `ui` folder and follow the note at its top.

`scripts/package.ps1` makes the installer. It needs WiX 6.0.2. Add `-NoSources` to skip downloading the source code of the bundled programs, which a public release must include.

## License

GPL-3.0-only. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
