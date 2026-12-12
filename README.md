# Steam Kart İdle

> ### 📥 Hemen İndir (Hazır Tek Dosya `.exe`)
> Kod derlemeden doğrudan çalıştırmak için: **[SteamKartIdle.exe (v1.0.0) İndir](https://github.com/KubilayAkyuz67/steam-kart-idle/releases/latest)**

**Steam Kart İdle**, sade bir arayüzle Steam koleksiyon kartlarını otomatik düşüren; ayrıca isteyen kullanıcılar için **Steam Aile Paylaşımı (Steam Families) ve Özel Oyun Koruması** sunan, tamamen yerel çalışan açık kaynaklı bir Windows masaüstü aracıdır.

---

## Özellikler

- **Sade Ana Ekran:** Gereksiz karmaşa olmadan tek tıkla kart kasma, canlı arama ve oturumda düşen kart takibi.
- **📱 QR Kod ile Güvenli Giriş:** Tarayıcıdan (`F12`) çerez kopyalamaya gerek kalmadan doğrudan telefonunuzdaki Steam uygulamasıyla giriş.
- **Çalışma Modları:**
  - *Hızlı Mod (Önerilen):* 2 saate kadar oyunları eş zamanlı çalıştırıp barajı hızlı geçer, sonrasında kart düşürmek için tek tek çalıştırır.
  - *Tek Tek / Eş Zamanlı / Whitelist Modu:* İhtiyaca göre tekli, çoklu veya yalnızca belirlediğiniz AppID'lere saat kasma.
- **Bilgisayar Koruması:** Kart kasılırken bilgisayarın uykuya geçmesini engelleme ve tüm kartlar bitince bilgisayarı 60 saniye içinde otomatik kapatma.
- **Kara Liste & Öncelik:** İstenmeyen oyunları kara listeye alma, sağ tıkla istediğiniz oyunu sıranın en başına çekme.
- **Opsiyonel Gizli (Özel) Oyun Koruması:** Varsayılan olarak kapalıdır. `⚙️ Ayarlar` içinden açıldığında Özel oyunları gece penceresinde tek tek geçici açıp kartı biteni (veya sabah saati geleni) anında geri **Özel** yapar.

---

## Oturum Bilgileri Nasıl Alınır ve Nasıl Saklanır? (Güvenlik & Şeffaflık)

### 1. Steam Şifresi ve API Key İstenmez — Neden QR Giriş?
Uygulama hiçbir zaman Steam kullanıcı adı, şifre, Steam Guard kodu veya kalıcı **Steam Web API Key (`dev/apikey`)** istemez, okumaz ve oluşturmaz. Yalnızca Steam Web oturum çerezi (`steamLoginSecure` içindeki geçici **24 saatlik** JWT oturum anahtarı) ile çalışır.

**Klasik çerez kopyalama ile farkı nedir?**
- Geleneksel araçlarda tarayıcıdan Steam'e girip Geliştirici Araçları'ndan (`F12`) **`steamLoginSecure`** ve **`sessionid`** çerezlerini tek tek kopyalamanız gerekirdi.
- Bu uygulamadaki **`📱 QR Giriş`**, aslında **tam olarak aynı `steamLoginSecure` oturum anahtarını** elle uğraştırmadan Steam'in kendi resmi QR API'si (`api.steampowered.com/IAuthenticationService`) üzerinden alır.
- QR kodu hiçbir dış web sitesine gönderilmeden doğrudan uygulamanın kendi içinde yerel olarak çizilir. Telefonunuzdan *"Onayla"* dediğinizde Steam size yalnızca 24 saat geçerli geçici bir web oturumu verir; ne şifreniz ne de hesabınızın kontrolü uygulamaya geçer.
- Alternatif olarak **Oturum Çek** (mevcut Idle Master Extended oturumundan) veya **Çerez** (manuel giriş) butonlarını da kullanabilirsiniz.

> **Not — 24 Saatlik Süre (`401`):** Steam'in verdiği oturum anahtarı yaklaşık 24 saat geçerlidir. Süre dolduğunda uygulama sizi uyarır; üstten **`📱 QR Giriş`** ile 5 saniyede yenileyebilirsiniz.

### 2. Veriler Nereye ve Nasıl Kaydedilir?
Hassas oturum çerezleriniz, öncelikli/whitelist oyunlarınız ve gizli/kara liste oyun ID'leriniz **asla proje klasöründe düz metin olarak tutulmaz.**
- Tüm veriler yalnızca sizin Windows kullanıcınıza özel **`%LOCALAPPDATA%\SteamHayaletKart\`** klasöründe saklanır:
  - `vault.dpapi` — Oturum çerezi (`steamLoginSecure`, `sessionid`), korumalı özel oyun listesi ve kara liste.
  - `privacy_guard.dpapi` — Gece/Tekli modda geçici olarak özelden çıkarılan oyunların anlık takip kaydı.
  - `settings.json` — Genel kart kasma, sıralama, uyku engelleme ve gizlilik tercihleri.
- `vault.dpapi` ve `privacy_guard.dpapi` dosyaları **Windows DPAPI (`ProtectedData.Protect`, `DataProtectionScope.CurrentUser`)** ile şifrelenir (atomik `File.Replace` koruması ve işlem sonrası bellek temizleme ile). Başka bir bilgisayarda veya başka bir Windows oturumunda çözülemez.
- `.exe` dosyasını paylaştığınızda **hiçbir kişisel veriniz veya oyun bilginiz karşı tarafa gitmez.**

### 3. Ağ Trafiği ve Hesap Güvenliği
Uygulama yalnızca zorunlu **TLS 1.2 (`https://`)** protokolüyle (`CheckCertificateRevocationList = true`, yönlendirme kapalı) aşağıdaki resmi Steam adreslerine istek atar; harici hiçbir sunucuya veya üçüncü parti adrese veri göndermez:
- `https://api.steampowered.com/IAuthenticationService/...` — QR ile güvenli Steam oturumu başlatmak ve onay almak için.
- `https://steamcommunity.com/.../badges/` — Kalan kart ve oynama süresi bilgisini okumak için.
- `https://api.steampowered.com/IAccountPrivateAppsService/GetPrivateAppList/v1/` — Hangi oyunların Özel olduğunu listelemek için.
- `https://api.steampowered.com/IAccountPrivateAppsService/ToggleAppPrivacy/v1/` — Oyunun Özel/Açık durumunu değiştirmek için (`access_token` POST gövdesinde gönderilir).

---

## Kaynak Koddan Kendin Derleme

Projeye güvenmek zorunda değilsiniz; tüm kaynak kodlar `src/` klasöründedir:

- `src/MainForm.cs` — Arayüz, QR giriş, sistem tepsisi ve SHA-256 doğrulamalı gömülü çalışma zamanı yükleyici
- `src/IdleEngine.cs` — Süreç yönetimi, gece penceresi ve gizlilik koruma motoru
- `src/SteamClientService.cs` — Steam QR istemcisi, rozet okuyucu, Özel Oyun API istemcisi ve DPAPI kasa yöneticisi
- `src/QrEncoder.cs` — Harici bağımlılıksız yerel QR kod üreticisi
- `src/SteamIdleWorker.cs` — Çökme korumalı `steam-idle.exe` kaynak kodu

Üçüncü parti bağımlılıkları (`HtmlAgilityPack.dll`, `Steamworks.NET.dll`, `steam_api.dll` — ayrıntılar için `THIRD-PARTY-NOTICES.txt`) proje klasörüne koyduktan sonra **`derle.bat`** dosyasına çift tıklayarak sıfırdan tek parça `.exe` üretebilirsiniz.

---

## Lisans ve Teşekkür

Bu proje **MIT Lisansı** altında açık kaynaklıdır (`LICENSE`). Üçüncü parti bileşenler için `THIRD-PARTY-NOTICES.txt` dosyasına bakın.

> **İlham Notu:** Kart kasma mantığı ve çalışma modları konusunda açık kaynaklı *Idle Master Extended* yaklaşımından ilham alınmıştır; bu projedeki tüm kaynak kodlar ve yerel QR/gizlilik modülleri sıfırdan yazılmıştır.
