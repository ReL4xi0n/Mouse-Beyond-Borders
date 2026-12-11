# Mouse Beyond Borders — Plan 1: Yürüyen İskelet (Walking Skeleton)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** PC'deki gerçek klavye ve mouse, imleç monitörün alt kenarından çıkınca Wi-Fi üzerinden Galaxy A54'ü kontrol etsin. Telefonda Android'in gerçek imleci görünsün, Türkçe Q klavye çalışsın. `Ctrl+Alt+Home` her zaman PC'ye geri dönsün. Tasarımdaki riskli noktalar (§9) bu planın içindeki denemelerle netleşsin.

**Architecture:** WPF tepsi uygulaması, low-level hook'larla girdiyi yakalar. Girdi saf bir `InputRouter` üzerinden ikili protokol mesajlarına çevrilir, `adb forward` tüneli içinden telefona gider. Telefonda, companion APK içindeki `Server` sınıfı `app_process` ile shell kullanıcısı olarak çalışır ve `/dev/uhid` üzerinden sanal HID mouse ve klavye oluşturur. Pano, QR eşleştirme, mDNS keşfi, otomatik yeniden bağlanma, yerleşim penceresi ve kenardan geri dönüş **bu planda yok**. Bunlar Plan 2+ kapsamında (en altta).

