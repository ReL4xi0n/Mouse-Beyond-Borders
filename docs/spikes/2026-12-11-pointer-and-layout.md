# Spikes 1 & 4 — Phone cursor position and Turkish Q layout (2026-12-11)

Device: Galaxy A54 5G, Android 16, One UI 8.5. Throwaway code: branch `spike/pointer` (`PointerSpike.kt`).

## Spike 1 — Where is the phone's cursor? → **`uhid+server-reported`**

Android 16's hidden `IInputManager` (reached through `ServiceManager.getService("input")`) has
`getCursorPositionInLogicalDisplay(int displayId): PointF` and `getCursorPositionInPhysicalDisplay(int)`.
Called by the shell user from `app_process`, both work with no extra permission:

| Pointer after… | Reported position |
|---|---|
| pushing far up-left | (0.0, 0.0) |
| 10 slow moves of (+10, +15) | (503.9, 755.8) |
| 5 fast moves of (+100, +100) | (1079.0, 2339.0) — clamped to the 1080×2340 screen |

Cost: **~0.17 ms per call** (100 calls timed), cheap enough to read after every move batch.

So the plan keeps the real Android pointer (UHID relative mouse) and the input server reports the cursor position;
candidates 3 (injected events + overlay cursor) and 2 (estimating on the PC) are not needed.

**Side finding — Android scales hard.** 100×150 device units moved the pointer ~504×756 px (≈5×) with
`pointer_speed` = 0: density scaling plus Android's acceleration curve. Estimation on the PC would have drifted badly.
It also means the PC must not add Windows' own acceleration on top: Spike 2 (Raw Input deltas) matters, and a
user-facing speed setting will likely be needed.

**For Plan 2 (edge return):** after applying each `MouseMove`, the server reads the position; when the cursor sits on
the edge facing the monitor and the move pushes further out, it sends a new phone→PC message (e.g. `EdgeHit(edge, x, y)`)
and the PC takes control back at the matching x. Older Android versions without this API would need candidate 3.

## Spike 4 — Turkish Q layout → **`auto`**

With no setup at all, the virtual keyboard typed `ığüşöç` correctly into a text field (read back via uiautomator:
U+0131 U+011F U+00FC U+015F U+00F6 U+00E7). One UI assigned the Turkish Q layout to the new keyboard by itself,
most likely from the system language. No layout wizard is needed for this phone; keep a "check your layout" hint
for other devices.
