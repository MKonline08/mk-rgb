Download **MK-RGB-1.3.1-Setup.exe** below. It installs everything and updates an older version. The installer is not signed. Checksums are in SHA256SUMS.txt.

**New since 1.1.3**

- The 3D view follows detected hardware and pauses when the window is covered or minimized.
- On supported coolers, use **Screen** to pick a video loop, add temperature readings or build a layout with your own media. Cooler screens have only been tested in simulation. Check the [device list](https://github.com/MKonline08/mk-rgb/blob/v1.3.1/docs/cooler-screens.md) before trying one.
- Sensor history exports run in the background. Undoing a scene deletion also restores its rules.
- Settings recovery keeps usable entries when part of a file is damaged. The local API replaces missing or weak keys. The hardware service checks its data folder before using it.
- Save your edits before updating. Setup closes running copies of MK RGB and can force older versions to quit.

**Earlier changes in 1.1.3**
- On the first start it asks what is plugged into the motherboard's light headers. Fans and strips there stay dark until the app knows how many lights they have. The Lights page reminds you of the ones you skipped.
- It closes other RGB apps when it starts and when you press Look again, because two apps can't control the same lights. Unsaved changes in them can be lost. Turn it off, or pick the apps, in Settings. Apps that can also run fans or a pump, such as iCUE and NZXT CAM, stay open until you choose them.

MK RGB 1.x is rebuilt from scratch.

**New since 0.1**
- A live 3D view of a PC that shows your lights, also on every scene card
- 20 effects, layers, a different look per device and painting single lights
- Scenes, automatic rules, `Ctrl+K` search and shortcuts you can change
- Lights off while you are away, brightness in the tray menu, "Surprise me" for random looks

**Lighter** (measured on one PC with 5 devices, share of one processor core)

| | 0.1.5 test build | 1.x |
| --- | --- | --- |
| App in the tray | 1.9% | about 0.1% |
| OpenRGB with a still color | 15% | 1.1% |
| Hardware service | 3.2% | about 1.1% |
| App memory in the tray | 106 MB | 20 MB |
| Same sensor history on disk | about 1 GB | 5.9 MB |

With the window open, the 3D view needs about 890 MB of memory. Closing the window frees it.

**Fixed since 0.1.3**
- No more black window when Windows starts
- The sensor history no longer grows to several GB

**Not in this version**: the node and timeline editors, lighting plugins, online presets, the desktop overlay, and the portable ZIP.

**Not tested yet**: closing RGB apps other than Armoury Crate, changing real fans, music effects with real sound, sleep and lock.
