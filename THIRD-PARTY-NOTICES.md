# Third-party software

MK RGB original source is GPL-3.0-only. The following independently licensed components retain their own terms.

| Component | Pinned version | License/source |
| --- | --- | --- |
| OpenRGB (separate process) | 1.1 / 8e16de2 | GPL-2.0-or-later; https://codeberg.org/OpenRGB/OpenRGB/src/tag/release_1.1 |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 and notices; https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6 |
| .NET runtime | 10.0.13 | MIT and third-party notices; https://github.com/dotnet/runtime |
| three.js | 0.188.0 | MIT; https://github.com/mrdoob/three.js |
| Microsoft.Web.WebView2 | 1.0.4402.50 | BSD-3-Clause; https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| HidSharp | 2.6.4 | Apache-2.0; https://www.nuget.org/packages/HidSharp |
| NAudio | 2.2.1 | MIT; https://github.com/naudio/NAudio |

OpenRGB's pinned Windows distribution includes Qt 6.8.3 (Core, Core5Compat, Gui, OpenGL, Widgets and plugins), libusb 1.0.27, hidapi-hotplug 0.15.0, PawnIOLib, PawnIO modules, and Microsoft DirectX shader libraries. Their independent licenses continue to apply. Qt and libusb shared libraries remain replaceable. MK RGB adds no static proprietary linking.

The package includes license texts in `licenses/`, including Qt's license inventory, LibreHardwareMonitor notices, HIDAPI's BSD license, libusb LGPL, and DirectX shader compiler notices. Runtime-generated .NET notices are preserved in the application folder. OpenRGB embeds additional dependencies such as mbedTLS, JSON, and hueplusplus; its release source includes their headers and attribution.

`scripts/sources.json` pins the source archives distributed next to the installer: OpenRGB 1.1, LibreHardwareMonitor 0.9.6, Qt Base/5Compat 6.8.3, libusb 1.0.27, and PawnIO/PawnIO.Modules source snapshots. The PawnIO snapshots are identified by commit; exact correspondence to the third-party DLLs/modules bundled by upstream remains part of the stable-release provenance review. Do not represent this preview as a completed redistribution audit.

The Setup EXE bundles the official, signed PawnIO 2.2.0 installer (`PawnIO_setup.exe` from https://github.com/namazso/PawnIO.Setup, SHA-256 pinned in `scripts/package.ps1`) and runs it silently when PawnIO is missing or older. PawnIO is GPL-2.0; its matching 2.2.0 source archive is published next to the installer. PawnIO is left installed when MK RGB is removed because other applications share it; uninstall it separately from Windows Settings if no longer needed. MK RGB never disables Windows security features or installs unsigned kernel drivers.

Build/test tools are not installed as runtime components. Package lockfiles identify transitive managed dependencies. The MSI is unsigned unless a release explicitly states otherwise.

## Videos for cooler screens

The files in `src/MkRgb.App/footage` are parts of the videos below, made smaller, slowed down a little and cut into loops without sound. They keep their own terms and are not covered by the license of MK RGB.

| File | Original | Made by | Terms and source |
| --- | --- | --- | --- |
| `core` | KOLL | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/110572424 |
| `rings` | BOKK (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/162670765 |
| `hills` | MOONVIRUS (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/155970396 |
| `tunnel` | warm neon birth | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/104094320 |
| `ship` | dirty ribbon (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/128587302 |
| `lightspeed` | 24K (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/114337674 |
| `city` | eightytown (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/60008700 |
| `orbs` | jelly.d (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/61622052 |
| `hexagons` | HEXXX (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/202376104 |
| `liquid` | rebalance (loop) | Beeple (Mike Winkelmann) | [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/); https://vimeo.com/137589932 |
| `blackhole` | Black Hole Accretion Disk Visualization | NASA's Goddard Space Flight Center / Jeremy Schnittman | Public domain; https://svs.gsfc.nasa.gov/13326 |
| `dance` | NASA Visualization Probes the Doubly Warped World of Binary Black Holes | NASA's Goddard Space Flight Center / Jeremy Schnittman and Brian P. Powell | Public domain; https://svs.gsfc.nasa.gov/13831 |
| `supernova` | Supernova explosion animation | NASA's Goddard Space Flight Center Conceptual Image Lab / Jonathan North | Public domain; https://svs.gsfc.nasa.gov/20413 |
| `sunrain` | SDO Sees Fiery Looping Rain on the Sun | NASA's Goddard Space Flight Center / SDO | Public domain; https://svs.gsfc.nasa.gov/11168 |
| `pulsar` | Millisecond Pulsar with Magnetic Field Structure | NASA's Goddard Space Flight Center / Dana Berry | Public domain; https://svs.gsfc.nasa.gov/10144 |
| `jupiter` | Hubble Maps Jupiter in 4k Ultra HD | NASA's Goddard Space Flight Center / Hubble Space Telescope | Public domain; https://svs.gsfc.nasa.gov/12021 |
| `jellyfish` | Jellyfish: 2016 Deepwater Exploration of the Marianas | NOAA Office of Ocean Exploration and Research | Public domain; https://commons.wikimedia.org/wiki/File:Jellyfish-_2016_Deepwater_Exploration_of_the_Marianas.webm |

Neither Beeple, NASA nor NOAA made, checked or endorses MK RGB.
