# Light4Win — A fork of Razer Ambilight

*Ambient screen lighting for Razer Chroma devices. A fork of Razer Ambilight by Nico Jeske,
updated to Razer Chroma SDK v4, Synapse 4 and .NET 10.*

> **This repository is a fork.** Light4Win is based on **Razer Ambilight**, created by
> **[Nico Jeske](https://github.com/nicojeske)**: <https://github.com/nicojeske/RazerAmbilight>.
> All credit for the idea and the original code goes to him. This fork only updates the project to the
> current Razer Chroma SDK (v4), Synapse 4 and .NET 10; the changes are listed in the
> [Razer Chroma SDK v4 (this fork)](#razer-chroma-sdk-v4-this-fork) section below.
> It is not an official release of the original project and is not affiliated with Razer.
> The code stays under the original [MIT License](LICENSE) (Copyright © 2020 Nico Jeske; fork changes © 2026 Bl4nk4242).
> Please report problems with this fork here, not to the original author.

Original project: [Website](https://nicojeske.de/razer-ambilight/) · [Youtube Video](https://www.youtube.com/watch?v=ifXCZJyoKsw)

![](ambi_small.gif)

## Function:
* Maps your screen to your Razer mouse, keyboard and mousepad to create an "ambient effect"
* You can change the saturation
* You can change the update rate to reduce the cpu load
* Settings can be found by right-clicking the program icon in your notification area on your task bar.

## Razer Chroma SDK v4 (this fork)
The Colore library has been replaced by a direct binding to the native Razer Chroma SDK
(`RzChromaSDK64.dll`, loaded at runtime), with support for the layouts of the current SDK (v4.x):

| Device     | Effect                         | Grid / LEDs |
|------------|--------------------------------|-------------|
| Keyboard   | `CHROMA_CUSTOM2` (Keyboard::v2) | 8 x 24 (falls back to 6 x 22 `CHROMA_CUSTOM`) |
| Mouse      | `CHROMA_CUSTOM2`               | 9 x 7       |
| Mousepad   | `CHROMA_CUSTOM2` (Mousepad::v2) | 20 LEDs (falls back to 15 LEDs) |
| Headset    | `CHROMA_CUSTOM`                | 5 LEDs      |
| Keypad     | `CHROMA_CUSTOM`                | 4 x 5       |
| ChromaLink | `CHROMA_CUSTOM`                | 5 LEDs      |

* Initialization uses `InitSDK` with application info, so the app shows up in the Razer Chroma app
  (allow it under *Chroma Connect* / *Apps*).
* "Extended layouts (Chroma SDK v4)" in the tray menu switches the extended grids on or off.
* The "max fps" setting is now applied to the capture loop (capped at 60 fps).
* **Synapse 4 takeover workaround:** Synapse hibernates its hidden dashboard page about two minutes after
  it starts; an SDK app started after that is ignored until Synapse restarts. Light4Win reads the Synapse
  lighting-engine log every 30 s: if Synapse has not switched to `chromaConnect` within 60 s of the
  registration, Light4Win closes Synapse (`RazerAppEngine.exe --exit-application`) and starts it again hidden
  with its autostart command line (at most once every 10 minutes, gives up after 2 failed attempts).
  Tray option: "Auto-restart Synapse if it ignores Light4Win".
* Light4Win also re-registers by itself after a Synapse / Chroma SDK service restart, and waits for Synapse at Windows startup.
* Each frame is downscaled once on the GPU (to about 240x135, 640x180 on a 5120x1440 screen) and averaged into
  a 168x72 colour buffer that all devices read from (about 3x less CPU than resizing the screenshot for every device).
  The capture size is the real one in pixels, whatever the Windows display scaling.
* The screen capture pauses on the lock screen, UAC prompts, Ctrl+Alt+Del or a display change, and resumes by
  itself (retried every second) instead of closing the app.
* Autostart uses the `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` key (`Light4Win`);
  the `RazerAmbilight` value and the Startup-folder shortcut of older versions are removed.

### Build
.NET 10 SDK (Windows, x64). Screen capture uses Vortice.Windows (Direct3D 11 / DXGI Desktop Duplication).
```
dotnet build Ambilight\Ambilight.csproj -c Release
dotnet publish Ambilight\Ambilight.csproj -c Release -o publish
```
`publish\Light4Win.exe` is a single self-contained executable (no .NET runtime and no other file needed):
copy it anywhere, for example `%LOCALAPPDATA%\Programs\Light4Win`, and enable "Autostart" from the tray menu.
Settings are stored per executable path (`%LOCALAPPDATA%\Light4Win\Light4Win_Path_<hash>\<version>`): replacing the exe
at the same place keeps them, also with a newer version (they are carried over on its first start); moving the exe
starts from the default settings. Logs are written to `%LOCALAPPDATA%\Light4Win\logs` (7 days kept).
The old `Installer\Installer.vdproj` (Visual Studio installer project) is not part of the .NET 10 build.

## Download:
* Light4Win: download `Light4Win.exe` from the [latest release](https://github.com/Bl4nk4242/Light4Win/releases/latest),
  or build it with the commands above (branch `razer-sdk-v4`).
* Original version by Nico Jeske (Chroma SDK v3, .NET Framework): https://github.com/nicojeske/RazerAmbilight/releases

Make sure that you have Razer Synapse running. Otherwise the app won't work.

## Note:
The executable is not signed, so Windows SmartScreen may show a warning the first time it is started.

## Credits
* Original author: [Nico Jeske](https://github.com/nicojeske) — [nicojeske/RazerAmbilight](https://github.com/nicojeske/RazerAmbilight)
* Light4Win fork ([Bl4nk4242](https://github.com/Bl4nk4242)): Chroma SDK v4, Synapse 4 workaround and .NET 10 update

## Legal notice

**License.** This project is distributed under the [MIT License](LICENSE). The original code is
Copyright © 2020 Nico Jeske; the changes made in this fork (Light4Win) are Copyright © 2026 Bl4nk4242.
Both notices must be kept in any copy or substantial portion of the software.

**Trademarks.** Razer, Razer Chroma, Razer Synapse and the Razer logos are trademarks or registered trademarks
of Razer Inc. Ambilight is a registered trademark of Koninklijke Philips N.V. Windows and DirectX are trademarks of
the Microsoft group of companies. All other trademarks belong to their respective owners. These names are used only
to describe the hardware and software this program works with (nominative use).

**No affiliation.** Light4Win is an independent, free, non-commercial community project. It is **not** affiliated with,
sponsored, endorsed or approved by Razer Inc., Koninklijke Philips N.V. or Microsoft Corporation, nor by the
author of the original project (Nico Jeske).

**Razer Chroma SDK.** The Razer Chroma SDK is not included in or distributed with this project. The program loads
`RzChromaSDK64.dll`, which is installed on your computer by Razer Synapse, and its use is subject to Razer's own
terms and the [Razer Chroma SDK license](https://developer.razer.com/).

**Third-party components.** This project uses open-source libraries (NLog, Vortice.Windows, SharpGen.Runtime and,
in the self-contained executable, the .NET runtime). Their licenses and copyright notices are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

**No warranty.** The software is provided "as is", without warranty of any kind (see the [LICENSE](LICENSE)).
Use it at your own risk. In particular, the optional "Auto-restart Synapse" feature closes and restarts
Razer Synapse on your computer; it can be turned off in the tray menu.

**Privacy.** The program collects and sends no data. The screen is processed only in memory to compute the
colours; nothing is recorded or transmitted. Settings and logs (7 days) are stored locally in `%LOCALAPPDATA%`.
Its only communication is with the local Razer Chroma SDK installed by Razer Synapse; what Razer Synapse itself
collects is governed by Razer's privacy policy.
