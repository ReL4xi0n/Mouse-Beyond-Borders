<img src="assets/logo.svg" width="112" alt="">

# Mouse Beyond Borders

Control your Android phone with your PC's keyboard and mouse over Wi-Fi, the way Mouse Without Borders lets you move between PCs: push the cursor off the edge of your monitor and it appears on the phone, with a real Android pointer and a real hardware keyboard (Turkish Q and every other layout work natively).

Status: early development. See `docs/superpowers/specs/` for the design and `docs/superpowers/plans/` for the current plan.

## Download and use

1. Get `MouseBeyondBorders-<version>-win-x64.zip` from
   [Releases](https://github.com/ReL4xi0n/Mouse-Beyond-Borders/releases) and unzip it into a folder of your own
   (the app keeps its settings next to the exe). No .NET install is needed.
2. Install adb: `winget install Google.PlatformTools` (or put `"AdbPath"` into `appsettings.json`).
3. Phone: Settings → Developer options → turn on **Wireless debugging**, and also turn on
   "Disable adb authorization timeout" so the pairing does not expire after a week.
4. Start `MouseBeyondBorders.exe`. Once, pair: on the phone tap "Pair device with pairing code" and type the
   address and code it shows into the window's **Eşleştir** box. Later the app connects by itself seconds after
   Wireless debugging is turned on, also over USB tethering; if it ever does not, type the address from the Wireless debugging screen into **Elle bağlan**.
5. Drag the phone in the window to the monitor side you want, then push the cursor through that side.
   `Ctrl+Alt+Home` always returns to the PC.
6. To choose exactly where the cursor crosses, press **Cetvel** (ruler). Each screen shows a ruler of its own, in
   real centimetres, with a blue stretch the cursor crosses: green end to green end, pink end to pink end. Drag it by
   its middle, or by an end to change its length; double-click to reset it. Set the phone's one on the phone, with
   the same mouse. While you move along the monitor's ruler, a white line on the phone shows where you would come out.

Nothing is installed on the phone: the app copies its phone part to a temporary folder and runs it from there.
To have it as an app too, turn on **Telefona uygulama olarak kur** in the window; turning it off removes it.

Windows 10/11 x64, Android 11+ (tested on a Galaxy A54, Android 16). The server APK is debug-signed and is
installed by the app over adb; there is nothing to install on the phone by hand.

## Developer setup (Windows, no admin rights needed)

```powershell
powershell -ExecutionPolicy Bypass -File scripts\setup-dev.ps1   # installs .NET 10, JDK 17, Android SDK, Gradle into %LOCALAPPDATA%\mbb-dev
. scripts\env.ps1                                                 # puts them on PATH for the current shell
dotnet test pc\MouseBeyondBorders.sln
```

## Where things stand (2026-12-14)

Plan 1 (walking skeleton, `docs/superpowers/plans/2026-12-11-walking-skeleton.md`) is almost done:

- Works on a Galaxy A54 (Android 16): the PC's mouse and keyboard drive a real Android pointer and keyboard over
  Wi-Fi; Turkish Q types correctly with no setup; push the phone cursor against its top edge to come back to the PC;
  `Ctrl+Alt+Home` always returns to the PC.
- Pointer speed matches the PC: one PC pixel moves the phone cursor one phone pixel (tray menu: 0.5×–3×). While
  connected the phone's own mouse acceleration is off; its settings come back on disconnect
  (`docs/spikes/2026-12-14-pointer-speed.md`).
- Plan 2 (`docs/superpowers/plans/2026-12-14-window-placement-clipboard.md`):
  - A main window (tray icon: double-click or "Aç") shows the connected phone and its status, draws the real
    monitors, and lets you drag the phone to any free monitor side; the cursor crosses there and comes back
    from the phone's facing edge at the matching point.
  - The phone's screen live in the window, usable from there: the phone's own cursor follows the pointer over the
    picture, clicks, wheel and (after a click) the keyboard go to the phone. H.264 from the phone's encoder over its own
    socket (`mbb-screen`), decoded with Media Foundation; recorded only while the window shows it.
  - Two-way clipboard for text (up to 1 MiB), on by default, switchable in the window
    (`docs/spikes/2026-12-14-clipboard.md`).
  - Pairing and connecting by hand from the window, for networks where mDNS does not reach the PC.
  - Where mDNS does not get through (USB tethering, filtered Wi-Fi) the app finds the random wireless-debugging port
    by asking the phone itself, all 28,000 ports in about 3 seconds. Only the phone is asked: the other end of USB
    tethering, or the device with the phone's Wi-Fi hardware address.
  - Still to do: hands-on check of placement and clipboard with the phone.
- Wireless debugging that "switches itself off" was found to die with USB mode changes while USB debugging is off;
  the window says so and turns USB debugging on (see `docs/spikes/2026-12-16-adbd-usb.md`).
  Moving adb to a fixed port (`adb tcpip 5555`) was tried and reverted: on the A54 it killed wireless debugging's
  own listener while the phone still showed it as on.
- Still to do in Plan 1: hands-on check of the tray app, final review.
- Spike results: `docs/spikes/`. Throwaway spike code: branch `spike/pointer`.

## Running it

1. Phone: Developer options → Wireless debugging on → "Pair device with pairing code", then on the PC:
   `adb pair <ip>:<pair-port> <code>` and `adb connect <ip>:<port>` (after `. scripts\env.ps1`).
2. Build: `cd android; .\gradlew.bat :app:assembleDebug` and `dotnet build pc\MouseBeyondBorders.sln`.
3. End-to-end check without hooks: `dotnet run --project pc\src\Mbb.Probe -- <ip>:<port>`.
4. Tray app: start `pc\src\Mbb.Tray\bin\Debug\net10.0-windows\MouseBeyondBorders.exe`. It finds the paired
   phone over mDNS (if it is the only one; otherwise put `"Device": "<ip>:<port>"` into `appsettings.json`
   next to it once). It saves the address and the phone's serial, finds the phone again when wireless
   debugging comes back on a new port or network, and reconnects by itself after a drop. The window opens on
   first run (later: double-click the tray icon). By default the phone sits below the primary monitor: push the
   cursor down through the middle third of its bottom edge. Drag the phone in the window to move it.

## License

Apache-2.0
