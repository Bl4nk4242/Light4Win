# Razer Ambilight
[Website](https://nicojeske.de/razer-ambilight/)

[Youtube Video](https://www.youtube.com/watch?v=ifXCZJyoKsw)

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
  it starts; an SDK app started after that is ignored until Synapse restarts. Ambilight reads the Synapse
  lighting-engine log every 30 s: if Synapse has not switched to `chromaConnect` within 60 s of the
  registration, Ambilight closes Synapse (`RazerAppEngine.exe --exit-application`) and starts it again hidden
  with its autostart command line (at most once every 10 minutes, gives up after 2 failed attempts).
  Tray option: "Auto-restart Synapse if it ignores Ambilight".
* Ambilight also re-registers by itself after a Synapse / Chroma SDK service restart, and waits for Synapse at Windows startup.
* Each frame is downscaled once on the GPU (to about 240x135, 640x180 on a 5120x1440 screen) and averaged into
  a 168x72 colour buffer that all devices read from (about 3x less CPU than resizing the screenshot for every device).
  The capture size is the real one in pixels, whatever the Windows display scaling.
* The screen capture pauses on the lock screen, UAC prompts, Ctrl+Alt+Del or a display change, and resumes by
  itself (retried every second) instead of closing the app.
* Autostart uses the `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` key (`RazerAmbilight`);
  the Startup-folder shortcut of older versions is removed when the option is changed.

### Build
.NET 10 SDK (Windows, x64). Screen capture uses Vortice.Windows (Direct3D 11 / DXGI Desktop Duplication).
```
dotnet build Ambilight\Ambilight.csproj -c Release
dotnet publish Ambilight\Ambilight.csproj -c Release -o publish
```
`publish\Ambilight.exe` is a single self-contained executable (no .NET runtime and no other file needed):
copy it anywhere, for example `%LOCALAPPDATA%\Programs\RazerAmbilight`, and enable "Autostart" from the tray menu.
Settings are stored per executable path (`%LOCALAPPDATA%\Ambilight\Ambilight_Path_<hash>\<version>`): replacing the exe
at the same place keeps them, also with a newer version (they are carried over on its first start); moving the exe
starts from the default settings. Logs are written to `%LOCALAPPDATA%\RazerAmbilight\logs` (7 days kept).
The old `Installer\Installer.vdproj` (Visual Studio installer project) is not part of the .NET 10 build.

## Download:
You can always download the latest release from here: https://github.com/nicojeske/RazerAmbilight/releases
Make sure that you have Razer Synapse running. Otherwise the app won't work.

## Note:
A Windows Smart Screen message may appear during installation. This tells you that my program is not signed by a certification authority recognized by Microsoft. Because these certifications cost a lot of money, which I cannot afford as a student, my program is therefore not signed.
