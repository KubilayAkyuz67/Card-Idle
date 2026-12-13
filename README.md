# CardIdle

> ### 📥 Hemen İndir (Tek Dosya `.exe`)
> Kod derlemeden doğrudan çalıştırmak için: **[CardIdle.exe (v1.0.0) İndir](https://github.com/KubilayAkyuz67/Card-Idle/releases/latest/download/CardIdle.exe)** · [Sürüm Notları](https://github.com/KubilayAkyuz67/Card-Idle/releases/latest)

**CardIdle**, Steam koleksiyon kartlarını otomatik düşüren; ayrıca isteyen kullanıcılar için **Steam Aile Paylaşımı (Steam Families) ve Özel Oyun Koruması** sunan, açık kaynaklı ve hafif bir Windows masaüstü aracıdır.

---

## Özellikler

- **Sade Arayüz & Sistem Tepsisi:** Tek tıkla başlat/durdur, anlık oyun veya AppID arama, oturumda düşen kart sayacı ve sistem tepsisine küçültme.
- **📱 QR Kod ile Hızlı Giriş & Güvenli Çıkış:** Tarayıcıdan (`F12`) çerez kopyalamadan telefonunuzdaki Steam uygulamasıyla giriş *(isteğe bağlı manuel `Çerez` girişi de mevcuttur)*. **`Oturumu Kapat`** butonu yerel oturum kaydını sıfırlayarak kalıcı biçimde siler.
- **Çalışma Modları:**
  - *Hızlı Mod (Önerilen):* 2 saate kadar olan oyunları eş zamanlı çalıştırıp süre barajını hızlı geçer; ardından **10 dakika toplu ısıtma + 40 saniye tekli geçiş** döngüsüyle kart düşürmeyi hızlandırır.
  - *Tek Tek Çalıştır:* Oyunları sırayla tek tek çalıştırır.
  - *Eş Zamanlı Çalıştır:* Tüm uygun oyunları aynı anda çalıştırır.
  - *Whitelist Modu:* Yalnızca Whitelist listenize eklediğiniz oyunları çalıştırır.
- **Sıralama, Öncelik & Kara Liste:** Alfabetik, en çok kart veya en az kart sıralaması; sağ tıkla istediğiniz oyunu sıranın en başına çekme (**Öncelikli Kas**), **Kara Liste** ve yalnızca daha önce oynanmış (`> 0 sa`) oyunları kasma seçeneği.
- **Bilgisayar Koruması:** Kart kasılırken Windows'un uykuya geçmesini engelleme ve tüm kartlar bittiğinde bilgisayarı 60 saniye içinde otomatik kapatma seçeneği.
- **İsteğe Bağlı Gizli (Özel) Oyun ve Aile Koruması:** Varsayılan olarak kapalıdır. `⚙️ Ayarlar` içinden açıldığında baraj altındaki Özel oyunlara **Özel kalarak** süre kasar; belirlediğiniz gece saatlerinde (ör. `23:00 - 05:00`) geçici açıp kart düşürür, kartı biten oyunu veya sabah saati geldiğinde açık kalan tüm oyunları otomatik geri **Özel** yapar. İstediğiniz anda **`🚨 Acil Gizle`** ile tek tıkla her şeyi durdurup geri gizleyebilirsiniz.

---

## Nasıl Kullanılır?

1. Yukarıdaki bağlantıdan **`CardIdle.exe`** dosyasını indirin (bilgisayarınızda Steam istemcisinin açık olması gerekir).
2. Sağ üstten **`📱 QR Giriş`** butonuna basıp telefondaki Steam uygulamasından onaylayın *(veya isteğe bağlı olarak `Çerez` kullanın)*.
3. **`▶ BAŞLAT`** butonuna basın.

> **Not (Windows SmartScreen):** Uygulama dijital kod imzası (EV Code Signing) taşımadığı için ilk açılışta *"Windows bilgisayarınızı korudu"* uyarısı çıkabilir; **Ek bilgi → Yine de çalıştır** seçerek açabilirsiniz. İsterseniz aşağıdaki adımlarla kaynak koddan kendiniz de derleyebilirsiniz.

---

## Güvenlik ve Sıkça Sorulan Sorular

- **Steam şifremi veya API Key'imi istiyor mu?**
  Hayır. Uygulama şifre, Steam Guard kodu veya kalıcı Steam Web API Key istemez/oluşturmaz. Yalnızca telefonunuzdan onayladığınız **24 saatlik geçici web oturumunu** kullanır (süre dolduğunda `📱 QR Giriş` ile yenileyebilirsiniz).
- **Verilerim bir yere gönderiliyor mu?**
  Hayır. Oturum bilgileriniz dış sunuculara gönderilmez; yalnızca kendi bilgisayarınızda Windows kullanıcı şifrelemesiyle (DPAPI) yerel olarak saklanır. `.exe` dosyasını paylaştığınızda hiçbir kişisel bilginiz karşı tarafa gitmez.
- **QR Giriş nasıl çalışır?**
  Eski araçlarda tarayıcıdan (`F12`) elle kopyaladığınız oturum çerezini, doğrudan Steam'in kendi resmi giriş servisi üzerinden almanızı sağlar. QR görseli dış bir siteye gönderilmeden uygulamanın kendi içinde çizilir.
- **VAC / Ban riski var mı?**
  Hayır. Oyun sunucularına bağlanmaz; yalnızca Steam istemcisine oyun çalışma sinyali gönderir.

---

## Kaynak Koddan Kendin Derleme

Tüm kaynak kodlar `src/` klasöründe açıktır. Gerekli üçüncü parti bağımlılıkları (`HtmlAgilityPack.dll`, `Steamworks.NET.dll`, `steam_api.dll` — ayrıntılar için `THIRD-PARTY-NOTICES.txt`) proje klasörüne koyduktan sonra **`derle.bat`** dosyasına çift tıklayarak kendi tek parça `.exe` dosyanızı derleyebilirsiniz.

---

## Lisans ve Kod İmzalama

Bu proje **MIT Lisansı** altında açık kaynaklıdır (`LICENSE`).

- **Kod İmzalama Politikası:** Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/). *(Onay süreci devam ederken resmi `.exe` dosyaları doğrudan GitHub Actions üzerinde derlenip kriptografik Build Provenance kanıtıyla yayınlanır ve `NotSigned` olarak işaretlenir; ayrıntılar için [`CODE_SIGNING_POLICY.md`](CODE_SIGNING_POLICY.md).)*

> **İlham Notu:** Kart kasma mantığı ve çalışma modları konusunda açık kaynaklı [Idle Master Extended](https://github.com/JonasNilson/idle_master_extended) projesinin yaklaşımından ilham alınmıştır; tüm kaynak kodlar sıfırdan yazılmıştır.
