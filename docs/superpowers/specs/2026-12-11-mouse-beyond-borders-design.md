# Mouse Beyond Borders — Tasarım

**Tarih:** 2026-12-11
**Durum:** Onaylandı (2026-12-11)

## 1. Amaç ve neden

Mouse Without Borders (MWB) aynı klavye ve mouse ile birden fazla Windows PC'yi yönetmeyi sağlıyor: imleç ekranın kenarından çıkınca öbür PC'ye geçiyor. Kullanıcı bunu **Android telefonu** için de istiyor. Telefon monitörün hemen altında duruyor; telefona uzanmadan, PC'nin klavye ve mouse'uyla onu kullanmak istiyor.

- İmleç monitörün telefona bakan kenarından çıkınca kontrol telefona geçmeli. Klavye ve mouse telefonu yönetmeli, geri gelince PC'ye dönmeli.
- Telefon ekranı PC'ye **yansıtılmaz**. Kullanıcı telefonun kendi ekranına bakar.
- Bağlantı MWB'deki gibi **Wi-Fi** üzerinden çalışır. Kablo gerekmez.

## 2. Hedefler

Kullanıcının açık isteği: **yazı yazmak da gezinmek de en iyi şekilde çalışmalı**, aralarında öncelik yok.

1. **Gezinme:** Telefonda Android'in kendi (gerçek) imleci görünür. Hareket akıcıdır. Sol tık, sağ tık (= geri), orta tık, tekerlekle kaydırma (dikey ve mümkünse yatay), sürükle-bırak ve hover çalışır.
2. **Yazı:** Türkçe Q düzeni tam çalışır (ı, ğ, ü, ş, ö, ç, İ, @ için AltGr+Q vb.). Tuşu basılı tutunca tekrar etmesi, kısayollar ve gezinme tuşları çalışır. Windows tuşu telefonda Home/Meta olarak davranır. Fiziksel klavye bağlıyken ekran klavyesi açılmaz.
3. **Pano:** Metin kopyala-yapıştır iki yönde de otomatik senkronlanır (PC → telefon, telefon → PC).
4. **Geçiş hissi:** Kenardan geçiş MWB kadar doğal olmalı. Telefonun ekranı kapalıysa geçişte uyanır. Kilitliyse PIN klavyeyle girilebilir.
5. **Kesintisiz kullanım:** İlk kurulumdan sonra telefon yeniden başlasa da, Wi-Fi kopup gelse de, PC uyuyup uyansa da bağlantı **kendiliğinden** geri gelir. Kullanıcı ayar menülerine tekrar girmek zorunda kalmaz.
6. **Kolay ilk kurulum:** Telefon ağda otomatik bulunur. IP adresi ya da port yazmak gerekmez.

## 3. Kapsam dışı (v1)

