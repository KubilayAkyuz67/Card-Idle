# Steam Kart İdle

> ### 📥 Hemen İndir (Tek Dosya `.exe`)
> Kod derlemeden doğrudan çalıştırmak için: **[SteamKartIdle.exe (v1.0.0) İndir](https://github.com/KubilayAkyuz67/steam-kart-idle/releases/latest)**

**Steam Kart İdle**, Steam koleksiyon kartlarını otomatik düşüren; ayrıca isteyen kullanıcılar için **Steam Aile Paylaşımı (Steam Families) ve Özel Oyun Koruması** sunan, açık kaynaklı ve hafif bir Windows masaüstü aracıdır.

---

## Özellikler

- **Sade Arayüz:** Tek tıkla kart kasma, anlık oyun/AppID arama ve oturumda düşen kart sayacı.
- **📱 QR Kod ile Hızlı Giriş:** Tarayıcıdan çerez kopyalamaya gerek kalmadan telefonunuzdaki Steam uygulamasıyla güvenli giriş *(isteğe bağlı olarak klasik çerez veya Idle Master oturumu da aktarılabilir)*.
- **Esnek Çalışma Modları:**
  - *Hızlı Mod (Önerilen):* 2 saate kadar oyunları eş zamanlı çalıştırıp barajı hızlı geçer, ardından kartları tek tek düşürür.
  - *Tek Tek / Eş Zamanlı / Whitelist Modu:* İhtiyaca göre tekli, çoklu veya yalnızca seçtiğiniz oyunları çalıştırma.
- **Bilgisayar Koruması:** Kart kasılırken bilgisayarın uykuya geçmesini engelleme ve tüm kartlar bitince bilgisayarı otomatik kapatma seçeneği.
- **Kara Liste & Öncelik:** İstenmeyen oyunları kara listeye alma, sağ tıkla istediğiniz oyunu sıranın en başına çekme.
- **İsteğe Bağlı Gizli (Özel) Oyun Koruması:** Varsayılan olarak kapalıdır. `⚙️ Ayarlar` içinden açıldığında Özel oyunları yalnızca belirlediğiniz gece saatlerinde tek tek geçici açıp kartı biteni (veya sabah saati geleni) anında geri **Özel** yapar.

---

## Nasıl Kullanılır?

1. Yukarıdaki bağlantıdan **`SteamKartIdle.exe`** dosyasını indirin (Steam'in bilgisayarınızda açık olması gerekir).
2. Sağ üstten **`📱 QR Giriş`** butonuna basıp telefondaki Steam uygulamasından onaylayın *(veya `Çerez` / `Oturum Çek` kullanın)*.
3. **`▶ BAŞLAT`** butonuna basın.

---

## Güvenlik ve Sıkça Sorulan Sorular

- **Steam şifremi veya API Key'imi istiyor mu?**
  Hayır. Uygulama şifre, Steam Guard kodu veya kalıcı Steam Web API Key istemez/oluşturmaz. Yalnızca telefonunuzdan onayladığınız **24 saatlik geçici web oturumunu** kullanır (24 saat dolduğunda QR ile yenileyebilirsiniz).
- **Verilerim bir yere gönderiliyor mu?**
  Hayır. Oturum bilgileriniz dış sunuculara gönderilmez; yalnızca kendi bilgisayarınızda Windows kullanıcı şifrelemesiyle yerel olarak saklanır. `.exe` dosyasını paylaştığınızda hiçbir kişisel bilginiz karşı tarafa gitmez.
- **QR Giriş güvenli mi?**
  Eski araçlarda tarayıcıdan (`F12`) elle kopyaladığınız oturum çerezini, QR aracılığıyla doğrudan Steam'in kendi resmi giriş servisinden otomatik almanızı sağlar. QR görseli dış bir siteye gönderilmeden uygulamanın kendi içinde çizilir.
- **VAC / Ban riski var mı?**
  Hayır. Oyun sunucularına bağlanmaz; yalnızca Steam istemcisine oyun çalışma sinyali gönderir.

---

## Kaynak Koddan Kendin Derleme

Tüm kaynak kodlar `src/` klasöründe açıktır. Gerekli üçüncü parti bağımlılıkları (`HtmlAgilityPack.dll`, `Steamworks.NET.dll`, `steam_api.dll` — ayrıntılar için `THIRD-PARTY-NOTICES.txt`) klasöre koyduktan sonra **`derle.bat`** dosyasına çift tıklayarak kendi `.exe` dosyanızı derleyebilirsiniz.

---

## Lisans

Bu proje **MIT Lisansı** altında açık kaynaklıdır (`LICENSE`).

> **İlham Notu:** Kart kasma mantığı ve çalışma modları konusunda açık kaynaklı [Idle Master Extended](https://github.com/JonasNilson/idle_master_extended) projesinin yaklaşımından ilham alınmıştır; tüm kaynak kodlar sıfırdan yazılmıştır.
