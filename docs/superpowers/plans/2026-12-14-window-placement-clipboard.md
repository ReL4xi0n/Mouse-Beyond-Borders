# Window, Phone Placement and Clipboard Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The tray app gets a window that shows which phone is connected. In that window the user drags the phone to any outer edge of any monitor, and the pointer crosses from that edge. Text copied on either side is pasteable on the other.

**Architecture:** Placement is pure geometry in `Mbb.Core/Layout`. It turns monitor bounds and a saved `PhonePlacement` into the `EdgeZone` the `InputRouter` watches. The PC tells the server which phone edge faces the monitor (`SetPhoneEdge`) and where the pointer enters (`EnterAt`). The server answers with `EdgeHit` as a fraction along that edge. Clipboard text travels as `ClipboardChunk` frames in both directions. On each side a `ClipboardSync` suppresses echoes. On the phone the server reaches `IClipboard` as the shell user.

**Tech Stack:** .NET 10 WPF (net10.0-windows), xUnit; Kotlin, `app_process` shell server, JUnit 4; hidden APIs through reflection (`IClipboard`, `DisplayManagerGlobal`).

**Spec:** `docs/superpowers/specs/2026-12-11-mouse-beyond-borders-design.md`, §3.3 (pano), §7.2 (yerleşim, geçiş, dönüş), §7.4 (pano), §8 (ayarlar penceresi).

## Global Constraints

- Package `io.github.rel4xi0n.mbb`; socket `mbb`; forward port 27184; Apache-2.0.
- Every UI string is Turkish.
- Clipboard is text only in v1 (spec §4: "pano v1'de sadece metin").
- Default placement: under the middle of the primary monitor's bottom edge (spec §7.2), covering the middle third as today.
- The low-level hook thread never waits: router methods return at once (existing `InputRouter` rule).
- Commit and push to `origin main` after each task.
- Wire messages stay in step in `pc/src/Mbb.Core/Protocol/Messages.cs` and `android/.../server/protocol/Message.kt`.

## Review Focus

1. **Rotated phone.** Return edges on the right or bottom of a landscape phone must use the live display size, not the size from connect time. Task 2 adds `edgeHitUsesLiveDisplaySize`.
2. **Monitor unplugged or rearranged** while the phone is attached to it. Fall back to the default placement with no crash. Task 3 adds `Zone_FallsBackToPrimary_WhenMonitorIsGone`.
3. **Side shared with another monitor.** The pointer would cross into that monitor, so the phone may not sit there. Snap only to free sides. Task 3 adds `Snap_SkipsSidesSharedWithAnotherMonitor`.
4. **Clipboard echo and size.**
   - A text that arrived from the other side must not be sent back.
   - Text over 1 MiB is not sent.
   - Non-text clipboard content is ignored.
   - Tasks 6 and 7 add `RemoteTextIsNotSentBack`, `TooLargeIsSkipped` and `NonTextIsIgnored`.
5. **Clipboard busy on Windows.** `OpenClipboard` fails while another app holds the clipboard. Retry with a short backoff and never throw on the UI thread. Task 7 covers this manually; it is in its checklist.

---

### Task 1: Protocol additions (both sides)