**Tech Stack:**
- PC: .NET 10 (C#), WPF + WinForms `NotifyIcon`, xUnit
- Android: Kotlin, Gradle (wrapper), JUnit 4, minSdk 30 / compileSdk 36
- Bağlantı: Android SDK platform-tools `adb.exe`

**Spec:** `docs/superpowers/specs/2026-12-11-mouse-beyond-borders-design.md`

## Global Constraints

- **PC:**
  - Windows 10/11.
  - **Yönetici izni yok.** Hiçbir kurulum adımı yönetici izni istememeli. Araçlar `%LOCALAPPDATA%\mbb-dev\` altına kurulur.
- **Telefon:** Android 11+ (minSdk 30). Hedef cihaz Samsung Galaxy A54 5G, güncel One UI.
- **Bağlantı:**
  - Telefon ile PC arasındaki tüm trafik adb'nin şifreli bağlantısı içinden geçer.
  - Input Server ağa port açmaz. Sadece `localabstract:mbb` soketini dinler.
- **Klavye:** Karakter değil, fiziksel tuş (HID usage) gönderilir.
- **Acil çıkış:** `Ctrl+Alt+Home` her durumda PC'ye döner. Bağlantı ölü olsa bile çalışır.
- **Takılı tuş önleme:** Her mod değişiminde ve her bağlantı kopuşunda basılı tüm tuş ve düğmeler bırakılır.
- **Kimlikler:**
  - applicationId / paket: `io.github.rel4xi0n.mbb`
  - sunucu sınıfı: `io.github.rel4xi0n.mbb.server.Server`
  - soket adı: `mbb`
  - PC'deki yerel forward portu: `27184`
- **Lisans:** Apache-2.0.
- **Commit:** Her görevin sonunda commit atılır ve `origin main`'e push edilir (gh aktif hesabı `ReL4xi0n` olmalı).

## Protokol (bütün görevler bunu kullanır)

Çerçeve (frame) yapısı: `u16 len` (big-endian; `type` + `payload` uzunluğu) + `u8 type` + `payload`. Bütün çok baytlı sayılar big-endian.

| type | yön | ad | payload |
|---|---|---|---|
| `0x01` | PC→tel | `MouseMove` | `i16 dx, i16 dy` |
| `0x02` | PC→tel | `MouseButtons` | `u8 mask` (bit0 sol, bit1 sağ, bit2 orta, bit3 geri, bit4 ileri) |
| `0x03` | PC→tel | `MouseWheel` | `i8 vertical` (+ = yukarı), `i8 horizontal` (+ = sağ) |
| `0x04` | PC→tel | `Keyboard` | `u8 modifiers, u8[6] usages` (HID boot raporu, boş = 0) |
| `0x05` | PC→tel | `ReleaseAll` | — |
| `0x06` | PC→tel | `Wake` | — |
| `0x07` | PC→tel | `Ping` | `u32 seq` |
| `0x81` | tel→PC | `Pong` | `u32 seq` |
| `0x82` | tel→PC | `ScreenInfo` | `u16 width, u16 height, u8 rotation (0..3)` |

Bilinmeyen `type` gelirse çerçeve atlanır (uzunluğu bilindiği için) ve bağlantı kopmaz.

## Review Focus

1. **Tuş ya da düğme basılıyken bağlantının kopması:** Telefonda hiçbir tuş basılı kalmamalı. Sunucu, akış bittiğinde (EOF/hata) cihazları kapatmadan önce boş raporlar gönderir. → Görev 6 testi `releasesAllOnStreamEnd`.
2. **Ağın yavaşlaması ya da takılması:** Hook geri çağrısı asla ağ yazmasını beklememeli. Windows ~1 saniyeyi aşan hook'u sessizce devre dışı bırakır, kullanıcı da kilitli kalır. → Görev 10 testi `HandleMouse_DoesNotBlock_WhenLinkIsStalled`.
3. **Çok hızlı mouse hareketi (|dx| > 127):** Mesafe kaybolmadan birden fazla HID raporuna bölünmeli. → Görev 5 testi `splitsLargeDeltasWithoutLoss`.
4. **Bağlantı ölüyken acil kısayol:** Gönderim hata verse bile `Ctrl+Alt+Home` PC moduna dönmeli. → Görev 10 testi `EmergencyHotkey_ReturnsToPc_WhenLinkThrows`.
5. **Ctrl basılıyken kenardan geçmek:** Ctrl PC'de basılıyken telefona geçilirse, bırakıldığında olay **PC'ye** gitmeli. Aksi halde Windows Ctrl'i basılı sanar. → Görev 10 testi `KeyUp_GoesWhereKeyDownWent`.

---

### Task 1: Geliştirme araçları (yönetici izni olmadan)

**Files:**
- Create: `scripts/setup-dev.ps1`
- Create: `scripts/env.ps1` (PATH, JAVA_HOME ve ANDROID_HOME'u oturuma yükler)

**Interfaces:**
- Produces: `%LOCALAPPDATA%\mbb-dev\` altında şunlar: `dotnet\` (.NET 10 SDK), `jdk17\`, `android-sdk\` (cmdline-tools, `platform-tools`, `platforms;android-36`, `build-tools;36.0.0`), `gradle\`. `. scripts/env.ps1` çalıştırıldıktan sonra `dotnet`, `java`, `adb` ve `gradle` PATH'te olur.

- [ ] **Step 1:** `setup-dev.ps1` dosyasını yaz. Windows PowerShell 5.1 ile uyumlu ve tekrar çalıştırılabilir (idempotent) olsun:
  - Zaten kurulu olanı atlasın.
  - .NET kurulumu: `dotnet-install.ps1 -Channel 10.0 -InstallDir $env:LOCALAPPDATA\mbb-dev\dotnet`.
  - JDK: Temurin 17 zip'ini indirip açsın.
  - Android: commandlinetools zip'ini `android-sdk\cmdline-tools\latest` altına açsın, `sdkmanager --licenses` (otomatik `y`) ve ardından yukarıdaki paketleri kursun.
  - Gradle: güncel stabil dağıtımın zip'ini açsın.
- [ ] **Step 2:** `env.ps1` dosyasını yaz. Sadece o anki oturumun PATH, JAVA_HOME ve ANDROID_HOME değerlerini ayarlasın, kalıcı ayarlara dokunmasın.
- [ ] **Step 3:** Doğrula. Çalıştır: `powershell -File scripts/setup-dev.ps1; . scripts/env.ps1; dotnet --version; java -version; adb version; gradle --version`. Beklenen: `10.x`, `17.x`, `Android Debug Bridge` ve bir Gradle sürümü yazmalı. Hata olmamalı.
- [ ] **Step 4:** Commit at: `chore: add no-admin dev toolchain setup scripts`.

### Task 2: Deneme 5 — Ofis ağı, adb ve gecikme (kullanıcı ve telefon gerekli)

**Files:**
- Create: `docs/spikes/2026-12-11-network.md`

**Interfaces:**
- Produces: Taşıma kararı: `wifi` | `hotspot` | `usb`. Görev 7 ve sonrası bu karara göre `adb connect` hedefini kullanır.

- [ ] **Step 1:** Telefonda kullanıcıyla birlikte şunları yap:
  - Ayarlar → Telefon hakkında → Yazılım bilgileri → "Yapım numarası"na 7 kez dokun.
  - Ayarlar → Güvenlik ve gizlilik → **Otomatik Engelleyici: Kapalı**.
  - Geliştirici seçenekleri → **Kablosuz hata ayıklama: Açık**.
- [ ] **Step 2:** Eşleştir: telefonda "Eşleştirme koduyla cihaz eşleştir" ekranını aç, sonra `adb pair <IP>:<pairPort> <kod>` çalıştır. Beklenen: `Successfully paired`.
- [ ] **Step 3:** Keşif ve bağlantı: `adb mdns services` (telefon `_adb-tls-connect` altında listelenmeli), ardından `adb connect <IP>:<port>` ve `adb devices` (durum `device` olmalı).
- [ ] **Step 4:** Gecikmeyi ölç: `ping -n 20 <telefonIP>` ve `Measure-Command { 1..20 | % { adb shell true } }`. Ortalama RTT, kayıp oranı ve süreyi spike dosyasına yaz.
- [ ] **Step 5:** Engel varsa yedek yollara geç:
  - mDNS sonucu boşsa, ping tutmuyorsa ya da bağlantı kurulamıyorsa: Windows "Mobil etkin nokta"yı aç, telefonu ona bağla ve Step 2–4'ü tekrarla.
  - O da olmazsa USB kabloyla `adb devices` dene.
- [ ] **Step 6:** Kararı (`wifi` | `hotspot` | `usb`) ve ölçümleri `docs/spikes/2026-12-11-network.md` dosyasına yaz.
- [ ] **Step 7:** Commit at: `docs: record network/adb spike results`.

### Task 3: Depo iskeleti + C# protokolü

**Files:**
- Create: `.gitignore` (bin, obj, .gradle, build, local.properties, .idea, *.user, .vs)
- Create: `LICENSE` (Apache-2.0)
- Create: `README.md` (bir paragraf + `scripts/setup-dev.ps1` kullanımı)
- Create: `pc/MouseBeyondBorders.sln`
- Create: `pc/src/Mbb.Core/Mbb.Core.csproj` (`net10.0`)
- Create: `pc/tests/Mbb.Core.Tests/Mbb.Core.Tests.csproj` (xUnit)
- Create: `pc/src/Mbb.Core/Protocol/Messages.cs`
- Create: `pc/src/Mbb.Core/Protocol/FrameWriter.cs`
- Create: `pc/src/Mbb.Core/Protocol/FrameReader.cs`
- Test: `pc/tests/Mbb.Core.Tests/Protocol/FrameTests.cs`

**Interfaces:**
- Produces (namespace `Mbb.Core.Protocol`):
  - `abstract record Message`
  - Alt türler (yukarıdaki tablodaki her satır için bir tane):
    - `MouseMove(short Dx, short Dy)`
    - `MouseButtons(byte Mask)`
    - `MouseWheel(sbyte Vertical, sbyte Horizontal)`
    - `KeyboardReport(byte Modifiers, byte[] Usages /*len 6*/)`
    - `ReleaseAll()`
    - `Wake()`
    - `Ping(uint Seq)`
    - `Pong(uint Seq)`
    - `ScreenInfo(ushort Width, ushort Height, byte Rotation)`
  - `static class FrameWriter { static byte[] Encode(Message m); }`
  - `sealed class FrameReader(Stream s) { Message? ReadNext(); }`: akış bitince `null` döner, bilinmeyen tipi atlar.

- [ ] **Step 1:** Testleri yaz (`FrameTests`):
  - `Encode_MouseMove` → `Encode(new MouseMove(-2, 300))` == `[0x00,0x05, 0x01, 0xFF,0xFE, 0x01,0x2C]`
  - `Encode_Keyboard` → `Encode(new KeyboardReport(0x02, [0x04,0,0,0,0,0]))` == `[0x00,0x08, 0x04, 0x02, 0x04,0,0,0,0,0]`
  - `Encode_ReleaseAll` → `[0x00,0x01, 0x05]`
  - `RoundTrip_AllTypes`: her mesaj tipi `Encode` → `ReadNext` ile eşit (`KeyboardReport` için dizi içeriği karşılaştırılır)
  - `ReadNext_SkipsUnknownType`: `[0x00,0x03, 0x7E, 0xAA,0xBB]` + `Pong(7)` çerçevesi → ilk `ReadNext` `Pong(7)` döner
  - `ReadNext_ReturnsNullAtEnd`: boş akışta `null` döner
- [ ] **Step 2:** Çalıştır: `dotnet test pc/MouseBeyondBorders.sln`. Beklenen: derleme hatası ya da FAIL.
- [ ] **Step 3:** `Messages.cs`, `FrameWriter.cs` ve `FrameReader.cs` dosyalarını yaz. Big-endian için `BinaryPrimitives` kullan.
- [ ] **Step 4:** Çalıştır: `dotnet test pc/MouseBeyondBorders.sln`. Beklenen: PASS.
- [ ] **Step 5:** Commit at: `feat(pc): scaffold solution and wire protocol`.

### Task 4: Android projesi + Kotlin protokol okuyucu

**Files:**
- Create: `android/settings.gradle.kts`
- Create: `android/build.gradle.kts`
- Create: `android/gradle/libs.versions.toml` (güncel stabil AGP ve Kotlin)
- Create: `android/app/build.gradle.kts`: `namespace` / `applicationId` = `io.github.rel4xi0n.mbb`, minSdk 30, compileSdk / targetSdk 36, `isMinifyEnabled = false`
- Create: Gradle wrapper (`gradle wrapper` ile)
- Create: `android/app/src/main/AndroidManifest.xml`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/MainActivity.kt` (tek satırlık "MBB" ekranı, Plan 2'de genişleyecek)
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/protocol/Message.kt`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/protocol/FrameReader.kt`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/protocol/FrameWriter.kt`
- Test: `android/app/src/test/java/io/github/rel4xi0n/mbb/server/protocol/FrameTest.kt`

**Interfaces:**
- Produces (paket `...server.protocol`):
  - `sealed interface Message`: C# tarafındakilerle aynı adlar ve alanlar. Tipler: `dx: Short`, `mask: Int`, `vertical: Int`, `modifiers: Int`, `usages: IntArray(6)`, `seq: Long` (u32), `width` / `height: Int`, `rotation: Int`.
  - `class FrameReader(input: InputStream) { fun readNext(): Message? }`
  - `object FrameWriter { fun encode(m: Message): ByteArray }`

- [ ] **Step 1:** Testleri yaz (`FrameTest`). Görev 3'teki baytların aynısıyla:
  - `decodesMouseMove`
  - `decodesKeyboard`
  - `skipsUnknownType`
  - `returnsNullAtEnd`
  - `encodesPongAndScreenInfo`: `ScreenInfo(1080, 2340, 0)` == `[0x00,0x06, 0x82, 0x04,0x38, 0x09,0x24, 0x00]`
- [ ] **Step 2:** Çalıştır: `cd android; ./gradlew :app:testDebugUnitTest`. Beklenen: FAIL.
- [ ] **Step 3:** Kodları yaz. `DataInputStream` / `DataOutputStream` big-endian çalıştığı için doğrudan kullanılabilir.
- [ ] **Step 4:** Çalıştır: `./gradlew :app:testDebugUnitTest`. Beklenen: PASS. Ayrıca `./gradlew :app:assembleDebug` derlenmeli.
- [ ] **Step 5:** Commit at: `feat(android): scaffold app and protocol reader`.

### Task 5: HID tanımlayıcıları ve rapor üretimi (Kotlin, saf mantık)

**Files:**
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/hid/HidDescriptors.kt`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/hid/MouseReports.kt`
- Test: `android/app/src/test/java/io/github/rel4xi0n/mbb/server/hid/MouseReportsTest.kt`

**Interfaces:**
- Produces:
  - `object HidDescriptors { val MOUSE: ByteArray; val KEYBOARD: ByteArray }`
    - **Mouse:** 5 düğme (Button page, 1..5), X/Y göreli 8 bit (−127..127), Wheel 8 bit, Consumer AC Pan (`0x0C`/`0x0238`) 8 bit. Rapor uzunluğu 5 bayt: `[buttons, x, y, wheel, pan]`. Report ID yok.
    - **Klavye:** Standart boot klavye. 8 bayt: `[mods, 0, k1..k6]`. LED çıkış raporu tanımlı.
  - `class MouseReports { var buttons: Int; fun move(dx: Int, dy: Int): List<ByteArray>; fun wheel(v: Int, h: Int): List<ByteArray>; fun buttons(mask: Int): ByteArray }`: Her rapor, o anki düğme durumunu taşır.
  - `fun keyboardReport(modifiers: Int, usages: IntArray): ByteArray`: 8 bayt.

- [ ] **Step 1:** Testleri yaz (`MouseReportsTest`):
  - `smallMoveIsOneReport`: `move(5, -3)` → tek rapor `[0, 5, -3, 0, 0]`
  - `splitsLargeDeltasWithoutLoss`: `move(300, -260)` → raporlardaki x toplamı 300, y toplamı −260; her bayt −127..127 aralığında
  - `reportsCarryButtonState`: `buttons(0b1)` sonrası `move(1,0)` → ilk bayt `1`
  - `wheelClamps`: `wheel(200, 0)` → raporlardaki wheel toplamı 200; her bayt ≤127
  - `keyboardReportLayout`: `keyboardReport(0x02, intArrayOf(0x04,0,0,0,0,0))` == `[0x02,0,0x04,0,0,0,0,0]`
  - `mouseDescriptorDeclares5ByteReport`: `MOUSE` tanımlayıcısındaki Input öğelerinin toplam bit sayısı 40 (testte tanımlayıcıyı basitçe ayrıştır)
- [ ] **Step 2:** Çalıştır: `./gradlew :app:testDebugUnitTest`. Beklenen: FAIL.
- [ ] **Step 3:** Kodu yaz.
- [ ] **Step 4:** Çalıştır: `./gradlew :app:testDebugUnitTest`. Beklenen: PASS.
- [ ] **Step 5:** Commit at: `feat(android): HID descriptors and report builders`.

### Task 6: UHID cihazları + Input Server

**Files:**
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/uhid/UhidDevice.kt`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/Dispatcher.kt`
- Create: `android/app/src/main/java/io/github/rel4xi0n/mbb/server/Server.kt`
- Create: `scripts/start-server.ps1` (APK'yı kur, sunucuyu başlat, forward aç)
- Test: `android/app/src/test/java/io/github/rel4xi0n/mbb/server/DispatcherTest.kt`

**Interfaces:**
- Consumes:
  - `FrameReader` ve `FrameWriter` (Görev 4)
  - `HidDescriptors`, `MouseReports` ve `keyboardReport` (Görev 5)
- Produces:
  - `interface HidSink { fun send(report: ByteArray); fun close() }`
  - `class UhidDevice(name: String, descriptor: ByteArray) : HidSink`
    - `/dev/uhid` dosyasını `android.system.Os.open` ile açar.
    - Oluştururken `UHID_CREATE2` (=11) gönderir. Yapı: `name[128]`, `phys[64]`, `uniq[64]`, `u16 rd_size`, `u16 bus` (=`BUS_USB` 0x03), `u32 vendor`, `u32 product`, `u32 version`, `u32 country`, `rd_data[4096]`. Tamamı little-endian ve paketli; başında `u32 type` alanı var.
    - `send`: `UHID_INPUT2` (=12) gönderir. Yapı: `u16 size` + `data[4096]`.
    - `close`: `UHID_DESTROY` (=1) gönderir.
    - Başvuru için scrcpy'deki `UhidManager.java` okunabilir.
  - `class Dispatcher(mouse: HidSink, keyboard: HidSink, wake: () -> Unit) { fun handle(m: Message); fun releaseAll() }`
  - `Server.main(args)`:
    - `LocalServerSocket("mbb")` açar ve tek istemciyi kabul eder.
    - Bağlanınca `ScreenInfo` gönderir (`DisplayManagerGlobal` ya da `wm size` eşdeğeri).
    - `Ping` gelince `Pong` döner.
    - Akış bitince `dispatcher.releaseAll()` çağırır, cihazları kapatır ve bir sonraki istemciyi bekler.
    - Cihaz adları: `"MBB Mouse"`, `"MBB Keyboard"`.

- [ ] **Step 1:** Testleri yaz (`DispatcherTest`, sahte `HidSink` ile):
  - `mouseMoveWritesReport`: `handle(MouseMove(5,-3))` → mouse sahte nesnesinde `[0,5,-3,0,0]`
  - `keyboardForwardsReport`: `handle(KeyboardReport(...))` → klavye sahte nesnesinde 8 bayt
  - `releaseAllSendsEmptyReports`: önce düğme ve tuş basılı → `handle(ReleaseAll)` → mouse için `[0,0,0,0,0]`, klavye için 8 sıfır
  - `releasesAllOnStreamEnd`: içinde basılı düğme olan bir akış `Server.serveOnce(input, ByteArrayOutputStream(), dispatcher)` ile tüketilir → son raporlar boş olmalı (bunun için `Server` içinde test edilebilir bir `serveOnce(input: InputStream, output: OutputStream, d: Dispatcher)` fonksiyonu ayır)
  - `wakeInvokesCallback`
- [ ] **Step 2:** Çalıştır: `./gradlew :app:testDebugUnitTest`. Beklenen: FAIL.
- [ ] **Step 3:** `UhidDevice`, `Dispatcher` ve `Server` sınıflarını yaz. `wake` işlemi: `KEYCODE_WAKEUP` gönderen `input keyevent 224` eşdeğeri. Shell yetkisiyle `InputManager.injectInputEvent` gizli API'si ya da `Runtime.exec("input keyevent 224")` kullanılabilir.
- [ ] **Step 4:** Çalıştır: `./gradlew :app:testDebugUnitTest`. Beklenen: PASS.
- [ ] **Step 5:** `start-server.ps1` dosyasını yaz:
  - `adb install -r app-debug.apk`
  - `$p = (adb shell pm path io.github.rel4xi0n.mbb) -replace 'package:',''`
  - Sunucuyu arka planda başlat: `adb shell "CLASSPATH=$p app_process / io.github.rel4xi0n.mbb.server.Server"`
  - `adb forward tcp:27184 localabstract:mbb`
- [ ] **Step 6:** Cihazda doğrula. Çalıştır: `scripts/start-server.ps1`, ardından `adb shell dumpsys input | Select-String "MBB"`. Beklenen: `MBB Mouse` ve `MBB Keyboard` listelenmeli.
- [ ] **Step 7:** Commit at: `feat(android): UHID devices and input server`.

### Task 7: PC tarafı bağlantı + uçtan uca deneme aracı (ilk kilometre taşı)

**Files:**
- Create: `pc/src/Mbb.Core/Adb/IProcessRunner.cs`
- Create: `pc/src/Mbb.Core/Adb/AdbClient.cs`
- Create: `pc/src/Mbb.Core/Link/IPhoneLink.cs`
- Create: `pc/src/Mbb.Core/Link/PhoneLink.cs`
- Create: `pc/src/Mbb.Probe/Mbb.Probe.csproj` (console, `net10.0`)
- Create: `pc/src/Mbb.Probe/Program.cs`
- Test: `pc/tests/Mbb.Core.Tests/Adb/AdbClientTests.cs`
- Test: `pc/tests/Mbb.Core.Tests/Link/PhoneLinkTests.cs`

**Interfaces:**
- Consumes: `FrameWriter`, `FrameReader` ve `Message` türleri (Görev 3)
- Produces:
  - `interface IProcessRunner { Task<(int Exit, string Out)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct); Process Start(string exe, IReadOnlyList<string> args); }`
  - `sealed class AdbClient(string adbPath, IProcessRunner runner)`:
    - `Task ConnectAsync(string hostPort)`
    - `Task InstallAsync(string apkPath)`
    - `Task<string> GetApkPathAsync(string package)`
    - `Process StartServer(string apkPath)`
    - `Task ForwardAsync(int localPort, string abstractName)`
  - `interface IPhoneLink { void Send(Message m); event Action<Message> Received; event Action Disconnected; bool IsConnected { get; } }`
  - `sealed class PhoneLink : IPhoneLink, IDisposable`: `Connect(int port)`.
    - `Send` asla bloklamaz: mesajı sınırsız bir `Channel<Message>` içine yazar, gönderimi ayrı bir thread yapar.
    - Ardışık `MouseMove` mesajları gönderimden önce toplanarak birleştirilir.
    - Okuma ayrı bir thread'de yapılır.
    - Her saniye `Ping` gönderir. 3 saniye `Pong` gelmezse `Disconnected` olayı tetiklenir.

- [ ] **Step 1:** Testleri yaz:
  - `AdbClientTests.StartServer_BuildsAppProcessCommand`: sahte runner'a giden argümanlar `["shell", "CLASSPATH=/data/app/x/base.apk app_process / io.github.rel4xi0n.mbb.server.Server"]` olmalı
  - `AdbClientTests.GetApkPath_StripsPrefix`: çıktı `"package:/data/app/x/base.apk\r\n"` → `"/data/app/x/base.apk"`
  - `PhoneLinkTests.Send_CoalescesMouseMoves`: yerel `TcpListener` karşısında, gönderici duraklatılmışken `MouseMove(1,1)` ×3 gönderilir → karşı tarafa tek `MouseMove(3,3)` ulaşır
  - `PhoneLinkTests.Disconnected_FiresWhenPongsStop`: karşı taraf `Pong` göndermez → 3–4 saniye içinde `Disconnected` tetiklenir
- [ ] **Step 2:** Çalıştır: `dotnet test pc/MouseBeyondBorders.sln`. Beklenen: FAIL.
- [ ] **Step 3:** `AdbClient` ve `PhoneLink` sınıflarını yaz.
- [ ] **Step 4:** Çalıştır: `dotnet test pc/MouseBeyondBorders.sln`. Beklenen: PASS.
- [ ] **Step 5:** `Mbb.Probe` uygulamasını yaz: `mbb-probe <host:port>`.
  1. Bağlan, kur, sunucuyu başlat, forward aç.
  2. `Wake` gönder.
  3. İmleci 200 px'lik bir kare çizecek şekilde hareket ettir.
  4. Sol tıkla.
  5. Klavye raporlarıyla `ığüşöç` yaz (Türkçe Q usage'ları: ı=`0x0C` (i tuşu), ğ=`0x2F`, ü=`0x30`, ş=`0x33`, ö=`0x36`, ç=`0x37`).
  6. `ReleaseAll` gönder.
- [ ] **Step 6:** Telefonda doğrula (kullanıcıyla). Telefonda bir not uygulaması açık olsun. Çalıştır: `dotnet run --project pc/src/Mbb.Probe -- <host:port>`. Beklenen:
  - Telefonda Android imleci görünür ve kare çizer.
  - Tıklama not alanına odaklanır.
  - Metin `ığüşöç` olarak çıkar.
  - Metin farklı çıkarsa bu, klavye düzeninin Türkçe Q olmadığını gösterir ve Görev 8'in konusudur. Not al.
- [ ] **Step 7:** Commit at: `feat(pc): adb client, phone link and end-to-end probe`.

### Task 8: Denemeler 1 ve 4 — Telefon imlecinin konumu ve Türkçe Q (atılacak kod)

**Files:**
- Create: `docs/spikes/2026-12-11-pointer-and-layout.md`
- Deneme kodu `spike/pointer` dalında kalır, `main`'e alınmaz.

**Interfaces:**
- Produces:
  - Tasarım §7.3 için seçim: `uhid+server-reported` | `injected+overlay` | `uhid+pc-estimate`
  - Klavye düzeni için yöntem: `auto` (shell ile atanabiliyor) | `guided` (kullanıcı bir kez seçecek)

- [ ] **Step 1:** **Aday 1.** Sunucu içinde, gerçek UHID imlecinin konumunu okumanın yollarını dene ve her birinin A54'te sonuç verip vermediğini yaz:
  - `InputManager` / `IInputManager` gizli API'leri (ör. `getCursorPosition` ya da benzeri, Android 15–16'da bulunanlar)
  - `dumpsys input` çıktısındaki pointer konumu
- [ ] **Step 2:** **Aday 3.** Aday 1 olmazsa: `InputManager.injectInputEvent` ile `SOURCE_MOUSE` + `ACTION_HOVER_MOVE` kullanarak mutlak koordinat gönder. Android imleç gösteriyor mu, kontrol et. Göstermiyorsa overlay imleç gerekir. Gecikmeyi gözle değerlendir.
- [ ] **Step 3:** **Aday 2** (tahmin) sadece ilk ikisi başarısız olursa denenir. AOSP'nin imleç hızlandırma eğrisini uygulayıp 10 saniyelik serbest hareket sonundaki sapmayı ölç.
- [ ] **Step 4:** **Klavye düzeni.** Önce `adb shell dumpsys input` ile `MBB Keyboard` cihazının düzenine bak. Ardından gizli `InputManager.setKeyboardLayoutForInputDevice` ya da Android 14+ API eşdeğeriyle Türkçe Q atamayı dene. Olmazsa One UI'de elle yolu belgele: Ayarlar → Genel yönetim → Fiziksel klavye.
- [ ] **Step 5:** Sonuçları ve seçimleri spike dosyasına yaz.
- [ ] **Step 6:** Commit at: `docs: record pointer/keyboard-layout spike results`.

### Task 9: Tarama kodu → HID eşlemesi ve klavye durumu (C#)

**Files:**
- Create: `pc/src/Mbb.Core/Input/ScanCodeMap.cs`
- Create: `pc/src/Mbb.Core/Input/KeyboardState.cs`
- Test: `pc/tests/Mbb.Core.Tests/Input/ScanCodeMapTests.cs`
- Test: `pc/tests/Mbb.Core.Tests/Input/KeyboardStateTests.cs`

**Interfaces:**
- Produces:
  - `readonly record struct ScanCode(ushort Code, bool Extended)`
  - `static class ScanCodeMap { static bool TryGetUsage(ScanCode sc, out byte usage, out byte modifierBit); }`: Normal tuşlarda `modifierBit=0`, değiştirici tuşlarda `usage=0`.
  - `sealed class KeyboardState { bool Apply(ScanCode sc, bool down); KeyboardReport ToReport(); void Clear(); }`: `Apply`, rapor değiştiyse `true` döner. Altı tuştan fazlası basılıysa yedinci tuş yok sayılır.

- [ ] **Step 1:** Testleri yaz:
  - `ScanCodeMapTests`, `[Theory]` ile `(code, ext) → (usage, mod)`:
    - `(0x1E,false)→(0x04,0)` A
    - `(0x17,false)→(0x0C,0)` I / ı
    - `(0x1A,false)→(0x2F,0)` ğ
    - `(0x27,false)→(0x33,0)` ş
    - `(0x56,false)→(0x64,0)` `<>`
    - `(0x48,true)→(0x52,0)` Yukarı
    - `(0x47,true)→(0x4A,0)` Home
    - `(0x1D,false)→(0,0x01)` Sol Ctrl
    - `(0x38,true)→(0,0x40)` AltGr
    - `(0x5B,true)→(0,0x08)` Sol Win
    - `(0x3B,false)→(0x3A,0)` F1
  - `KeyboardStateTests`:
    - `PressA_ThenShift_ReportHasBoth`: modifiers `0x02`, usages `[0x04,0,...]`
    - `ReleaseAll_GivesEmptyReport`
    - `SeventhKeyIgnored`
    - `RepeatDownNotAChange`: aynı tuş için ikinci `down` → `Apply` `false` döner (Windows'un otomatik tekrarı; tekrarı Android kendisi üretir)
- [ ] **Step 2:** Çalıştır: `dotnet test`. Beklenen: FAIL.
- [ ] **Step 3:** Kodu yaz. Tablo, USB HID Usage Tables §10 ve Microsoft'un "Keyboard scan code specification" belgesindeki set-1 → usage tablosundan alınır. Bütün tam klavye tuşlarını (numpad dahil) kapsamalı.
- [ ] **Step 4:** Çalıştır: `dotnet test`. Beklenen: PASS.
- [ ] **Step 5:** Commit at: `feat(pc): scan code to HID mapping and keyboard state`.

### Task 10: InputRouter — mod mantığı (C#, saf)

**Files:**
- Create: `pc/src/Mbb.Core/Input/EdgeZone.cs`
- Create: `pc/src/Mbb.Core/Input/InputRouter.cs`
- Test: `pc/tests/Mbb.Core.Tests/Input/InputRouterTests.cs`

**Interfaces:**
- Consumes:
  - `IPhoneLink` (Görev 7)
  - `KeyboardState` ve `ScanCode` (Görev 9)
  - `Message` türleri (Görev 3)
- Produces:
  - `readonly record struct EdgeZone(int Left, int Right, int BottomY)`: Varsayılan, birincil monitörün alt kenarının ortadaki üçte biri. `bool Hits(int x, int y)`: `y >= BottomY-1 && Left <= x && x <= Right`.
  - `enum RouterMode { Pc, Phone }`
  - `sealed class InputRouter(IPhoneLink link, EdgeZone zone)`. Bütün metotlar hook thread'inden çağrılır ve **asla bloklamaz**. `bool` dönüşü "olayı yut" anlamına gelir.
    - `RouterMode Mode`
    - `event Action<RouterMode> ModeChanged`
    - `bool HandleMouseMove(int x, int y, int dx, int dy)`
    - `bool HandleButton(int buttonBit, bool down)`
    - `bool HandleWheel(int delta, bool horizontal)`
    - `bool HandleKey(ScanCode sc, bool down)`
    - `void ForcePc()`
  - **Kurallar:**
    - **Pc modu:** `zone.Hits` ve `dy > 0` ise `Phone` moduna geç ve `Wake` gönder. Bağlı değilse geçme.
    - **Phone modu:** Her olay yutulur ve mesaja çevrilir.
    - **Tekerlek:** `delta` 120'nin katlarına göre gönderilir, kalan biriktirilir.
    - **Acil kısayol:** `Ctrl+Alt+Home` (Home = `(0x47, true)`) her modda PC'ye döner ve `ReleaseAll` gönderir. Gönderim hata verse bile mod değişir.
    - **Tuş yönlendirme:** Bir tuşun `up` olayı, `down`'ının gittiği yere gider (PC ya da telefon). Telefona geçerken PC'de basılı olan tuşların `up` olayları PC'ye bırakılır.
    - **Bağlantı kopması:** `link.Disconnected` olunca `ForcePc()` çağrılır.

- [ ] **Step 1:** Testleri yaz (sahte `IPhoneLink` ile; sahte nesne gönderilenleri kaydeder, istenirse hata verir ya da bloklar):
  - `EntersPhone_WhenHittingZoneMovingDown`: Mode = Phone, `Wake` gönderilmiş
  - `DoesNotEnter_WhenDisconnected`
  - `PhoneMode_SwallowsAndForwardsMove`: `HandleMouseMove` `true` döner, `MouseMove(dx,dy)` gönderilmiş
  - `Wheel_AccumulatesToNotches`: 60 + 60 → tek `MouseWheel(1,0)`; −120 → `MouseWheel(-1,0)`
  - `EmergencyHotkey_ReturnsToPc_WhenLinkThrows`: `Send` hata verirken Ctrl, Alt, Home (`down`) → Mode = Pc
  - `EmergencyHotkey_SendsReleaseAll`
  - `KeyUp_GoesWhereKeyDownWent`: PC modunda Ctrl `down` → telefona geç → Ctrl `up` → `false` döner (PC'ye geçer) ve telefona `KeyboardReport` gönderilmez
  - `Disconnected_ForcesPc`
  - `HandleMouse_DoesNotBlock_WhenLinkIsStalled`: sahte `Send` 5 saniye bloklarken `HandleMouseMove` 50 ms içinde döner. Bunun için `InputRouter`, `Send` çağrılarını kendi kuyruğu üzerinden yapar; `IPhoneLink.Send` doğrudan çağrılmaz.
- [ ] **Step 2:** Çalıştır: `dotnet test`. Beklenen: FAIL.
- [ ] **Step 3:** Kodu yaz.
- [ ] **Step 4:** Çalıştır: `dotnet test`. Beklenen: PASS.
- [ ] **Step 5:** Commit at: `feat(pc): input router with edge entry, hotkey and key routing`.

### Task 11: Hook katmanı + tepsi uygulaması (ikinci kilometre taşı) + Deneme 2

**Files:**
- Create: `pc/src/Mbb.Tray/Mbb.Tray.csproj` (`net10.0-windows`, `UseWPF`, `UseWindowsForms`)
- Create: `pc/src/Mbb.Tray/App.xaml`
- Create: `pc/src/Mbb.Tray/App.xaml.cs`
- Create: `pc/src/Mbb.Tray/Hooks/LowLevelHooks.cs`
- Create: `pc/src/Mbb.Tray/Hooks/CursorHider.cs`
- Create: `pc/src/Mbb.Tray/TrayIcon.cs`
- Create: `pc/src/Mbb.Tray/appsettings.json` (adb yolu, telefon `host:port`)
- Create: `docs/spikes/2026-12-11-raw-input.md`

**Interfaces:**
- Consumes:
  - `InputRouter`, `EdgeZone` ve `ScanCode` (Görev 9–10)
  - `AdbClient` ve `PhoneLink` (Görev 7)
- Produces: Çalışan tepsi uygulaması.
  - `LowLevelHooks`: Ayrı bir thread'de mesaj döngüsü çalıştırır, `WH_MOUSE_LL` ve `WH_KEYBOARD_LL` hook'larını kurar ve router'a iletir.
    - **Phone modunda:** İmleç birincil monitörün merkezine kilitlenir. `dx`/`dy`, `MSLLHOOKSTRUCT.pt` ile kilit noktası arasındaki farktır. Olay yutulduğu için imleç yerinde kalır.
    - `LLMHF_INJECTED` / `LLKHF_INJECTED` bayraklı olaylar yok sayılır (kendi `SetCursorPos` çağrılarımız).
  - `CursorHider`:
    - Phone moduna girerken `SetSystemCursor` ile boş imleç atar.
    - Çıkışta, uygulama açılışında (önceki çökmeye karşı) ve `ProcessExit` / işlenmeyen hata durumunda `SystemParametersInfo(SPI_SETCURSORS)` ile imleçleri geri yükler.
  - `TrayIcon`:
    - Durum gösterir: Bağlı / Bağlanıyor / Bağlantı yok.
    - Menü: "PC'ye dön", "Çıkış".

- [ ] **Step 1:** Uygulamayı yaz. Açılışta `AdbClient` ile bağlanır, kurar, sunucuyu başlatır ve forward açar. Ardından `PhoneLink.Connect(27184)` çağrılır, router oluşturulur ve hook'lar kurulur.
- [ ] **Step 2:** Derle. Çalıştır: `dotnet build pc/MouseBeyondBorders.sln`. Beklenen: 0 hata.
- [ ] **Step 3:** Kullanıcıyla elle doğrula. Kontrol listesi:
  - İmleci alt kenarın ortasından aşağı it → telefonda imleç belirir, PC imleci kaybolur.
  - Telefonda gezin, tıkla, kaydır.
  - Bir uygulamada `ığüşöç İ @` yaz (`@` = AltGr+Q).
  - `Ctrl+Alt+Home` → PC'ye dön, PC imleci geri gelir.
  - Telefonda tuş basılıyken Wi-Fi'yi kapat → 3 saniye içinde PC'ye dön; telefonda takılı tuş kalmamalı.
  - Görev yöneticisinden uygulamayı öldür → bir sonraki açılışta PC imleci normal olmalı.
- [ ] **Step 4:** **Deneme 2.** Phone modunda olaylar hook'ta yutulurken `RegisterRawInputDevices(RIDEV_INPUTSINK)` ile `WM_INPUT` deltaları gelmeye devam ediyor mu, test et. Ayrıca hook ile Raw Input deltalarının his farkını (ivmelendirme) kullanıcıyla değerlendir. Sonucu ve hangi kaynağın kalacağını spike dosyasına yaz. Raw Input daha iyiyse `LowLevelHooks` deltayı oradan alacak şekilde güncellenir.
- [ ] **Step 5:** Commit at: `feat(pc): tray app with low-level hooks — first usable build`.

---

## Sonraki planlar (deneme sonuçlarına göre yazılacak)

- **Plan 2 — Geri dönüş ve yerleşim:**
  - Görev 8'in seçimine göre telefon imleci konumu
  - Üst kenardan PC'ye dönüş
  - Ayarlar penceresinde yerleşim düzenleyici
  - Dikey/yatay dönüşte `ScreenInfo` güncellemesi
- **Plan 3 — Pano:** Metin, iki yönde (tasarım §7.4).
- **Plan 4 — Eşleştirme ve kalıcılık:**
  - QR eşleştirme
  - mDNS keşfi + son IP + port tarama yedeği
  - Otomatik yeniden bağlanma
  - Companion App'in `WRITE_SECURE_SETTINGS` ile açılışta kablosuz hata ayıklamayı tekrar açması (Deneme 3)
  - Samsung Otomatik Engelleyici ve pil yönetimi yönlendirmeleri
  - Klavye düzeni sihirbazı (Görev 8 sonucu `guided` ise)
- **Plan 5 — Paketleme:**
  - `adb.exe`'nin uygulamayla birlikte gelmesi
  - Windows ile başlatma
  - "Yönetici olarak çalıştır" seçeneği
  - Etkin nokta / USB taşıma seçimi (Görev 2 sonucuna göre öne çekilebilir)
