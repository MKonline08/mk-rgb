# Installation

Get **MK-RGB-1.3.1-Setup.exe** from the Releases page and compare it with `SHA256SUMS.txt` if you like. The installer is not signed, so Windows may warn about it.

It installs:

- MK RGB with its own copy of .NET and OpenRGB, in `Program Files\MK RGB`
- the Windows service `MkRgbHardware`, which reads sensors and controls fans
- the signed PawnIO driver, needed for memory lights, many motherboard lights and processor temperatures

The window uses WebView2, which is part of Windows 11 and most Windows 10 PCs.

Save your work before updating. Setup closes running copies of MK RGB, including copies in the tray. Older versions may be forced to quit.

## Updating from 0.1

Run the new Setup EXE. Your settings and sensor history are read once and never changed. These parts of 0.1 are not in this version: the node and timeline editors, lighting plugins, online presets, the desktop overlay, and the portable ZIP.

## Lights

Close other RGB programs first. Fans and strips on a motherboard header cannot say how many LEDs they have, so set that once on the Devices page.

## Fans

A fan must pass a test before it can be controlled. A hot PC, a lost sensor or a stalled fan always means full speed. The service gives control back to the motherboard when it stops, but no program can promise that if Windows freezes.

## Removing

Use Windows Settings. Your settings in `%LOCALAPPDATA%\MK RGB` and the PawnIO driver stay, because other programs may use the driver.

## Not tested yet

- [cooler screens](cooler-screens.md) on physical devices

- changing the speed of real fans with this version
- music effects with real sound
- sleep and lock
- a real restart with "Start with Windows"

Lights were tested on one PC: an ASUS TUF motherboard and graphics card, two memory sticks with lights and a SteelSeries mouse.
