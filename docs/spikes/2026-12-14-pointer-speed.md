# Spike: matching the phone pointer to the PC (2026-12-14)

**Problem.** The phone cursor ran far faster than the PC cursor ("imleç çok hızlı").

## What Android does to a mouse count (Galaxy A54, Android 16, One UI 8.5)

`dumpsys input`, Cursor Input Mapper of "MBB Mouse":

- `XScale: 1.406`: density scaling, 450 dpi / 320.
- Acceleration curve at `pointer_speed=0`, `mouse_pointer_acceleration_enabled` unset (on):
  `{32 mm/s, 2.04}`, `{52.8, 3.07}`, `{119, 4.66}`, `{inf, 9.63}`. Gain is speed dependent.
- So a count became 2.9–13.5 px. Windows had already accelerated the motion ("Enhance pointer
  precision"), so the motion was accelerated twice.

Both settings are writable by the shell user:

| `mouse_pointer_acceleration_enabled` | `pointer_speed` | curve |
|---|---|---|
| unset (on) | 0  | 4 segments, 2.04 … 9.63 |
| 0          | 0  | `{inf, 2.0416}` (flat) |
| 0          | -7 | `{inf, 0.20416}` (flat) |

## Decision

- **While the PC is connected:** the server sets acceleration off and `pointer_speed=-7`. This gives a
  flat gain under one pixel per count.
  - The originals are stashed in `/data/local/tmp/mbb-pointer-settings` and restored on disconnect.
  - A killed server restores them on its next start.
- **Gain:** the server measures pixels per count on the real cursor (`GainCalibrator`). It nudges the
  cursor ~40 px and back, and reads the position through `IInputManager`.
  - Measured: **0.2871 px/count**. This equals XScale × flat gain (0.28705), so the dumpsys numbers
    were right.
  - Calibration stays the source of truth, because it holds on devices whose curve units we have not
    checked.
- **Mapping:** the PC sends PC pixels (after Windows' own acceleration, which is what the user is used
  to). The server turns them into counts with `speed / pxPerCount`, carrying the fractional remainder.
  - `speed` defaults to 1.0: one PC pixel is one phone pixel.
  - The tray menu offers 0.5×–3×; the value is stored in appsettings `PointerSpeed` and sent as the
    `PointerSpeed` message (0x08, u16 permille).

## Bursts drop movement

300 px sent as 100 back-to-back 3 px frames moved the cursor only 216 px, against 600 expected at 2×.

Each frame became a report, and the burst overflowed the kernel's evdev buffer. Paced frames, and a few
large frames, were exact: 300 px → 300.0 px; 400 px → 400.2 px.

Wi-Fi stalls deliver exactly such bursts. Two fixes:

- The server merges queued `MouseMove` frames (`FrameReader.hasBuffered`) into one move. Other
  messages keep their order.
- Mouse x/y are now 16-bit in the HID descriptor (7-byte report), so a merged move is still one report.

## Dev tool

`CursorProbe` prints the cursor position:

```
adb shell CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.CursorProbe
```
