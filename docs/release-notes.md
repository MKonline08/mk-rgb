Download **MK-RGB-1.1.2-Setup.exe** below. It installs everything and updates an older version. The installer is not signed. Checksums are in SHA256SUMS.txt.

MK RGB is rebuilt from scratch.

**New**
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

**Not in this version**: the node and timeline editors, lighting plugins, online presets, the desktop overlay, the button that closes other RGB apps, and the portable ZIP.

**Not tested yet**: changing real fans, music effects with real sound, sleep and lock.
