<p align="center"><img src="docs/icon-512.png" width="128" alt="Bridge icon"></p>

# Bridge

**English** · [Türkçe](#türkçe)

Bridge connects your own Windows computers to each other: you see and use the other computer's screen, hear its sound,
play with your gamepad on it, send files and share copy-paste between them. At home it works over your own network;
away from home it works through Tailscale. It is a simple front end for well-known open-source tools
(Sunshine, Moonlight, Tailscale, ViGEmBus) and sets them up for you.

Bridge is the new name of **Kopru 3.5** and can connect to computers that still run Kopru (see [Kopru compatibility](#kopru-compatibility)).

<p>
  <img src="docs/main-en.png" width="360" alt="Main window">
  <img src="docs/settings-en.png" width="300" alt="Settings">
</p>
<p>
  <img src="docs/panel-en.png" width="420" alt="Panel during a stream">
  <img src="docs/stats-en.png" width="200" alt="Stream info">
  <img src="docs/notifications-en.png" width="300" alt="Notifications">
  <img src="docs/menus-en.png" width="360" alt="Menus">
</p>

## Features

- **Connect with one click** to your other computers, full screen or in a resizable window.
- **Picture profiles**: automatic (your screen's resolution, 60 FPS), high quality, high FPS (your monitor's full Hz),
  sharp 30 FPS, and a 1080p profile for weak internet. Over the internet the speed is measured first, and if a stream
  breaks off it reconnects by itself at a lower speed.
- **Sound** only on your side or on both computers. A virtual speaker (Steam Streaming Speakers or VB-CABLE) is used
  automatically when the other computer has one.
- **Gamepad**: an Xbox / PlayStation controller plugged into the computer you sit at works on the other one.
- **Mini panel during a stream** (Ctrl+Shift+X): window / full screen, mouse, statistics, send / receive files,
  picture quality, choose the other computer's screen, sound, Alt+Tab / Windows key behaviour, disconnect.
- **Files**: drag files or folders onto a computer card, or use the panel. They arrive in the other computer's
  Downloads folder (through Tailscale's own encrypted file sending).
- **Shared copy-paste**: copy text on one computer, paste it on the other.
- **Its own notifications** (bottom-right, never take the keyboard focus): disconnected / connection lost, a remote
  session on this computer ended, files received (Open / Show in folder), and a tiny "clipboard synced" pill. Nothing
  pops up over a stream: important ones wait until you leave the stream window. While a fullscreen app or a
  presentation runs, only important ones show. They follow Windows' "Show animations" setting and can be turned off
  in Settings.
- **Remembers how you stream:** window or full screen, and the window's size and place, whether you switched with
  Ctrl+Alt+Shift+X, the panel or Settings; the next connection opens the same way.
- **Your own shortcuts** for the stream, a password lock, a tray icon and "start with Windows".
- **English and Turkish**, chosen from Windows' language at first start, changeable in Settings.

## System requirements

- Windows 10 (version 1803 or newer) or Windows 11, 64-bit
- .NET Framework 4.7.2 or newer (already part of Windows 10 1803+ and Windows 11)
- The computer you connect **to** must stay awake and have a monitor connected (or a dummy plug).
- Memory used by Bridge itself (measured, see note): **about 45 MB idle, about 61 MB at most** while opening and
  closing every window and showing every notification over and over. During a stream the picture is handled by Moonlight on your side and by Sunshine on
  the other side; those use their own memory (Sunshine idles at roughly 35-65 MB).

> Note: Bridge's figures were measured in its built-in test mode with sample data; Kopru 3.5, which has the same code
> without the language files, used about 50 MB idle in daily use.

## Installation

1. Download `Bridge-<version>-Setup.exe` from the [Releases](../../releases) page and run it. It installs for your user only
   (no administrator rights) to `%LOCALAPPDATA%\Programs\Creaps\Bridge` and adds Start menu and desktop shortcuts
   (the Creaps Installer, in English or Turkish). If Kopru is running, the installer says so; close Kopru before you
   start Bridge.
2. Windows SmartScreen may say "Windows protected your PC", because the app isn't code-signed. Click **More info →
   Run anyway**.
3. Start Bridge, choose a password for this computer and press **Install and start**. Windows asks once for permission
   ("Do you want to allow…?"): say **Yes**. The parts below are then installed in the background.

### What Bridge installs (and where it comes from)

Bridge does not ship these programs. On first setup (or when you press **Settings → Repair**) it installs what is
missing, first with **winget** (Windows Package Manager), and if that fails from the project's official download:

| Part | What it does | Installed from |
|---|---|---|
| **Sunshine** | Streaming server: lets other computers connect to this one | winget `LizardByte.Sunshine`, else the latest GitHub release of LizardByte/Sunshine |
| **Moonlight** | The app that shows the other computer | winget `MoonlightGameStreamingProject.Moonlight`, else the latest GitHub release of moonlight-stream/moonlight-qt |
| **ViGEmBus** | Virtual gamepad driver, so your controller works on the other computer | winget `ViGEm.ViGEmBus`, else ViGEmBus 1.22.0 from GitHub |
| **Tailscale** *(optional)* | Access from outside home and file sending | Only when you press **Settings → Access from outside home**: winget `tailscale.tailscale`, else pkgs.tailscale.com |

Setup also sets Sunshine's user name and password (your Bridge password), turns off Sunshine's own tray icon, and adds
one firewall rule ("Kopru Pano") that lets **only your own Tailscale devices** (100.64.0.0/10) reach TCP port 47970,
which Bridge uses for copy-paste, file requests, screen choice and the speed test.

### Setting up two computers

1. Install Bridge on **both** computers and finish the first setup on each (each gets its own password).
2. On the computer you sit at, press **Add computer**. Computers on the same network show up in the list; pick one, type
   **that computer's** Bridge password and press **Add**. Pairing with Moonlight happens automatically.
   <br><img src="docs/add-en.png" width="300" alt="Add computer">
3. Press **Connect**. To connect the other way too, add this computer on the other one as well.
4. For access from outside home and for sending files: on both computers press **Settings → Access from outside home**
   and sign in to Tailscale with the **same account**. The other computer then shows up with a 100.x.x.x address.
   File sending needs "Send Files" turned on in the Tailscale admin console.

Shortcuts during a stream (changeable in Settings → Change shortcuts):

| | |
|---|---|
| Ctrl+Shift+X | Mini panel |
| Ctrl+Alt+Shift+X | Full screen / window |
| Ctrl+Alt+Shift+Q | Disconnect |
| Ctrl+Alt+Shift+Z | Release / capture the mouse |

The Ctrl+Alt+Shift shortcuts are Moonlight's own; Bridge never handles them a second time, so each press does its
action exactly once. **Alt+Tab and the Windows key** go to the other computer in full screen and stay on this computer
in a window (Settings → "Alt+Tab and the Windows key go"; "always there" and "always here" are the other choices).
While the mouse is released they always stay on this computer.

## Kopru compatibility

Bridge is Kopru 3.5 under a new name, with English/Turkish and an installer. Everything the two computers say to each
other is unchanged, so **Bridge can connect to a computer running Kopru 3.5 and the other way round**:
the Sunshine user `kopru`, the pairing method, Sunshine's ports and Bridge's own port 47970 are the same as in Kopru.

- **Only one of them per computer.** Both use the same Sunshine service, firewall rule and port. If Kopru is running,
  Bridge says so and waits until you close Kopru; it never closes Kopru itself. The installer warns as well.
- **Your settings come along.** On its first start Bridge copies Kopru's settings folder (`%LOCALAPPDATA%\Kopru`:
  password, computer list) to its own folder. The Kopru folder is left as it is.
- After you switch a computer to Bridge, remove Kopru yourself: delete its folder and, if you used "start with Windows"
  in Kopru, turn it off there first (Bridge uses its own startup entry and doesn't touch Kopru's).

## Where settings are kept

- Settings and log: `%LOCALAPPDATA%\Creaps\Bridge` (`config.json`, `bridge.log`). The password is stored only as a salted
  hash (PBKDF2-SHA256).
- "Start with Windows" adds the value `Creaps.Bridge` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- Received files go to your Downloads folder.

**Updates:** an installed Bridge checks GitHub for a new version about once a day (Settings → "Check for updates
automatically", on by default; "Check for updates" checks right away). It only asks GitHub which version is the latest,
nothing else is sent. A new version shows as a notification with what's new and **Update / Later / Skip this
version**, never over a stream; "Update" lets the Creaps Installer download, verify and install it, then Bridge starts
again with your settings.

**Uninstalling** (Windows Settings → Apps → Bridge) closes Bridge, removes its startup entry and shortcuts, and deletes
the settings folder only if you tick "Also delete my settings and data". Sunshine, Moonlight, Tailscale, ViGEmBus and the firewall rule stay installed,
because Kopru or other apps may use them; remove them from Windows Settings → Apps (and the "Kopru Pano" rule from
Windows Defender Firewall) if you no longer need them.

## Network and privacy

Bridge sends nothing to any server of its own. Its small port (TCP 47970) listens only on the computer's Tailscale
address and accepts only Tailscale devices. Downloads come from winget, GitHub and Tailscale's official site, and only
during setup or repair. The update check asks GitHub's API for the latest release (with only a `User-Agent` and an
`Accept` header: no ID, no telemetry); you can turn it off in Settings.

## Building from source

Nothing extra is needed: Bridge is C# 5 for .NET Framework 4.8 and is compiled with the `csc.exe` that comes with Windows.

- **`Build.cmd`** (double-click): builds `App\Bridge.exe`. It works even while Bridge is running (the running exe
  is renamed to `Bridge.old.exe` and removed on the next start). Output goes to `build.log`.
- **`Package.cmd`**: builds without test code and makes `Dist\Bridge-<version>-Setup.exe` (and its `.sha256`) with the
  Creaps Installer's `creaps-pack.exe` (found at `..\CreapsInstaller\Dist\` or through the `CREAPS_PACK` variable).

Layout: `src\` code (`UpdateCheck.cs` is the shared Creaps update check), `Localization\Strings.en.txt` /
`Strings.tr.txt` texts (embedded in the exe), `Installer\manifest.json` the installer description, `docs\` screenshots.

## Third-party software

Bridge doesn't include or modify any of these; it downloads the official installers on request. Each has its own license:
[Sunshine](https://github.com/LizardByte/Sunshine) (GPL-3.0),
[Moonlight](https://github.com/moonlight-stream/moonlight-qt) (GPL-3.0),
[Tailscale](https://github.com/tailscale/tailscale) (BSD-3-Clause),
[ViGEmBus](https://github.com/nefarius/ViGEmBus) (BSD-3-Clause).

## License

© 2026 Onur AVCI (Creaps). All rights reserved; see [LICENSE](LICENSE). If you'd like to use any part of it, please
ask first by opening an issue.

---

# Türkçe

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
  net 30 FPS ve zayıf internet için 1080p. İnternet üzerinden önce hız ölçülür; yayın koparsa daha düşük hızla
  kendiliğinden yeniden bağlanır.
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
| **Tailscale** *(isteğe bağlı)* | Ev dışından erişim ve dosya gönderme | Sadece **Ayarlar → Ev dışından erişim**'e basınca: winget `tailscale.tailscale`, olmazsa pkgs.tailscale.com |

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
4. Ev dışından erişim ve dosya göndermek için: iki bilgisayarda da **Ayarlar → Ev dışından erişim**'e bas ve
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

Klasörler: `src\` kod (`UpdateCheck.cs` ortak Creaps güncelleme denetimi), `Localization\Strings.en.txt` /
`Strings.tr.txt` metinler (exe'ye gömülür), `Installer\manifest.json` kurulum tanımı, `docs\` ekran görüntüleri.

## Üçüncü taraf yazılımlar

Bridge bunların hiçbirini içermez ve değiştirmez; istek üzerine resmî kurulum dosyalarını indirir. Her birinin kendi
lisansı vardır: [Sunshine](https://github.com/LizardByte/Sunshine) (GPL-3.0),
[Moonlight](https://github.com/moonlight-stream/moonlight-qt) (GPL-3.0),
[Tailscale](https://github.com/tailscale/tailscale) (BSD-3-Clause),
[ViGEmBus](https://github.com/nefarius/ViGEmBus) (BSD-3-Clause).

## Lisans

© 2026 Onur AVCI (Creaps). Tüm hakları saklıdır; bkz. [LICENSE](LICENSE). Herhangi bir bölümünü kullanmak istersen
lütfen önce bir "issue" açarak izin iste.