- iPhone (donanım dongle'ı gerektirdiği için ileriye bırakıldı)
- Aynı anda birden fazla telefon
- Dosya / resim aktarımı, sürükle-bırakla dosya taşıma (pano v1'de sadece metin)
- Telefon ekranını PC'de gösterme (mirroring)
- Telefondan PC'yi kontrol etme (ters yön)
- Windows dışı PC'ler (macOS, Linux)
- Mouse Without Borders ile aynı anda çalışma (kullanıcı MWB kullanmıyor)
- Play Store'da yayınlama

## 4. Başarısızlık sayılacak durumlar (anti-hedefler)

Teknik olarak çalışsa bile aşağıdakiler projeyi başarısız yapar:

- **Gecikme:** Telefona uzanmaktan daha zahmetli hissettiren bir gecikme ya da takılma.
- **Takılı kalan girdi:** Telefonda bir tuşun basılı kalması ya da PC'nin mouse'u geri alamaması. Kullanıcı hiçbir koşulda klavye ve mouse'unu kaybetmemeli.
- **Sürekli yeniden kurulum:** Her yeniden başlatmadan sonra Geliştirici seçeneklerine girmek gerekmesi.
- **Root zorunluluğu.**
- **Güvenlik açığı:** Ağdaki herhangi birinin telefona girdi gönderebilmesi.

## 5. Kısıtlar

- Telefon: **Android 11+** (kablosuz hata ayıklama bu sürümle geldi).
- **Hedef cihaz: Samsung Galaxy A54 5G, güncel One UI.** Önce bu cihazda kusursuz çalışmalı. Samsung'a özgü durumlar:
  - **Otomatik Engelleyici (Auto Blocker):** One UI 6+ ile geldi. Açıkken adb komutlarını ve dışarıdan uygulama kurulumunu engelleyebiliyor. Kurulum sihirbazı bunu kontrol edip kapattırır.
  - **Pil yönetimi:** Samsung arka plandaki uygulamaları agresif şekilde uyutuyor. Companion App "Uyuyan uygulamalar" listesinden çıkarılmalı ve pil optimizasyonundan muaf tutulmalı. Sihirbaz bunu da yönlendirir.
- Diğer Android markaları v1'de garanti edilmez, ama tasarım onları dışlayacak şekilde yapılmaz.
- PC: Windows 10/11. Klavye ve mouse bu PC'ye fiziksel olarak takılı. Mouse Without Borders kullanılmıyor.
- PC ile telefon aynı yerel ağda.
- Root yok.
- Kurulumda bir kez yapılacak işler kabul edilebilir: Geliştirici seçeneklerini açmak ve eşleştirme yapmak.

## 6. Yaklaşımlar

| | Yaklaşım | Artı | Eksi |
|---|---|---|---|
| **A** ✅ | **ADB (kablosuz hata ayıklama) üzerinden telefona yetkili bir yardımcı süreç gönderip çalıştırmak** (scrcpy'nin yöntemi) | Gerçek HID mouse/klavye taklidi → Android'in kendi imleci, gerçek klavye düzeni. Shell yetkisiyle arka planda pano erişimi. Root gerekmez. | Kurulumda geliştirici seçenekleri gerekir. Kablosuz hata ayıklama yeniden başlatmada kapanır (çözümü §7.5'te). |
| B | Sadece telefon uygulaması: Erişilebilirlik servisi + özel klavye (IME) | Geliştirici seçenekleri gerekmez | Sahte imleç, kaba sürükleme ve kaydırma, hover yok. Yazı için Gboard yerine bizim klavyemiz seçilmeli. Arka planda pano okunamaz. |
| C | PC'yi Bluetooth HID cihazı gibi göstermek | Telefona hiçbir şey kurulmaz | Windows kendi başına Bluetooth HID cihazı gibi davranamaz, ek donanım gerekir. Wi-Fi şartını da karşılamaz. |

**Seçilen: A.** B, "her iki iş için de en iyisi" hedefini karşılamıyor. C ek donanım istiyor ve Wi-Fi değil. Kullanıcı A'yı onayladı.

## 7. Tasarım

### 7.1 Bileşenler

```
┌──────────────── Windows PC ────────────────┐        ┌──────────────── Android ────────────────┐
│  MBB Tray App (C# / .NET 10, WPF)          │        │  MBB Companion App (Kotlin)             │
│   • Input capture (LL hooks + Raw Input)   │        │   • Kurulum ekranı, durum bildirimi     │
│   • Kenar/yerleşim motoru                  │  Wi-Fi │   • Açılışta kablosuz hata ayıklamayı   │
│   • Pano izleyici                          │◄──────►│     tekrar açar (WRITE_SECURE_SETTINGS) │
│   • Bağlantı yöneticisi (adb.exe)          │  ADB   │                                         │
│   • Ayarlar penceresi (yerleşim, eşleştir) │ tünel  │  MBB Input Server (app_process, shell)  │
└────────────────────────────────────────────┘        │   • UHID sanal mouse + klavye           │
                                                      │   • Pano okuma/yazma                    │
                                                      │   • Ekran boyutu/dönüş bildirimi        │
                                                      └─────────────────────────────────────────┘
```

- **Tray App:** PC'de görev çubuğu tepsisinde çalışır. Windows açılışında otomatik başlar.
- **Companion App:** Telefona bir kez kurulur (PC kurulum sırasında adb ile kendisi yükler). Kurulum yönergelerini, bağlantı durumunu ve "yeniden başlatmada ayarı tekrar aç" görevini üstlenir.
- **Input Server:** Companion APK'nın içinde paketlenir. PC, adb üzerinden `app_process` ile **shell kullanıcısı** olarak başlatır. Shell kullanıcısı normal uygulamalarda olmayan yetkilere sahip: UHID cihazı oluşturma, girdi enjeksiyonu, arka planda pano erişimi. Projenin temeli bu yetkiler.

### 7.2 PC'de girdinin yakalanması ve kenar geçişi

- **Yerleşim:** Ayarlar penceresinde, Windows'un "Ekran düzeni" ekranına benzer şekilde, monitörlerin yanına telefonu temsil eden bir dikdörtgen yerleştirilir. Varsayılan konum: birincil monitörün alt kenarının ortası. Dikdörtgen sürüklenerek taşınabilir. Telefonun ekran oranı ve dönüşü (dikey/yatay) Input Server'dan gelen bilgiyle otomatik güncellenir.
- **Geçiş (PC → telefon):** İmleç, monitör kenarının telefona komşu olan parçasına çarptığında "telefon modu"na geçilir:
  - PC imleci o noktada kilitlenir ve gizlenir.
  - Mouse ve klavye olayları Windows'a iletilmez (low-level hook'ta yutulur) ve telefona gönderilir.
  - Mouse hareketi için ivmelendirmesiz ham deltalar kullanılır (Raw Input). Gerekirse hook'tan alınan pozisyon farkı ile imleci merkeze geri çekme yöntemi kullanılır; hangisinin işe yaradığı §9'daki spike ile belirlenecek.
- **Dönüş (telefon → PC):** Telefondaki imleç, telefon ekranının monitöre bakan kenarına çarpınca PC'ye dönülür. İmleç PC'de karşılık gelen konuma bırakılır.
- **Acil çıkış:** Bir kısayol (varsayılan **Ctrl+Alt+Home**, ayarlanabilir) her durumda kontrolü PC'ye geri verir. Ayrıca bağlantı koparsa telefon modundan otomatik çıkılır.
- **Takılı tuş önleme:** Her mod değişiminde ve bağlantı kopuşunda, basılı tüm tuş ve düğmeler için "bırakıldı" olayı gönderilir. Bu hem telefon hem PC tarafında yapılır.
- **Klavye eşleme:** Windows tarama kodları (scan code) → USB HID usage kodlarına çevrilir. Karakter değil, **fiziksel tuş** gönderilir. Harfe telefondaki fiziksel klavye düzeni karar verir. Bu sayede Türkçe karakterler, AltGr ve kısayollar doğal çalışır.
- **Yönetici izni isteyen pencereler:** Yönetici olarak çalışan bir pencere ya da UAC onay kutusu öndeyken Windows, normal yetkili bir programın girdiyi yakalamasını kısıtlar. v1'de bu bilinen bir sınırdır. Ayarlarda "yönetici olarak çalıştır" seçeneği bulunur. *(Benim kararım.)*

### 7.3 Telefonda girdinin üretilmesi

- Input Server, `/dev/uhid` üzerinden iki sanal HID cihazı oluşturur:
  - bir **mouse** (göreli hareket, 5 düğme, dikey ve yatay tekerlek)
  - bir **klavye**
- Android bunları USB'den takılmış gerçek cihazlar gibi görür: kendi imlecini gösterir, kendi ivmelendirmesini ve klavye düzenini uygular.
- **Klavye düzeni:** Sanal klavye için Türkçe Q düzeni seçilmelidir. Önce shell yetkisiyle otomatik seçilmeye çalışılır. Olmazsa Companion App, kullanıcıyı ilgili ayar ekranına götürüp tek seferlik yönlendirir.
- **Ekranı uyandırma:** Telefon moduna geçişte ekran kapalıysa `KEYCODE_WAKEUP` gönderilir.
- **Telefondaki imlecin konumu:** Geri dönüşü ve kenar algılamayı (§7.2) doğru yapabilmek için PC'nin telefon imlecinin nerede olduğunu bilmesi gerekiyor. Bu, projenin **en büyük teknik riski**. Aday çözümler (§9'daki spike ile seçilecek):
  1. **UHID göreli mouse + konum takibi:** Input Server, imlecin konumunu telefonda okur (gizli API'ler ya da girdi akışını dinleme yoluyla) ve PC'ye bildirir.
  2. **UHID göreli mouse + PC'de tahmin:** PC, Android'in imleç hızı ve ivmelendirme formülünü taklit ederek konumu kendisi hesaplar. Sapma riski var.
  3. **Mutlak koordinatlı enjeksiyon + overlay imleç:** PC konumu kendisi tutar ve `injectInputEvent` (SOURCE_MOUSE, hover dahil) ile mutlak koordinat gönderir. İmleci Companion App, dokunulamaz bir overlay olarak çizer. Konum her zaman kesin bilinir, ama imleç Android'in kendi imleci olmaz.
  
  Tercih sırası 1 → 3 → 2. Gerçek imleç hedefi (§2.1) 1'i öne çıkarıyor.

### 7.4 Pano

- **PC tarafı:** `AddClipboardFormatListener` ile pano değişikliği izlenir. Metin değişince telefona gönderilir.
- **Telefon tarafı:** Input Server, shell yetkisiyle `ClipboardManager` dinleyicisi kurar. Değişince PC'ye gönderir. PC'den gelen metni de telefon panosuna yazar.
- **Döngü önleme:** Karşı taraftan gelen içerik tekrar geri gönderilmez (içerik hash'i ve kaynak etiketi ile).
- v1 sadece düz metin taşır (bkz. §3).

### 7.5 Bağlantı, eşleştirme ve kalıcılık

- **adb:** PC uygulaması Google'ın `adb.exe`'sini (platform-tools) kendi içinde taşır. Kullanıcının ayrıca bir şey kurması gerekmez.
- **İlk eşleştirme:** Ayarlar penceresi bir **QR kod** gösterir. Kullanıcı telefonda Geliştirici seçenekleri → Kablosuz hata ayıklama → "QR kodla cihaz eşleştir" ile bu kodu tarar. Android Studio'nun kullandığı mDNS tabanlı QR eşleştirme akışının aynısı. 6 haneli kodla eşleştirme yedek yol olarak kalır.
- **Keşif:** Telefon, mDNS (`_adb-tls-connect._tcp`) ile otomatik bulunur. Kablosuz hata ayıklamanın portu her açılışta değiştiği için bu şart.
  - mDNS sonuç vermezse önce son bilinen IP denenir, ardından o IP'de port taranır. Kullanıcı hiçbir durumda adres yazmaz. *(Benim kararım.)*
- **Kurulum:** İlk bağlantıda PC şunları yapar:
  1. Companion APK'yı yükler (`adb install`).
  2. Ona `WRITE_SECURE_SETTINGS` iznini verir (`pm grant`).
  3. Input Server'ı başlatır.
- **Yeniden başlatma sonrası:** Telefon yeniden başladıktan sonra kullanıcının telefonun kilidini bir kez elle açması kabul edilir. Kilit açılmadan önce bu servisleri başlatmak Android'de pratik değil. *(Benim kararım.)* Kilit açıldıktan sonra Companion App `BOOT_COMPLETED` alınca (ve daha önce izin verilmiş Wi-Fi ağına bağlanınca) `adb_wifi_enabled` ayarını 1 yapar. Böylece kablosuz hata ayıklama kullanıcı müdahalesi olmadan tekrar açılır. PC mDNS ile telefonu yeniden bulup Input Server'ı yeniden başlatır.
- **Kopma ve yeniden bağlanma:** Bağlantı koparsa PC telefon modundan çıkar (§7.2) ve artan aralıklarla yeniden bağlanmayı dener. Durum tepsi ikonunda görünür: bağlı / aranıyor / kurulum gerekli.
- **Taşıma katmanı:** PC ile Input Server arasındaki veri, adb'nin şifreli bağlantısının içinden bir tünelle (`adb forward` → `localabstract` soket) taşınır. Böylece Input Server ağa hiçbir port açmaz. Sadece eşleştirilmiş PC ona ulaşabilir (§4 güvenlik).
- **Protokol:** Küçük, ikili (binary) mesajlar kullanılır: mouse delta/düğme/tekerlek, tuş basma/bırakma, pano metni, ekran bilgisi, ping. Mesaj sınırları uzunluk önekiyle (length-prefixed) belirlenir.

### 7.6 Kullanıcı arayüzü

- **Tepsi ikonu:** Durumu gösterir (bağlı / aranıyor / kurulum gerekli). Menüde şunlar bulunur: Ayarlar, Telefona geç / PC'ye dön, Duraklat, Çıkış.
- **Ayarlar penceresi:**
  - eşleştirme (QR)
  - yerleşim düzenleyici (§7.2)
  - acil çıkış kısayolu
  - pano senkronu aç/kapat
  - Windows ile başlat
- **Companion App:**
  - kurulum sihirbazı (Geliştirici seçeneklerini açma, kablosuz hata ayıklama, eşleştirme adımları)
  - bağlantı durumu
  - klavye düzeni yönlendirmesi

## 8. Teknik kararlar (benim kararım; kullanıcı itiraz etmedi)

- **PC:** C# / .NET 10 (LTS), WPF. Gerekçe: MWB de C# ile yazılmış, Win32 hook'ları ve tepsi uygulaması için olgun bir ekosistem.
- **Telefon:** Kotlin. minSdk 30 (Android 11). Input Server aynı APK'nın içinde, `app_process` ile çalışır.
- **Önceki çalışmalar:** scrcpy (Apache-2.0) UHID, pano ve `app_process` sunucusu konularında birebir örnek. Gerekirse kodundan atıfla yararlanılır.
- **Lisans:** Apache-2.0 (scrcpy ile uyumlu).
- **Depo yapısı:**
  - `pc/` (.NET çözümü)
  - `android/` (Gradle projesi)
  - `docs/`

## 9. Riskler ve önce yapılacak keşif denemeleri (spike)

Plan, bu belirsizlikleri en başta küçük, atılacak denemelerle çözmeli:

1. **Telefon imlecinin konumu** (§7.3): Üç adaydan hangisi gerçek imleçle doğru kenar algılaması sağlıyor?
2. **Girdi yakalama:** Low-level hook olayları yutarken Raw Input deltaları gelmeye devam ediyor mu?
3. **Kablosuz hata ayıklamayı otomatik açma:** `adb_wifi_enabled` yazmak Galaxy A54 / One UI'da gerçekten işe yarıyor mu? Otomatik Engelleyici ya da Samsung'un pil yönetimi araya giriyor mu?
4. **Klavye düzenini otomatik seçme:** Shell yetkisiyle UHID klavyeye Türkçe Q düzeni atanabiliyor mu?
5. **Gecikme ve ağ:** Wi-Fi + adb tüneli üzerinden mouse hareketi akıcı hissettiriyor mu? Hedef: telefonda gözle fark edilir gecikme olmaması (eklenen gecikme ~15 ms altında). Deneme **kullanıcının gerçek ağında** yapılmalı. Ağ cihazların birbirini görmesini engelliyorsa (kurumsal ağlarda yaygın: AP izolasyonu, mDNS engeli) bu ilk günde ortaya çıkmalı.

## 10. Açık kalanlar

- **Kullanıcıdan cevap gelmeyenler (varsayım):**
  - **Kullanım ortamı:** Kullanıcı şu an **ofiste, kurumsal ağda**. Ağ sorun çıkarabilir (AP izolasyonu, mDNS engeli). Ayrıca şirket bilgisayarındaki güvenlik yazılımı `adb.exe`'yi ya da global hook'ları engelleyebilir. §9 deneme 5 bu yüzden **ilk** yapılacak iş. Ofis ağı engellerse yedek yollar sırasıyla:
    1. **Windows Mobil Etkin Nokta:** PC kendi Wi-Fi ağını açar, telefon ona bağlanır. Ofis ağından bağımsız, hâlâ kablosuz. PC'de Wi-Fi adaptörü gerekir.
    2. **USB kablo (adb over USB):** Son çare. Protokol ve Input Server aynı kalır, sadece taşıma değişir.
    
    Bağlantı yöneticisi baştan "taşıma katmanı değiştirilebilir" şekilde yazılır: Wi-Fi (mDNS), etkin nokta ve USB aynı arayüzün arkasında durur.
  - **Kim kullanacak:** Kullanıcı yanıtlamadı. v1 önce kullanıcının kendi PC'si ve A54'ü için yapılır. Kod sadece bu cihaza bağımlı yazılmaz, ama farklı markalarda test, kurulum programı, imzalama ve otomatik güncelleme v1'e dahil değildir.
- **Yapana bırakılanlar:**
  - protokolün ayrıntılı formatı
  - yeniden bağlanma aralıkları
  - ayarlar penceresinin görsel tasarımı
  - scan code → HID tablosunun kaynağı
  - spike sonuçlarına göre §7.3'teki seçim
