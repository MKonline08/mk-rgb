# Cooler screens

MK RGB can draw on the screen of some coolers. The **Screen** page only appears when one of these is plugged in, and nothing is sent to the cooler until you pick a look.

## What works with what

| Cooler | USB number | Screen |
| --- | --- | --- |
| Corsair iCUE Elite LCD, Elite LCD upgrade kit | 1B1C:0C39, 0C33 | 480 × 480, round |
| Corsair iCUE Link LCD, XD5 Elite LCD | 1B1C:0C4E, 0C43 | 480 × 480, round |
| Corsair XC7 Elite LCD, Nautilus RS LCD | 1B1C:0C42, 0C57, 0C55 | 480 × 480, round |
| ASUS ROG Ryujin III (also White and EVA), Ryujin II | 0B05:1AA2, 1ADA, 1ADE, 1988 | 320 × 240 |
| NZXT Kraken Elite (2023 and 2024) | 1E71:300C, 3012 | 640 × 640, round |
| NZXT Kraken (2023), Kraken Plus | 1E71:300E, 3014 | 240 × 240 |
| Thermalright coolers with a picture screen | 0416:5302, 87AD:70DB | the cooler tells its size |

**None of these has been tried by us on a real cooler yet.** The code follows public notes and other open source programs, and tests check every byte against them. If you own one, please open an issue and say whether it works.

The 2023 Kraken models need firmware 2 or newer.

## Ready-made looks

- **Videos**: 17 loops, from neon tunnels to real pictures of the Sun and Jupiter.
- **Numbers and time**: temperatures, loads and clocks on top of those videos. Colors can be changed.
- **In your own colors**: looks that MK RGB draws itself, so they can match your lights.

The videos are by Beeple (Mike Winkelmann, CC BY 3.0), NASA and NOAA. [The full list](../THIRD-PARTY-NOTICES.md#videos-for-cooler-screens) names every original. The first time you use one, it takes a few seconds until it is sharp.

## Your own screen

**Make a new one** opens an editor. You can start empty or with a layout, and **Make it your own** turns any ready-made look into one you can change, part by part.

- Put things on the screen and drag, size and turn them: text, readings of any sensor, rings, bars, graphs, times and dates, clocks, shapes, ready-made videos and animations, and your own pictures, GIFs and videos. Everything lies in layers.
- What you see in the editor is what the cooler shows. Both are drawn by the same code.
- Hold Alt to place things freely, Shift to keep them straight and Ctrl to size them from the middle. The arrow keys, Delete, Ctrl+C, V, D, Z and Y work too.
- **Share** saves a screen with its pictures as one `.mkscreen` file. **Open a shared one** checks everything in such a file before it is used.

Videos are cut to the part you pick, up to 60 seconds, and turned into a small clip at the size of the cooler. After that they play without a video player, also while the window is closed. There is no sound. MK RGB reads what Windows can read: MP4 with H.264 works everywhere, other kinds depend on what is installed. Windows N editions need the Media Feature Pack.

Your files are copied to the app's own folder and never leave your PC. Copies nothing uses any more are removed when the app starts, once they are a day old.

## Recognized, but the screen can't be changed yet

The 3D view shows these, without the Screen page: ASUS Ryujin (first), Ryujin III Extreme, Ryujin Edition 20, Ryuo and Ryuo IV; NZXT Kraken Z; Lian Li Galahad II LCD and HydroShift; MSI CoreLiquid with a screen; Gigabyte Waterforce X; DeepCool Mystique; TRYX Panorama; Thermalright Trofeo with the very wide screen.

They are left out because nobody has described their screen well enough, because pictures would have to be saved in the cooler's own memory (which wears it out and has broken some), or because a mistake could lock up the screen.

The ASUS ROG Ryuo III can't be recognized: we could not find its USB number.

## Safety

- Many coolers use the same connection for the screen and for the pump. Every message goes through a short list of allowed ones, and pump and fan messages are not on it.
- Pictures are only shown, never saved in the cooler.
- Only one program can use the screen. If iCUE, NZXT CAM, Armoury Crate or TRCC shows something on it, close that program.

## Where the notes come from

[OpenLinkHub](https://github.com/jurkovic-nikola/OpenLinkHub), [Corsair_Cooler_Screen](https://github.com/bhxuk/Corsair_Cooler_Screen), [lcdcap](https://github.com/j0e1an/lcdcap), [killryujin](https://github.com/kuroame-dev/killryujin), [agent-lcd](https://github.com/yuefdev/agent-lcd), [liquidctl](https://github.com/liquidctl/liquidctl), [kraken-elite-screen-manager](https://github.com/KhalloufHassan/kraken-elite-screen-manager), [KrakenLCD](https://github.com/avery-404/KrakenLCD), [Phosphor](https://github.com/Expos-AI/Phosphor), [q565](https://github.com/seritools/q565) and [OpenRGB](https://codeberg.org/OpenRGB/OpenRGB). Only facts about the coolers were used, no code.
