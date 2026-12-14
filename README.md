# Mouse Beyond Borders

Control your Android phone with your PC's keyboard and mouse over Wi-Fi, the way Mouse Without Borders lets you move between PCs: push the cursor off the edge of your monitor and it appears on the phone, with a real Android pointer and a real hardware keyboard (Turkish Q and every other layout work natively).

Status: early development. See `docs/superpowers/specs/` for the design and `docs/superpowers/plans/` for the current plan.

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
  - Two-way clipboard for text (up to 1 MiB), on by default, switchable in the window
    (`docs/spikes/2026-12-14-clipboard.md`).
  - Still to do: hands-on check with the phone, final review.
- Open issue: on the office Wi-Fi, wireless debugging keeps switching itself off (see `docs/spikes/2026-12-11-network.md`).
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