**Files:**
- Modify: `pc/src/Mbb.Core/Protocol/{Messages,FrameWriter,FrameReader}.cs`, `pc/tests/Mbb.Core.Tests/Protocol/FrameTests.cs`
- Modify: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/protocol/{Message,FrameWriter,FrameReader}.kt`, `android/app/src/test/.../protocol/FrameTest.kt`

**Interfaces (produces), same names on both sides:**
- `EdgeHit(byte Edge, ushort Along)`, type 0x83, payload 3 bytes. This **replaces** the X,Y form. `Along` is the permille position along the edge, left→right or top→bottom.
- `SetPhoneEdge(byte Edge)`, type 0x0A, payload 1 byte: the phone edge that faces the monitor.
- `EnterAt(byte Edge, ushort Along)`, type 0x0B, payload 3 bytes: put the phone cursor on that edge at that permille.
- `ClipboardChunk(bool Last, byte[] Data)`, type 0x09, **used in both directions**; payload is u8 flags (bit0 = last) followed by the data. Update the `MessageType` comment ("0x09 travels both ways"). C# `ClipboardChunk.MaxData = 60_000`.
- Edge constants stay `Top=0, Bottom=1, Left=2, Right=3`.

- [ ] **Step 1:** Add the round-trip cases to `AllMessages()` (C#), plus one exact-bytes test per new type, and the Kotlin equivalents:
  - `EdgeHit(Top, 500)` → `00 04 83 00 01 F4`
  - `SetPhoneEdge(Right)` → `00 02 0A 03`
  - `EnterAt(Left, 1000)` → `00 04 0B 02 03 E8`
  - `ClipboardChunk(true, "ığ"u8)` → `00 06 09 01 C4 B1 C4 9F`

  Also fix the existing EdgeHit tests and usages to the new shape.
- [ ] **Step 2:** Run `dotnet test pc/tests/Mbb.Core.Tests` and `gradlew :app:testDebugUnitTest`. Expected: compile failures naming the new types.
- [ ] **Step 3:** Implement the encode and decode on both sides. `ClipboardChunk` equality in C# compares `Data` by content (override `Equals`, as `KeyboardReport` does in Kotlin).
- [ ] **Step 4:** Both test suites pass.
- [ ] **Step 5:** Commit `feat(protocol): edge-aware enter/return and clipboard chunks`, then push.

### Task 2: Server: any return edge, entering at a point, live display size

**Files:**
- Create: `android/.../server/DisplaySize.kt`
- Modify: `Dispatcher.kt`, `PointerScaler.kt`, `Server.kt`, `DispatcherTest.kt`

**Interfaces:**
- Consumes: Task 1 messages.
- Produces:
  - `data class Size(val width: Int, val height: Int)`.
  - `fun interface DisplaySize { fun current(): Size? }`.
  - `DisplayManagerDisplaySize`, which reflects `android.hardware.display.DisplayManagerGlobal.getInstance().getDisplayInfo(0)` and reads its `logicalWidth` and `logicalHeight` fields. Fall back to the `wm size` value given at construction.
  - `PointerScaler.countsFor(pixels: Double): Int`: pixels at speed 1, rounded, leaving the carried remainder untouched.
  - `Dispatcher(mouse, keyboard, cursor, scaler, display: DisplaySize = DisplaySize { null }, wake)`. Its watched edge defaults to `EdgeHit.TOP` and is changed by `SetPhoneEdge`.

- [ ] **Step 1: Failing tests in `DispatcherTest`:**
  - `moveRightAtRightEdgeReportsEdgeHitWithAlong`: display 1080×2340, edge RIGHT, cursor (1079, 1170), `MouseMove(4, 0)` → `EdgeHit(RIGHT, 500)`.
  - `moveDownAtBottomEdgeReportsEdgeHit`: edge BOTTOM, cursor (540, 2339), `MouseMove(0, 3)` → `EdgeHit(BOTTOM, 500)`.
  - `edgeHitUsesLiveDisplaySize`: edge RIGHT; the display reports 2340×1080 (landscape); cursor (2339, 540); `MouseMove(5, 0)` → `EdgeHit(RIGHT, 500)`.
  - `movingAlongTheWatchedEdgeIsNotAHit`: edge TOP, cursor (540, 0), `MouseMove(5, 0)` → null, and one move report is sent.
  - `enterAtPutsTheCursorOnThatEdge`: scaler at 0.5 px/count, cursor (100, 900), display 1080×2340, `EnterAt(TOP, 1000)`. The x counts in the sent reports sum to `round((1079 - 100) / 0.5)`. The y counts sum to at most `-(900 / 0.5)`, an overshoot that the screen clamps to y = 0.
  - Update existing tests to `EdgeHit(TOP, along)`.
- [ ] **Step 2:** Run the tests. Expected: FAIL, no `SetPhoneEdge`/`EnterAt` handling.
- [ ] **Step 3:** Implement.
  - Hit rule, read before the move lands, only when the move points outward on the watched edge:
    - TOP: `dy < 0 && y <= 0.5`
    - BOTTOM: `dy > 0 && y >= h - 1.5`
    - LEFT: `dx < 0 && x <= 0.5`
    - RIGHT: `dx > 0 && x >= w - 1.5`
  - `along` = `x / (w - 1)` for TOP/BOTTOM and `y / (h - 1)` for LEFT/RIGHT, times 1000, rounded and clamped to 0..1000.
  - The size is `display.current()`, or the last known `ScreenInfo` size.
  - `EnterAt`: target the point on the edge. Overshoot 20 px outward on the edge's axis so the screen clamps the cursor exactly onto the edge. Send with `countsFor`.
  - `Server.kt` builds `DisplayManagerDisplaySize(screen)`.
- [ ] **Step 4:** Tests pass. On the phone, check `DisplayManagerDisplaySize` once with a throwaway `adb shell` call to `CursorProbe` extended to print the size; keep that print.
- [ ] **Step 5:** Commit `feat(server): return from any phone edge, enter at a point`, then push.

### Task 3: PC geometry: sides, zones, placement, snapping

**Files:**
- Create: `pc/src/Mbb.Core/Layout/{ScreenSide,MonitorInfo,PhonePlacement,PhoneLayout}.cs`, `pc/tests/Mbb.Core.Tests/Layout/PhoneLayoutTests.cs`
- Modify: `pc/src/Mbb.Core/Input/EdgeZone.cs`, `InputRouter.cs`, `pc/tests/.../InputRouterTests.cs`

**Interfaces (produces):**
- `enum ScreenSide : byte { Top = 0, Bottom = 1, Left = 2, Right = 3 }`; `ScreenSide.Opposite()` extension.
- `readonly record struct Rect(int Left, int Top, int Right, int Bottom)`, with exclusive `Right` and `Bottom`.
- `record MonitorInfo(string Device, Rect Bounds, bool Primary)`.
- `record PhonePlacement(string Monitor, ScreenSide Side, double Center)`. `Center` is the zone's middle along the side, 0..1. `PhonePlacement.Default` is `("", Bottom, 0.5)`, where `""` means the primary monitor.
- `readonly record struct EdgeZone(ScreenSide Side, int Line, int From, int To)`. For Top/Left, `Line` is the first pixel row/column; for Bottom/Right it is the exclusive end. `From..To` is inclusive along the side.
  - `bool Hits(int x, int y, int dx, int dy)`: on or past the line, inside From..To, moving outward.
  - `ushort AlongPermille(int x, int y)`.
  - `(int X, int Y) PointAt(ushort along, int inset)`: inside the monitor, `inset` px from the line.
- `static class PhoneLayout`:
  - `EdgeZone Zone(IReadOnlyList<MonitorInfo> monitors, PhonePlacement p)`. The zone length is a third of the side, centred at `Center`, clamped inside the side. An unknown monitor falls back to `Default` on the primary.
  - `PhonePlacement? Snap(IReadOnlyList<MonitorInfo> monitors, double x, double y)`. Picks the nearest free side to the point (in screen pixels) and sets `Center` to the point's projection. Returns null if no side is free.
  - `bool IsFree(IReadOnlyList<MonitorInfo> monitors, EdgeZone zone)`. False when another monitor touches that line anywhere in From..To.
- `InputRouter`:
  - `EdgeZone Zone { get; set; }`, thread-safe under `_gate`.
  - On entering it posts `Wake`, then `EnterAt((byte)Zone.Side.Opposite(), Zone.AlongPermille(x, y))`.

- [ ] **Step 1: Failing tests:**
  - `Zone_DefaultIsMiddleThirdOfPrimaryBottom`: primary (0, 0, 1920, 1080) → `EdgeZone(Bottom, 1080, 640, 1280)`.
  - `Zone_RightSide_CenteredAtQuarter`: side Right, Center 0.25 on (0, 0, 1920, 1080) → `Line 1920`, From 0, To 360. The third (360) is clamped to start at 0.
  - `Zone_FallsBackToPrimary_WhenMonitorIsGone`.
  - `Snap_PicksNearestSide`: a point below the middle of the primary → (primary, Bottom, ~0.5).
  - `Snap_SkipsSidesSharedWithAnotherMonitor`: a second monitor at (1920, 0, 3840, 1080); a point just right of x = 1920 at mid-height → the second monitor's right side or another free side, never the primary's Right.
  - `Hits_RightZone_RequiresOutwardMove`.
  - `AlongPermille_AndPointAt_RoundTrip`.
  - In `InputRouterTests`:
    - `Entering_PostsEnterAtOppositeEdge`: zone Bottom → `EnterAt(Top, along)`.
    - `ZoneCanChangeWhileRunning`.
    - Update the existing tests to the new `EdgeZone` shape.
- [ ] **Step 2:** Run the tests. Expected: FAIL.
- [ ] **Step 3:** Implement. `EdgeZone.BottomCenterThird` is removed; callers use `PhoneLayout.Zone`.
- [ ] **Step 4:** All PC tests pass.
- [ ] **Step 5:** Commit `feat(layout): phone on any free monitor side`, then push.

### Task 4: Tray wiring for placement

**Files:**
- Create: `pc/src/Mbb.Tray/Monitors.cs`: `static IReadOnlyList<MonitorInfo> Current()` from `Screen.AllScreens`, in physical pixels (the app is PerMonitorV2).
- Modify: `pc/src/Mbb.Tray/App.xaml.cs`

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces:
  - `Settings.Placement` (a `PhonePlacement`; default `PhonePlacement.Default`).
  - `App.SetPlacement(PhonePlacement)`: saves the placement, updates `_router.Zone`, and sends `SetPhoneEdge(side.Opposite())`.
  - `App.Monitors` (current list).
  - `event Action? StateChanged`, for Task 8.

- [ ] **Step 1:** On connect, send `SetPhoneEdge(placement.Side.Opposite())` after `PointerSpeed`. Build the router with `PhoneLayout.Zone(...)`.
- [ ] **Step 2:** `EdgeHit` from the phone: `_returnPoint = zone.PointAt(hit.Along, inset: 40)`, then `ForcePc`. The `ModeChanged(Pc)` handler uses `_returnPoint`; without one it uses the entry point.
- [ ] **Step 3:** `SystemEvents.DisplaySettingsChanged` recomputes the monitors and `_router.Zone`. Unsubscribe on exit.
- [ ] **Step 4:** Build. Manual check: put `"Placement": {"Monitor": "", "Side": 3, "Center": 0.5}` (Right) in appsettings. The pointer enters through the primary's right edge, arrives on the phone's left edge at the matching height, and comes back through the phone's left edge at the matching height.
- [ ] **Step 5:** Commit `feat(tray): honour the saved phone placement`, then push.

### Task 5: Spike: clipboard as the shell user on Android 16

**Files:**
- Create: `docs/spikes/2026-12-14-clipboard.md`; throwaway code on branch `spike/clipboard`.

- [ ] **Step 1:** In a throwaway `ClipboardSpike` main, run as shell. Get `IClipboard` via `ServiceManager.getService("clipboard")` and `IClipboard$Stub.asInterface`. List the declared `getPrimaryClip`, `setPrimaryClip` and `addPrimaryClipChangedListener` overloads. Call them with package `com.android.shell`, attribution tag `null`, user 0 and device id 0 (`Context.DEVICE_ID_DEFAULT`), choosing parameters by count and type.
- [ ] **Step 2:** On the A54, verify:
  1. Read works while another app is in the foreground.
  2. Write shows up when pasting in Samsung Notes.
  3. The listener fires on a copy in Chrome.
  4. Whether One UI shows a toast.
- [ ] **Step 3:** Record the exact working signatures and the results; decide listener vs. a 500 ms poll. Commit the doc to main and push.

### Task 6: Server clipboard

**Files:**
- Create: `android/.../server/clipboard/{ClipboardSync,PhoneClipboard}.kt`, `android/.../test/.../clipboard/ClipboardSyncTest.kt`
- Modify: `Server.kt`, `Dispatcher.kt`

**Interfaces:**
- Consumes: `ClipboardChunk` (Task 1); the Task 5 signatures.
- Produces:
  - `class ClipboardSync(send: (Message) -> Unit, write: (String) -> Unit)`.
  - `fun onLocal(text: String?)`: null or blank is ignored. Text equal to the last synced text is ignored. UTF-8 over `MAX_BYTES = 1_048_576` is skipped. Otherwise send it in chunks of `MAX_DATA = 60_000`.
  - `fun onRemote(chunk: ClipboardChunk)`: assemble; on `last`, decode, remember as the last synced text, and `write` it.
  - `interface PhoneClipboard { fun read(): String?; fun write(text: String); fun listen(onChange: () -> Unit) }`. The implementation `ShellClipboard` uses reflection with the Task 5 signatures and falls back to polling `read()` every 500 ms if `listen` fails.

- [ ] **Step 1: Failing tests:**
  - `localTextIsSentAsOneChunk`
  - `largeTextIsSplitAndReassembled`: 150 000 chars of `ğ`, with a round trip through a second `ClipboardSync`.
  - `RemoteTextIsNotSentBack`: `onRemote(...)` then `onLocal(same)` sends nothing.
  - `TooLargeIsSkipped`
  - `NonTextIsIgnored`: `onLocal(null)`.
  - `sameLocalTextTwiceIsSentOnce`
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement. Dispatcher passes `ClipboardChunk` to a `clipboard: (ClipboardChunk) -> Unit` constructor parameter, defaulting to no-op. The server wires `ShellClipboard` to `ClipboardSync`, and `send` writes to the client output under a lock shared with the reply path.
- [ ] **Step 4:** Tests pass. On the phone, copy in Chrome and see `[mbb] clipboard → PC (n bytes)` in the server log.
- [ ] **Step 5:** Commit `feat(server): clipboard sync`, then push.

### Task 7: PC clipboard

**Files:**
- Create: `pc/src/Mbb.Core/Clipboard/ClipboardSync.cs`, `pc/tests/Mbb.Core.Tests/Clipboard/ClipboardSyncTests.cs`, `pc/src/Mbb.Tray/ClipboardWatcher.cs`
- Modify: `App.xaml.cs`

**Interfaces:**
- Consumes: `ClipboardChunk`; `IPhoneLink.Send`.
- Produces:
  - `ClipboardSync(Action<Message> send, Action<string> write)`, with `OnLocal(string?)` and `OnRemote(ClipboardChunk)`. Same rules and constants as Task 6.
  - `ClipboardWatcher : IDisposable`. It uses a message-only `HwndSource` plus `AddClipboardFormatListener` and raises `Changed` on the UI thread.
  - `Settings.ClipboardSync` (bool, default true).

- [ ] **Step 1:** Write the tests mirroring Task 6, in C#: `LocalTextIsSentAsOneChunk`, `LargeTextIsSplitAndReassembled`, `RemoteTextIsNotSentBack`, `TooLargeIsSkipped`, `NonTextIsIgnored`, `SameLocalTextTwiceIsSentOnce`.
- [ ] **Step 2:** Run. Expected: FAIL.
- [ ] **Step 3:** Implement `ClipboardSync`.
- [ ] **Step 4:** Tray wiring:
  - On `Changed`, read `Clipboard.ContainsText() ? Clipboard.GetText() : null`, with up to 5 tries 30 ms apart on `COMException`, and pass it to `OnLocal`.
  - `write` runs `Clipboard.SetText` on the dispatcher with the same retry.
  - Wire it only while `Settings.ClipboardSync` is on.
- [ ] **Step 5:** Tests pass. Manual checklist:
  - PC copy → phone paste (Turkish text).
  - Phone copy → PC paste.
  - No ping-pong in the log.
  - An image copy on the PC does nothing.
  - A busy clipboard (copy repeatedly in Excel) raises no exception.
- [ ] **Step 6:** Commit `feat(tray): two-way clipboard`, then push.

### Task 8: Main window

**Files:**
- Create: `pc/src/Mbb.Tray/MainWindow.xaml(.cs)`, `pc/src/Mbb.Tray/LayoutCanvas.cs`, `pc/src/Mbb.Core/Adb/PhoneInfo.cs`, `pc/tests/.../Adb/PhoneInfoTests.cs`
- Modify: `TrayIcon.cs`, `App.xaml.cs`

**Interfaces:**
- Consumes: `App.StateChanged`, `App.Monitors`, `App.SetPlacement`, `Settings`, `PhoneLayout.Snap/Zone`.
- Produces:
  - `record PhoneInfo(string Name, string Manufacturer, string Model, string Android, string Serial, string Address)`.
  - `PhoneInfo.ReadAsync(AdbClient)` reads these props in one `shell` call:
    - `settings get global device_name`
    - `getprop ro.product.manufacturer`
    - `getprop ro.product.model`
    - `getprop ro.build.version.release`
    - `getprop ro.serialno`

    The output is parsed by `PhoneInfo.Parse(string output, string address)`. When `device_name` is `null` or empty, `Name` falls back to "manufacturer model".

- [ ] **Step 1:** Write the failing tests `Parse_ReadsAllFields` and `Parse_NameFallsBackToModel`, run them (FAIL), implement, and run them again (PASS).
- [ ] **Step 2:** Window, using the `ui-ux-pro-max` and `impeccable` skills for the visual pass. One window with three sections:
  1. **Telefon**
     - The name in large type.
     - "samsung SM-A546E · Android 16" and "R5CW31CFCHB · 10.5.201.186:34323".
     - A status pill: Bağlı (green), Bağlanıyor… (amber), Bağlantı yok (grey) with the last error under it.
     - A "Yeniden bağlan" button.
  2. **Yerleşim**
     - `LayoutCanvas` draws every monitor, scaled to fit, numbered, with the primary marked.
     - The phone is a rounded rectangle on its zone: its facing side spans the zone, its depth is 25% of the monitor's perpendicular size, and it shows the phone name.
     - Dragging it previews `PhoneLayout.Snap` live (sides that are not free get no preview). On drop it calls `App.SetPlacement`.
     - Hint: "Telefonu sürükleyip bir monitör kenarına bırakın; imleç o kenardan geçer."
  3. **Ayarlar**
     - "Telefonda imleç hızı": a ComboBox with the tray values, kept in step with the tray menu.
     - "Pano paylaşımı": a CheckBox.
- [ ] **Step 3:** Tray: add a bold "Aç" item at the top; double-clicking the icon also opens the window. The window hides on close and shows itself on first run (no saved `Device`).
- [ ] **Step 4:** Build. Manual check:
  - The window shows Galaxy A54 5G and the live status.
  - Dragging the phone to the primary's left side makes the pointer cross there.
  - The speed and clipboard settings persist across restarts.
- [ ] **Step 5:** README "Running it" and "Where things stand" updated. Commit `feat(tray): main window with phone status, placement and settings`, then push.
