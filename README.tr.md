<p align="center"><img src="docs/icon-512.png" width="128" alt="Bridge icon"></p>

# Bridge

[English](README.md) · **Türkçe**

Bridge kendi Windows bilgisayarlarını birbirine bağlar: diğer bilgisayarın ekranını görüp kullanırsın, sesini duyarsın,
oyun kolunla onda oynarsın, dosya gönderirsin ve kopyala-yapıştır iki bilgisayarda ortak olur. Evde kendi ağın
üzerinden, ev dışında Tailscale üzerinden çalışır. Bilinen açık kaynak araçların (Sunshine, Moonlight, Tailscale,
ViGEmBus) sade bir yüzüdür ve onları senin yerine kurar.

Bridge, **Köprü 3.5**'in yeni adıdır ve hâlâ Köprü kullanan bilgisayarlara bağlanabilir (bkz. [Köprü ile uyumluluk](#köprü-ile-uyumluluk)).

<p>
  <img src="docs/main-tr.png" width="360" alt="Ana pencere">
  <img src="docs/settings-tr.png" width="300" alt="Ayarlar">
  <img src="docs/notifications-tr.png" width="300" alt="Bildirimler">
</p>

## Özellikler

- **Tek tıkla bağlan**: tam ekran ya da boyutu değiştirilebilen pencerede.
- **Görüntü profilleri**: otomatik (ekranının çözünürlüğü, 60 FPS), yüksek kalite, yüksek FPS (monitörünün tam Hz'i),
  net 30 FPS ve zayıf internet için 1080p. İnternet üzerinden önce hız ölçülür; yayın koparsa aynı hızla
  kendiliğinden yeniden bağlanır. 10 dakika içinde yine koparsa bir süre
  yavaşlar, hat düzelince tam hıza döner.
- **Ses** sadece sende ya da iki bilgisayarda da. Karşıda sanal hoparlör (Steam Streaming Speakers, VB-CABLE) varsa
  kendiliğinden o kullanılır.
- **Oyun kolu**: oturduğun bilgisayara takılı Xbox / PlayStation kolu karşıda çalışır.
- **Yayın sırasında mini panel** (Ctrl+Shift+X): pencere / tam ekran, mouse, istatistik, dosya gönder / al, görüntü
  kalitesi, karşı bilgisayarın ekranını seçme, ses, Alt+Tab / Windows tuşu davranışı, bağlantıyı kesme.
- **Dosyalar**: dosya ya da klasörü bilgisayar kartının üstüne sürükle veya panelden gönder. Karşıda İndirilenler
  klasörüne düşer (Tailscale'in kendi şifreli dosya gönderimiyle).
- **Ortak kopyala-yapıştır**: bir bilgisayarda kopyaladığın yazıyı diğerinde yapıştır.
- **Kendi bildirimleri** (sağ altta, klavye odağını asla almaz): bağlantı kesildi / koptu, bu bilgisayardaki uzak
  oturum bitti, dosya geldi (Aç / Klasörde göster) ve küçücük bir "pano eşitlendi" bildirimi. Yayının üstünde hiçbir
  şey açılmaz: önemli olanlar yayın penceresinden çıkınca gösterilir. Tam ekran bir uygulama ya da sunum açıkken
  yalnız önemli olanlar görünür. Windows'un "Animasyonları göster" ayarına uyar, Ayarlar'dan kapatılabilir.
- **Yayını nasıl açtığını hatırlar:** pencere ya da tam ekran, pencerenin boyutu ve yeri; Ctrl+Alt+Shift+X, panel ya da
  Ayarlar'dan değiştirmen fark etmez, sonraki bağlantı aynı şekilde açılır.
- Yayın için **kendi kısayolların**, şifre kilidi, saatin yanında simge ve "Windows açılınca başlat".
- **İngilizce ve Türkçe**: ilk açılışta Windows'un diline göre seçilir, Ayarlar'dan değiştirilebilir.

## Sistem gereksinimleri

- Windows 10 (1803 veya üstü) ya da Windows 11, 64 bit
- .NET Framework 4.7.2 veya üstü (Windows 10 1803+ ve Windows 11'de zaten var)
- **Bağlanılan** bilgisayar uykuya geçmemeli ve ona bir monitör (ya da sahte monitör fişi) takılı olmalı.
- Bridge'in kendi kullandığı bellek (ölçüldü, nota bakın): **boşta yaklaşık 45 MB, en çok yaklaşık 61 MB**
  (bütün pencereler açılıp kapanır ve bütün bildirimler tekrar tekrar gösterilirken). Yayın sırasında görüntüyle sende Moonlight, karşıda Sunshine
  uğraşır; onlar kendi belleklerini kullanır (Sunshine boşta yaklaşık 35-65 MB).

> Not: Bridge'in değerleri yerleşik test modunda örnek verilerle ölçüldü; aynı kodun dil dosyaları olmayan hâli
> Köprü 3.5 günlük kullanımda boşta yaklaşık 50 MB kullanıyordu.

## Kurulum

1. [Releases](../../releases) sayfasından `Bridge-<version>-Setup.exe`'yi indirip çalıştır. Sadece senin kullanıcın için
   (yönetici izni istemeden) `%LOCALAPPDATA%\Programs\Creaps\Bridge` klasörüne kurulur, Başlat menüsüne ve masaüstüne
   kısayol koyar (Türkçe ya da İngilizce Creaps Installer). Köprü açıksa kurulum bunu söyler; Bridge'i açmadan önce
   Köprü'yü kapat.
2. Uygulama imzalı olmadığı için Windows SmartScreen "Windows bilgisayarınızı korudu" diyebilir.
   **Ek bilgi → Yine de çalıştır**'a tıkla.
3. Bridge'i aç, bu bilgisayar için bir şifre belirle ve **Kur ve başla**'ya bas. Windows bir kez izin ister
   ("izin verilsin mi?"): **Evet** de. Aşağıdaki parçalar arka planda kurulur.

### Bridge neleri kurar, nereden gelir

Bridge bu programları kendi içinde taşımaz. İlk kurulumda (ya da **Ayarlar → Onar**'a basınca) eksik olanı önce
**winget** (Windows Paket Yöneticisi) ile, olmazsa projenin resmî indirmesinden kurar:

| Parça | Ne işe yarar | Nereden |
|---|---|---|
| **Sunshine** | Yayın sunucusu: başka bilgisayarlar buna bağlanır | winget `LizardByte.Sunshine`, olmazsa LizardByte/Sunshine'ın son GitHub sürümü |
| **Moonlight** | Karşı bilgisayarı gösteren uygulama | winget `MoonlightGameStreamingProject.Moonlight`, olmazsa moonlight-stream/moonlight-qt'nin son GitHub sürümü |
| **ViGEmBus** | Sanal oyun kolu sürücüsü, kolun karşıda çalışsın diye | winget `ViGEm.ViGEmBus`, olmazsa GitHub'dan ViGEmBus 1.22.0 |
| **Tailscale** *(isteğe bağlı)* | Ev dışından erişim ve dosya gönderme | Sadece ana sayfadaki uyarıda **Kur**'a basınca: winget `tailscale.tailscale`, olmazsa pkgs.tailscale.com |

Kurulum ayrıca Sunshine'ın kullanıcı adını ve şifresini (Bridge şifren) ayarlar, Sunshine'ın kendi tepsi simgesini
kapatır ve **sadece senin Tailscale cihazlarının** (100.64.0.0/10) TCP 47970 portuna ulaşmasına izin veren tek bir
güvenlik duvarı kuralı ("Kopru Pano") ekler. Bridge bu portu kopyala-yapıştır, dosya isteği, ekran seçme ve hız ölçümü
için kullanır.

### İki bilgisayarı kurmak

1. Bridge'i **iki bilgisayara da** kur ve ikisinde de ilk kurulumu bitir (her birinin kendi şifresi olur).
2. Başında oturduğun bilgisayarda **Bilgisayar ekle**'ye bas. Aynı ağdaki bilgisayarlar listede görünür; birini seç,
   **o bilgisayarın** Bridge şifresini yaz ve **Ekle**'ye bas. Moonlight eşleştirmesi kendiliğinden yapılır.
   <br><img src="docs/add-tr.png" width="300" alt="Bilgisayar ekle">
3. **Bağlan**'a bas. Ters yönde de bağlanmak için diğer bilgisayarda da bunu ekle.
4. Ev dışından erişim ve dosya göndermek için: iki bilgisayarda da Bridge'in ana sayfasındaki Tailscale uyarısında **Kur**'a bas ve
   Tailscale'e **aynı hesapla** giriş yap. Diğer bilgisayar 100.x.x.x adresiyle görünür. Dosya göndermek için
   Tailscale yönetim sayfasında "Send Files" açık olmalı.

Yayın sırasında kısayollar (Ayarlar → Kısayolları değiştir'den değiştirilebilir):

| | |
|---|---|
| Ctrl+Shift+X | Mini panel |
| Ctrl+Alt+Shift+X | Tam ekran / pencere |
| Ctrl+Alt+Shift+Q | Bağlantıdan çık |
| Ctrl+Alt+Shift+Z | Mouse'u bırak / yakala |

Ctrl+Alt+Shift kısayolları Moonlight'ın kendi kısayollarıdır; Bridge onları ikinci kez işlemez, her basış işini tam bir
kez yapar. **Alt+Tab ve Windows tuşu** tam ekranda karşı bilgisayara gider, pencerede bu bilgisayarda kalır
(Ayarlar → "Alt+Tab ve Windows tuşu nereye gitsin"; diğer seçenekler "her zaman karşıya" ve "her zaman bende").
Mouse bırakılmışken her zaman bu bilgisayarda kalır.

## Mac'te Bridge

Mac sürümü **Mac'ten Windows bilgisayarına** bağlanır: bilgisayarı pencerede ya da tam ekranda görür ve kullanırsın; ses, oyun kolu, dosyalar
ve ortak pano da çalışır. **Mac'te Moonlight**, **Windows bilgisayarında Bridge** gerekir. Tersi olmaz: bu sürümle bir Mac'*e* bağlanılamaz.

- Sürüm sayfasından `Bridge-<sürüm>-Mac-arm64.dmg` (Apple Silicon: M1 ve sonrası) ya da `Bridge-<sürüm>-Mac-x64.dmg` (Intel) dosyasını indir,
  aç ve Bridge'i Uygulamalar'a sürükle. macOS 14 veya sonrası gerekir.
- Bridge'in henüz ücretli Apple sertifikası yok, bu yüzden macOS ilk açılışta durdurur: **Bitti**'yi seç, sonra
  **Sistem Ayarları → Gizlilik ve Güvenlik → Yine de Aç**. macOS güncellemeden sonra yeniden sorabilir.
- Windows bilgisayarına Bridge'i kur ve kurulumunu bitir ([Kurulum](#kurulum) bölümüne bak).
- Mac'e [Moonlight](https://github.com/moonlight-stream/moonlight-qt/releases/latest)'ı indir, Uygulamalar'a sürükle ve bir kez aç. Eksikse
  Bridge söyler, ama kendisi hiçbir şey kurmaz.
- [Tailscale](https://tailscale.com/download/mac) isteğe bağlı: ev dışından erişim, dosya gönderme ve ortak pano için iki bilgisayarda da aynı
  hesapla kullan.
- **Bilgisayar ekle…**'ye bas, Windows bilgisayarını seç, onun Bridge şifresini yaz, sonra **Bağlan**'a bas. macOS yerel ağındaki aygıtları
  sorarsa Bridge'e izin ver.
- Windows'tan farkı: Moonlight'ın kendi kısayolları (⌃⌥⇧ + harf) değiştirilemez, yalnızca mini panelinki (⌃⇧X) değişir; ⌘Tab ve diğer sistem
  kısayolları birlikte gider; görüntü penceresinin yeri ve boyutu hatırlanmaz.
- Ayarlar ve kayıt dosyası: `~/Library/Application Support/Creaps/Bridge`; şifrenin tuzlanmış özeti anahtar zincirindedir. Mac sürümü `Mac/`
  klasöründe (Avalonia, .NET 10); `Mac/package.sh` onu Mac'te paketler.

## Köprü ile uyumluluk

Bridge, Köprü 3.5'in yeni adlı, İngilizce/Türkçe ve kurulum dosyalı hâlidir. İki bilgisayarın birbiriyle konuşma şekli
hiç değişmedi, yani **Bridge, Köprü 3.5 çalışan bir bilgisayara bağlanabilir, tersi de olur**: Sunshine kullanıcısı
`kopru`, eşleştirme yöntemi, Sunshine'ın portları ve Bridge'in kendi 47970 portu Köprü'dekiyle aynı.

- **Bir bilgisayarda ikisinden yalnız biri.** İkisi de aynı Sunshine hizmetini, güvenlik duvarı kuralını ve portu
  kullanır. Köprü açıksa Bridge bunu söyler ve Köprü kapatılana kadar bekler; Köprü'yü kendisi asla kapatmaz.
  Kurulum dosyası da uyarır.
- **Ayarların gelir.** Bridge ilk açılışta Köprü'nün ayar klasörünü (`%LOCALAPPDATA%\Kopru`: şifre, bilgisayar listesi)
  kendi klasörüne kopyalar. Köprü'nün klasörü olduğu gibi kalır.
- Bir bilgisayarı Bridge'e geçirince Köprü'yü kendin kaldır: Köprü'de "Windows açılınca başlat"ı kullandıysan önce
  orada kapat (Bridge kendi başlangıç kaydını kullanır, Köprü'nünkine dokunmaz), sonra klasörünü sil.

## Ayarlar nerede

- Ayarlar ve kayıt dosyası: `%LOCALAPPDATA%\Creaps\Bridge` (`config.json`, `bridge.log`). Şifre yalnızca tuzlanmış
  özet (PBKDF2-SHA256) olarak saklanır.
- "Windows açılınca başlat", `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` altına `Creaps.Bridge` değerini ekler.
- Gelen dosyalar İndirilenler klasörüne düşer.

**Güncellemeler:** kurulu Bridge günde bir kez kadar GitHub'da yeni sürüm var mı diye bakar (Ayarlar →
"Güncellemeleri kendiliğinden denetle", varsayılan açık; "Güncellemeleri denetle" hemen bakar). GitHub'a yalnızca en son
sürümün hangisi olduğunu sorar, başka hiçbir şey gönderilmez. Yeni sürüm, yenilikleriyle ve **Güncelle / Sonra / Bu
sürümü atla** düğmeleriyle bir bildirim olarak gelir, yayının üstünde asla açılmaz. "Güncelle"ye basınca Creaps
Installer indirir, doğrular ve kurar; Bridge ayarlarınla yeniden açılır.

**Kaldırma** (Windows Ayarlar → Uygulamalar → Bridge) Bridge'i kapatır, başlangıç kaydını ve kısayolları siler, ayar
klasörünü yalnızca "Ayarlarımı ve verilerimi de sil" işaretlenirse siler. Sunshine, Moonlight, Tailscale, ViGEmBus ve güvenlik duvarı kuralı kurulu
kalır, çünkü Köprü ya da başka uygulamalar kullanıyor olabilir; gerekmiyorsa Windows Ayarlar → Uygulamalar'dan (kuralı da
Windows Defender Güvenlik Duvarı'ndan) kaldırabilirsin.

## Ağ ve gizlilik

Bridge kendine ait hiçbir sunucuya veri göndermez. Küçük portu (TCP 47970) yalnızca bilgisayarın Tailscale adresinde
dinler ve yalnızca Tailscale cihazlarını kabul eder. İndirmeler winget, GitHub ve Tailscale'in resmî sitesinden ve
yalnızca kurulum ya da onarım sırasında yapılır. Güncelleme denetimi GitHub'ın API'sine en son sürümü sorar (yalnızca
`User-Agent` ve `Accept` başlığıyla: kimlik yok, telemetri yok); Ayarlar'dan kapatabilirsin.

## Kaynaktan derleme

Ek bir şey gerekmez: Bridge, .NET Framework 4.8 için C# 5 ile yazıldı ve Windows'la gelen `csc.exe` ile derlenir.

- **`Build.cmd`** (çift tıkla): `App\Bridge.exe`'yi derler. Bridge açıkken bile çalışır (çalışan exe
  `Bridge.old.exe` yapılır, sonraki açılışta silinir). Ayrıntılar `build.log`'a yazılır.
- **`Package.cmd`**: test kodu olmadan derler ve Creaps Installer'ın `creaps-pack.exe`'si ile
  `Dist\Bridge-<version>-Setup.exe`'yi (ve `.sha256` dosyasını) üretir (`..\CreapsInstaller\Dist\` içinde ya da `CREAPS_PACK`
  değişkeniyle bulunur).

- **Mac:** .NET 10 SDK kurulu bir Mac'te `Mac/package.sh`, Apple Silicon ve Intel için `.dmg` ve `.zip` yapar. Bilgisayarların konuşma şekli
  ([docs/PROTOCOL.md](docs/PROTOCOL.md)), hızlar, ayarlar ve metinler Windows'takiyle aynı dosyalardır.

Klasörler: `src\` kod (`UpdateCheck.cs` ortak Creaps güncelleme denetimi), `Localization\Strings.en.txt` /
`Strings.tr.txt` metinler (exe'ye gömülür), `Installer\manifest.json` kurulum tanımı, `docs\` ekran görüntüleri.

## Üçüncü taraf yazılımlar

Bridge bunların hiçbirini içermez ve değiştirmez; istek üzerine resmî kurulum dosyalarını indirir. Her birinin kendi
lisansı vardır: [Sunshine](https://github.com/LizardByte/Sunshine) (GPL-3.0),
[Moonlight](https://github.com/moonlight-stream/moonlight-qt) (GPL-3.0),
[Tailscale](https://github.com/tailscale/tailscale) (BSD-3-Clause),
[ViGEmBus](https://github.com/nefarius/ViGEmBus) (BSD-3-Clause).

Mac sürümünde .NET çalışma ortamı, Avalonia, SkiaSharp ve HarfBuzzSharp (MIT lisansı) ile Inter yazı tipi (SIL Open Font License 1.1) bulunur;
metinleri [Mac/THIRD-PARTY.txt](Mac/THIRD-PARTY.txt), [Mac/Inter-OFL.txt](Mac/Inter-OFL.txt) dosyalarında ve uygulamanın içindedir. Mac sürümü
Moonlight'ı ve Tailscale'i indirmez, yalnızca resmî sayfalarını açar.

## Lisans

© 2026 Onur AVCI (Creaps). Tüm hakları saklıdır; bkz. [LICENSE](LICENSE). Herhangi bir bölümünü kullanmak istersen
lütfen önce bir "issue" açarak izin iste.
