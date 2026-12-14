# Spike: clipboard as the shell user (2026-12-14)

Device: Galaxy A54 5G (SM-A546E), Android 16, One UI 8.5. Throwaway code: branch `spike/clipboard`
(`ClipboardSpike.kt`), run with `CLASSPATH=<apk> app_process / io.github.rel4xi0n.mbb.server.ClipboardSpike`.

## Access

`ServiceManager.getService("clipboard")` → `IClipboard$Stub.asInterface(binder)`. Declared on the A54:

```
ClipData getPrimaryClip(String pkg, String attributionTag, int userId, int deviceId)
void setPrimaryClip(ClipData clip, String pkg, String attributionTag, int userId, int deviceId)
void addPrimaryClipChangedListener(IOnPrimaryClipChangedListener l, String pkg, String attributionTag, int userId, int deviceId)
void removePrimaryClipChangedListener(IOnPrimaryClipChangedListener l, String pkg, String attributionTag, int userId, int deviceId)
```

Working arguments: pkg `com.android.shell`, attributionTag `null`, userId 0, deviceId 0.
Older Android versions have fewer trailing parameters, so the server picks the overload by name and
fills parameters by type (first String = package, other Strings null, ints 0).

`IOnPrimaryClipChangedListener` is a hidden interface: a copy of its AIDL in `src/main/aidl/android/content/`
(with `buildFeatures.aidl = true`) compiles a `Stub`; at run time the framework's class with the same descriptor is used.

## Results

| Check | Result |
|---|---|
| Write, then read back, with Instagram in the foreground | works |
| Read a clip another app copied (home screen in front) | works |
| Listener fires on our own write | yes, **twice** per change |
| Listener fires on another app's copy | yes, twice |
| One UI "pasted from clipboard" toast on read | none (screenshot 0.4 s after the read) |

Not checked: pasting our write in Samsung Notes by hand. A read-back through the service after a write is the
same data path; the end-to-end check is in the plan's final live test.

## Decision

Use the listener. Because it fires twice per change, the sync logic drops a local text equal to the last one
sent (`sameLocalTextTwiceIsSentOnce`). Fall back to a 500 ms poll only if registering the listener throws.
