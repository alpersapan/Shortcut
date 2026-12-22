# ⚡ Shortcut

**Windows için modüler, hafif ve tamamen lokal çalışan mini araç takımı.**

Arka planda sistem tepsisinde (System Tray) sessizce çalışır; global kısayollarla anında açılan pratik geliştirici ve günlük kullanım araçları sunar. Hiçbir veriyi dış sunuculara göndermez — tüm işlemler bilgisayarınızda yerel olarak gerçekleşir.

![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11-0078D6?logo=windows)
![.NET](https://img.shields.io/badge/.NET-11.0%20WPF-512BD4?logo=dotnet)
![Language](https://img.shields.io/badge/C%23-WPF%20%2B%20WebView2-239120)

---

## Kullanıcılar İçin

### Mevcut Araçlar

#### 1. Shortcut Hub (`Ctrl + Alt + Space` veya Tepsi İkonu Sol Tık)
* Tüm araçları 4 katlanabilir kategoride (**Metinsel**, **Görsel**, **Ekran**, **Görüntüleyici**) ve kısayollarıyla birlikte listeleyen kompakt başlatıcı.
* **★ Sabitlenenler:** Sık kullandığınız araçları kart üzerindeki yıldız (`☆/★`) ikonuyla veya sağ tık menüsüyle en üstteki **Sabitlenenler** grubuna sabitleyebilirsiniz.
* **Fold / Unfold ve Tercih Saklama:** Kategori başlıklarına tıklayarak tek tek veya arama kutusunun yanındaki **`⊟` / `⊞`** butonuyla tümünü tek tıkla katlayıp açabilirsiniz; katlama ve sabitleme tercihleriniz `%AppData%\Shortcut\settings.json` dosyasında saklanır.
* **Akıllı Arama:** Açıldığı anda arama kutusuna odaklanır (`şifre`, `xml`, `görsel`, `format` vb. araç veya kategori adı yazıp `Enter` ile açabilirsiniz). Arama sırasında katlı kategoriler geçici olarak açılır, aramayı temizlediğinizde kayıtlı düzeninize geri döner.
* Sağ üstteki **⚙ Ayarlar** ikonu üzerinden **Windows ile Başlat**, **Başlangıç Bildirimi**, **Otomatik Güncelleme Kontrolü** ve tek tıkla **Sürüm & Güncelleme** (GitHub Releases üzerinden indirip otomatik değiştirme) seçeneklerini yönetebilirsiniz.

#### 2. Şifre Üretici (`Ctrl + Alt + P`)
* `System.Security.Cryptography.RandomNumberGenerator` kullanarak kriptografik olarak güvenli şifreler üretir.
* Uzunluk (`6–64`), karakter grupları (`A-Z`, `a-z`, `0-9`, `!@#$`) ve karışabilen karakterleri hariç tutma (`0/O`, `1/l/I`) seçeneklerini kaydeder.
* Entropi tabanlı güç göstergesi sunar.
* Panonuzu gereksiz yere bozmaz; yalnızca **`Enter`** veya **Kopyala** butonuna bastığınızda şifreyi kopyalar ve pencereyi kapatır (`R`: yeni şifre, `Esc`: kapat).

#### 3. XML Görüntüleyici (`Ctrl + Alt + F + X`)
* **Formatla** (`Ctrl + Shift + F`), **Sıkıştır (Minify)**, **Element & Öznitelik Sırala (`A→Z`)**, **Kaçışlı XML Çöz (`Unescape`)**, **Kaydet (`Ctrl + S`)**, **Satır Numaraları**, **Satır Kaydırma (`Word Wrap`)** ve hataya tıklayıp doğrudan hatalı satıra zıplama desteği.
* Sürüklenebilir **Bölünmüş / Metin / Ağaç** görünüm modları, sözdizimi renklendirmeli etkileşimli XML ağacı ve satır/sütun numaralı doğrulama hataları.
* **Canlı Metin & XPath Sorgulama (`Ctrl + F`):** Normal metin aramasının yanı sıra `/` ile başlayan XPath ifadeleri (`//Item[@code='B2']`, `count(//Item)` vb.) doğrudan ağaç üzerinde test edilebilir.
* **Dönüştürücüler:** Tek tıkla **`→ JSON`**, **`→ C#`** (`[XmlRoot]` / `[XmlAttribute]` / `[XmlElement]` öznitelikli C# `class` sınıfları) ve **`→ CSV`** kopyalama; dosya sürükle-bırak ve **`🌐 URL` (`Ctrl + L`)** ile web/API adresinden doğrudan XML çekme.
* Herhangi bir düğüme sağ tıklayarak **Değeri Kopyala**, **XPath Kopyala** veya **Alt XML'i Kopyala**; `.xml`, `.config`, `.xaml`, `.csproj`, `.svg` sürükle-bırak desteği.

#### 4. HTML Görüntüleyici (`Ctrl + Alt + F + H`)
* **Sol Panel (HTML Kodu):** Satır numaraları, **Satır Kaydırma (`Word Wrap`)**, **Kaydet (`Ctrl + S`)**, **`🌐 URL` (`Ctrl + L`)** ile doğrudan web sayfası HTML kaynağını çekme, uyarıya tıklayıp ilgili satıra gitme ve sürükle-bırak desteği. Satır içi (`<a>`, `<strong>`, `<span>`) etiketleri koruyan, `<style>` (CSS) ve `<script>` (JS) bloklarını da düzenli biçimlendiren **Formatla** (`Ctrl + Shift + F`) ve boşluk korumalı **Sıkıştır** araçları.
* **Sağ Panel (Canlı Tarayıcı Önizleme):** Microsoft Edge **WebView2 (Chromium)** motoru ile HTML/CSS/SVG çıktısını tarayıcıda göründüğü gibi canlı gösterir; responsive genişlik ön ayarları (**`%100` / `768` / `375`**), **`📷` Önizleme Görselini PNG Olarak Kopyala**, sağ tık → **İncele (DevTools)** ve tek tıkla **Tarayıcıda Aç** desteklidir.
* İstenirse sağ paneldeki **DOM** sekmesine geçilerek etiket ağacı, arama (`Ctrl + F`) ve **CSS Seçici** kopyalama kullanılabilir.

#### 5. JSON Görüntüleyici (`Ctrl + Alt + F + J`)
* Türkçe karakterleri kaçış dizisine (`\u...`) çevirmeden okunaklı **Formatla** (`Ctrl + Shift + F`), **Sıkıştır (Minify)**, **Anahtarları Sırala (`A→Z`)**, **Kaçışlı JSON Çöz (`Unescape`)**, **Kaydet (`Ctrl + S`)**, **Satır Numaraları**, **Satır Kaydırma (`Word Wrap`)** ve hataya tıklayıp hatalı satıra gitme desteği.
* **Dönüştürücüler:** Tek tıkla **`→ XML`**, **`→ C#`** (`[JsonPropertyName]` öznitelikli C# `class` sınıfları) ve nesne dizilerinden **`→ CSV`** kopyalama.
* Sürüklenebilir **Bölünmüş / Metin / Ağaç** görünüm modları, tür bazlı renklendirilmiş ağaç (`string`, `number`, `boolean`, `null`, nesne/dizi), ağaç içi anlık arama (`Ctrl + F`), sağ tıkla **Değeri Kopyala**, **JSONPath Kopyala** (`$.items[1].price`) veya **Alt JSON'u Kopyala**, `.json` sürükle-bırak ve **`🌐 URL` (`Ctrl + L`)** ile API uçlarından doğrudan JSON yükleme.

#### 6. Metin Karşılaştırma (`Ctrl + Alt + F + D`)
* İki metin, kod, JSON veya XML içeriğini **Yan Yana** veya **Birleşik (Unified)** görünümde renkli ve satır içi değişiklik vurgusuyla karşılaştırır.
* Satır numaralı sol/sağ editörler, sürükle-bırak dosya açma, **Satır Kaydırma (`Word Wrap`)**, **`⇄ Değiştir`**, **Boşluk Yoksay**, **Harf Yoksay** ve **Sadece Farklar** filtreleri.
* **Otomatik JSON/XML Biçimlendirme:** Her iki taraftaki JSON (anahtarları sıralayarak) veya XML metinlerini tek tıkla biçimlendirip temiz fark çıkarır.
* **`F8` / `Shift + F8`** ile fark blokları arasında gezinme, birleşik diff çıktısını **Panoya Kopyala** ve **Kaydet (`Ctrl + S`)**.

#### 7. Renk Seçici (`Ctrl + Alt + C`)
* **Ekrandan Renk Seç (`P`):** Tüm ekranları kapsayan **11×11 piksel büyüteçli** pipet arayüzüyle herhangi bir pikselin rengini anında seçin (`Sol Tık`: seç, `Sağ Tık / Esc`: iptal).
* `#HEX` veya `rgb(...)` yazarak/yapıştırarak renk inceleme, RGB sürgüleriyle ince ayar ve WCAG kontrast oranı bilgisi.
* Tek tıkla **HEX**, **RGB**, **HSL** ve **C# (`Color.FromRgb`)** formatlarını kopyalama (`Enter`: HEX kopyala) ve kalıcı **Son Seçilen Renkler** paleti.

#### 8. Ekran Cetveli (`Ctrl + Alt + R`)
* **Kutu / Sürükle Modu (`1`):** Ekranda sürükleyerek piksel genişlik, yükseklik, en-boy oranı ve çapraz mesafe ölçümü (`Shift` ile tam yatay/dikey düz çizgi).
* **Akıllı Kenar Modu (`2` veya `Tab`):** İmleci iki eleman arasındaki boşluğa getirdiğinizde renk sınırlarını otomatik algılayıp yatay/dikey piksel mesafesini anında gösterir (`Sol Tık` ile sabitle).
* **`C`** ile `320x48`, **`Shift + C`** ile CSS (`width: 320px; height: 48px;`) olarak kopyalama, **`Enter`** ile kopyalayıp kapatma.

#### 9. Ekran Alıntısı (`Ctrl + Alt + S`)
* **Hızlı Yakalama:** **`Ctrl + Alt + S`** kısayoluna basıldığında doğrudan **Bölge Seç** ekranı açılır ve seçtiğin alan stüdyoda anında düzenlemeye hazır gelir. Ayrıca stüdyo içinden **Bölge Seç (`N`)**, **Tam Ekran**, **3 sn Gecikmeli** veya `Ctrl + V` / sürükle-bırak ile mevcut görseli açabilirsin.
* **Çizim, Taşıma & Sansür (`Ctrl + Z` / `Ctrl + Y` geri/ileri alma destekli):** Hassas bilgileri tek sürüklemeyle gizleyen **Piksel Sansür**, **Ok**, **Kutu**, **Fosforlu Vurgu**, otomatik artan **Numaralı Adım Rozetleri (`① ② ③`)**, **Metin Etiketi**, **✂ Kırp** ve eklenen tüm şekil/metinleri sonradan sürükleyip yeniden konumlandıran, boyutlandıran ve rengini değiştiren **`✥ Taşı` (`V`)** modu *(metne çift tıkla düzenle, ok tuşlarıyla ince kaydır, `Delete` ile sil)*. Ayrıca tuval üzerinde **`Ctrl + Tekerlek`** ile yakınlaştırma desteklidir.
* **📌 Ekrana Sabitle (Pin to Screen):** Alıntıyı her zaman üstte duran çerçevesiz, tekerlekle yakınlaştırılabilir ve saydamlığı ayarlanabilir bir referans kartı olarak ekrana sabitleyin.
* **✨ Sunum Çerçevesi (Beautify):** 5 tema seçeneğiyle tek tıkla yuvarlatılmış köşeler, yumuşak gölge ve degrade arka plan ekleyin.
* **Dışa Aktarım:** **PNG / JPG (kalite ayarlı) / çoklu boyutlu ICO / BMP**, ölçek küçültme (`%75 / %50 / %25`), **Görseli Kopyala (`Ctrl + C`)**, **Kaydet (`Ctrl + S`)** ve **Base64 Data URI Kopyala**.

#### 10. İşaretçi (`Ctrl + Alt + L`)
* **📡 İşaret / Ping (`Ctrl`):** Ekranı karartmadan farenin yerini anında belli eder — tek başına **`Ctrl`** tuşuna dokunduğunuzda 3 katmanlı parlak radar/sonar dalgası yayılır, **`Ctrl`** tuşuna basılı tuttuğunuzda imlecin etrafında nabız gibi atan hedef halkası takip eder (`Ctrl+C`, `Ctrl+V` gibi kısayollarda yanlış tetiklenmez; tamamen tıklama geçirgendir).
* **🎯 Dikkat Halkası & Tıklama Dalgası:** İmleci takip eden parlak vurgu halkası + her sol/sağ tıklamada yayılıp sönen renkli tıklama dalgası (ekran paylaşımı ve uzaktan destek için ideal).
* **✏️ Lazer Kalem:** Canlı ekranın üstüne parlayan lazer iziyle çizim yapın (**Sönen İz** modunda 2 saniyede kendi silinir, **Sabit Kalem** modunda siz temizleyene kadar kalır; `Esc` veya sağ tıkla çizimden çıkılır).
* Üstte sürüklenebilir kompakt kontrol çubuğu; **`Ctrl + Alt + L`** ile istediğiniz an açıp kapatabilirsiniz.

#### 11. Canlı Mercek (`Ctrl + Alt + M`)
* Fareyi 60 FPS hızında takip eden, **tıklama geçirgen** ve kendini yakalamayan (`WDA_EXCLUDEFROMCAPTURE`) yüzen canlı ekran büyüteci.
* **`1.5x – 10x`** yakınlaştırma (`2x / 4x / 8x` hızlı butonlar + `− / +`), **Yuvarlak / Kare** şekil, **Küçük / Orta / Büyük** mercek boyutu.
* **Piksel Modu** (keskin piksel görünümü + merkez hedef artısı) ve **❄ Dondur** (`Ctrl` dokunuşu veya Orta Tık ile fareyi oynatmadan yerinde sabitleme) desteği.

#### 12. Kısa Kod Genişletici (`Ctrl + Alt + E`)
* Hangi uygulamada olursanız olun (WhatsApp, mail, tarayıcı, Word, IDE) kendi tanımladığınız kısa kodları (`;mail`, `;iban`, `;slm`, `;tarih`, `;pw`...) otomatik uzun metne dönüştürür; **Türkçe Q / F klavye** tam uyumludur.
* **Dinamik Değişkenler:** **`{tarih}`**, **`{saat}`**, **`{pano}`** (panodaki metni şablona yerleştirir), **`{imlec}`** (yapıştırdıktan sonra imleci tam belirttiğiniz noktaya geri çeker) ve **`{sifre}`** (kriptografik şifre üretir).
* **Boşluk / Tab sonrası** veya **Anında** tetikleme seçimi, tek tık **Duraklat**, canlı **Hızlı Deneme Kutusu**, **Hariç Tutulan Uygulamalar** (terminal, uzak masaüstü vb. programlarda otomatik devre dışı bırakma), JSON içe/dışa aktarma; mevcut panonuzu korur ve Windows `Win + V` geçmişini kirletmez (yazılanlar diske loglanmaz).

#### 13. Metin Aracı (`Ctrl + Alt + T`)
* **Türkçe (`tr-TR`) Uyumlu Harf & Yazım Dönüşümleri:** `BÜYÜK HARF` (`istanbul` → `İSTANBUL`), `küçük harf` (`IĞDIR` → `ığdır`), `Baş Harfler`, `Cümle düzeni`, `camelCase`, `PascalCase`, `snake_case`, `kebab-case`.
* **Satır & Temizlik İşlemleri:** Tekrar eden satırları sil (**Tekilleştir**), **Boş Satır Sil**, **Kenar Kırp (Trim)**, **Fazla Boşluk Sil**, **A→Z / Z→A Sırala**, **Ters Çevir**, **Satır No Ekle** ve **Bul & Değiştir** (büyük/küçük harf ve Regex destekli).
* Tüm **XML**, **HTML**, **JSON**, **Metin Karşılaştırma** ve **Metin Aracı** editörlerinde **`Ctrl + Tekerlek`** ile yazı boyutunu yakınlaştırıp uzaklaştırabilir, görüntüleyicilerden tek tıkla **`→ Fark`** butonuyla içeriği doğrudan **Metin Karşılaştırma** aracına gönderebilirsiniz.
* **Liste ↔ SQL & Format Dönüştürücü:** Alt alta yapıştırılan listeleri tek tıkla **`SQL IN ('a','b')`** (tırnak kaçışlı), **`SQL IN (1,2)`**, virgül/noktalı virgül/dikey çizgi birleştirme, **`JSON Dizisi`** ve tersi yönde **`Satırlara Böl`** işlemlerine dönüştürür.
* Satır numaralı editör, **Satır Kaydırma (`Word Wrap`)**, seçili alana uygulama, **`Ctrl + Z` / `Ctrl + Y`** geri/ileri alma geçmişi, canlı karakter/kelime/satır sayacı ve **`Ctrl + Enter`** ile kopyalayıp kapatma.

---

### Kısayol Referansı

| Kısayol | İşlev |
| :--- | :--- |
| **`Ctrl + Alt + Space`** | Shortcut Hub'ı aç / kapat |
| **`Ctrl + Alt + P`** | Şifre Üretici penceresini aç |
| **`Ctrl + Alt + E`** | Kısa Kod Genişletici yönetim ekranını aç |
| **`Ctrl + Alt + T`** | Metin Aracı penceresini aç |
| **`Ctrl + Alt + C`** | Renk Seçici penceresini aç |
| **`Ctrl + Alt + R`** | Ekran Cetveli katmanını başlat |
| **`Ctrl + Alt + S`** | Ekran Alıntısı penceresini aç |
| **`Ctrl + Alt + L`** | İşaretçi aracını aç / kapat |
| **`Ctrl + Alt + M`** | Canlı Mercek büyütecini aç / kapat |
| **`Ctrl + Alt + F`** → **`X`** | XML Görüntüleyici penceresini aç |
| **`Ctrl + Alt + F`** → **`H`** | HTML Görüntüleyici penceresini aç |
| **`Ctrl + Alt + F`** → **`J`** | JSON Görüntüleyici penceresini aç |
| **`Ctrl + Alt + F`** → **`D`** | Metin Karşılaştırma penceresini aç |

> **İki Aşamalı (Chord) Kısayollar:** `Ctrl + Alt + F` bastığınızda sağ alt köşede mevcut formatlama kısayollarını gösteren küçük bir bilgi çubuğu belirir. `Ctrl + Alt` tuşlarını basılı tutarak ya da bıraktıktan hemen sonra `X`, `H`, `J` veya `D` tuşuna basabilirsiniz (`Esc` veya 2.5 saniye sonunda otomatik iptal olur).

---

### İndirme ve Kurulum (Kurulum Gerektirmez!)

Yazılım veya ek bir program (.NET vb.) kurmanıza **gerek yoktur**. Tek bir dosya indirip hemen kullanmaya başlayabilirsiniz:

1. Bu sayfanın sağ tarafındaki **[Releases](https://github.com/alpersapan/shortcut/releases/latest)** bölümüne tıklayın.
2. En güncel sürümün altındaki **`Shortcut.exe`** (veya `Shortcut-win-x64.zip`) dosyasını indirin.
3. İndirdiğiniz **`Shortcut.exe`** dosyasını bilgisayarınızda istediğiniz bir klasöre koyup çift tıklayın.
4. Sağ altta **"Shortcut çalışıyor"** bildirimini gördüğünüzde kullanıma hazırdır! *(İsterseniz tepsi ikonuna tıklayıp Ayarlar'dan **Windows ile Başlat** seçeneğini açabilirsiniz.)*

> **Windows "Kişisel bilgisayarınızı korudu" (SmartScreen) uyarısı çıkarsa:**
> Uygulama açık kaynaklı olduğu ve ücretli dijital sertifika ile imzalanmadığı için Windows ilk çalıştırmada uyarı gösterebilir. **Ek bilgi → Yine de çalıştır** adımıyla güvenle açabilirsiniz.

#### Ayarlar ve Gizlilik
* Kullanıcı tercihleri `%AppData%\Shortcut\settings.json` dosyasında saklanır.
* HTML Görüntüleyici önizleme önbelleği `%LocalAppData%\Shortcut\WebView2` klasöründe tutulur.
* Üretilen şifreler hiçbir zaman diske kaydedilmez; XML ve HTML verileri tamamen bilgisayarınızda (çevrimdışı) işlenir.

---

## Geliştiriciler İçin

### Gereksinimler ve Kaynaktan Çalıştırma
* Windows 10 veya Windows 11
* [.NET 11 SDK](https://dotnet.microsoft.com/)
* Microsoft Edge WebView2 Runtime *(Windows 11'de yerleşik olarak gelir)*

```powershell
git clone https://github.com/alpersapan/shortcut.git
cd shortcut
dotnet run
```

### Tek Dosya `.exe` Yayınlama (Publish)
Son kullanıcıların .NET kurmadan çalıştırabileceği tek dosya (`self-contained`, `win-x64`) `Shortcut.exe` üretmek için:

```powershell
.\publish.ps1
```
Çıktı `publish\Shortcut.exe` konumunda oluşur.

> **Otomatik GitHub Release:** Repo içinde [`.github/workflows/release.yml`](.github/workflows/release.yml) hazırdır. Yeni bir sürüm etiketi (`git tag v0.1.0 && git push origin v0.1.0`) gönderdiğinizde GitHub Actions otomatik olarak `Shortcut.exe` ve `Shortcut-win-x64.zip` dosyalarını derleyip **Releases** sayfasında yayınlar.

### Proje Yapısı

```text
shortcut/
├── Assets/
│   └── shortcut.ico                 # Çoklu çözünürlüklü uygulama ve tepsi ikonu (16–256px)
├── Core/
│   ├── ITool.cs                     # Modüler araç arayüzü, IToolHost, ToolPresentationMode
│   ├── ToolRegistry.cs              # Kayıtlı araç deposu
│   ├── HotkeyDefinition.cs          # Tekli ve iki aşamalı (chord) kısayol tanımı
│   ├── HotkeyManager.cs             # Win32 RegisterHotKey + HWND_MESSAGE dinleyicisi
│   ├── SettingsService.cs           # JSON tabanlı ayar kalıcılığı (%AppData%)
│   ├── StartupManager.cs            # HKCU Run anahtarı ile Windows başlangıç yönetimi
│   ├── UpdateService.cs             # GitHub Releases sürüm kontrolü, doğrulamalı indirme ve kendini güncelleme
│   ├── UrlContentFetcher.cs         # Görüntüleyiciler için güvenli HTTP/HTTPS içerik çekme, geçmiş ve HTML <base>
│   ├── SafeFileLoader.cs            # Büyük dosya (10 MB) korumalı güvenli metin okuma yardımcısı
│   ├── CrashLogger.cs               # Yerel dönen hata günlüğü (%LocalAppData%\Shortcut\logs)
│   ├── ToolBridge.cs                # Araçlar arası hızlı içerik aktarım köprüsü (→ Fark)
│   └── ClipboardHelper.cs           # Kilit çakışmalarına karşı yeniden denemeli pano yardımcısı
├── Tools/
│   ├── PasswordGenerator/           # Kriptografik şifre üretici aracı ve görünümü
│   ├── TextExpander/                # Türkçe klavye uyumlu akıllı kısa kod genişletici motoru ve stüdyosu
│   ├── TextTools/                   # Türkçe harf dönüşümü, satır temizliği, Liste ↔ SQL ve bul/değiştir aracı
│   ├── ColorPicker/                 # Piksel büyüteçli ekran renk seçici ve format dönüştürücü
│   ├── ScreenRuler/                 # Kutu ve akıllı kenar algılamalı piksel ekran cetveli
│   ├── ScreenCapture/               # Ekran alıntısı stüdyosu, sansür, çizim, pin ve dışa aktarım
│   ├── PresentationPointer/         # Ctrl konum ping'i, tıklama dalgası ve sönen lazer kalem overlay'i
│   ├── LiveMagnifier/               # 60 FPS tıklama geçirgen canlı yuvarlak/kare ekran merceği
│   ├── XmlViewer/                   # XXE korumalı XML ayrıştırıcı, ağaç, XPath sorgulama ve dönüştürücü
│   ├── HtmlViewer/                  # HTML5 DOM ayrıştırıcı, CSS/JS/HTML beautifier ve WebView2 önizleme
│   ├── JsonViewer/                  # System.Text.Json ayrıştırıcı, renkli ağaç, Unescape, CSV ve C# sınıfı
│   └── TextDiff/                    # Yan yana & birleşik renkli metin, JSON ve XML fark karşılaştırıcı
├── UI/
│   ├── HubWindow.xaml(.cs)          # Sağ altta açılan kategorili Shortcut Hub & hızlı ayarlar
│   ├── LineNumberGutter.cs          # Word Wrap uyumlu hafif satır numarası şeridi ve satıra gitme yardımcısı
│   ├── UrlFetchBar.xaml(.cs)        # XML / HTML / JSON görüntüleyicileri için ortak adres çubuğu bileşeni
│   ├── ToolWindowHost.xaml(.cs)     # Ekran ortasında açılan boyutlandırılabilir özel koyu pencere
│   ├── PopupHostWindow.xaml(.cs)    # Sağ alt köşe mini pano taşıyıcısı (TrayPopup araçları için)
│   ├── ChordHintWindow.xaml(.cs)    # Odağı çalmayan iki aşamalı kısayol ipucu çubuğu
│   ├── TrayIconManager.cs           # System Tray ikonu, bağlam menüsü ve Windows bildirimleri
│   └── AppIconProvider.cs           # Gömülü shortcut.ico kaynağını WPF ve WinForms'a sunar
├── App.xaml(.cs)                    # Tek örnek (Mutex) kontrolü, kayıtlar ve yaşam döngüsü
├── Tests/
│   └── Shortcut.Tests/              # xUnit birim, güvenlik ve WPF UI duman testleri
├── LICENSE                          # MIT Lisansı
├── Shortcut.csproj
└── Shortcut.sln
```

### Mimari Öne Çıkanlar

* **Sıfır Kalıcı Keyboard Hook:** Global kısayollar düşük seviyeli `WH_KEYBOARD_LL` kancası yerine gizli bir `HWND_MESSAGE` penceresi üzerinden Win32 `RegisterHotKey` ile dinlenir. İki aşamalı (chord) kısayollarda takip tuşları yalnızca önek tuşa basıldıktan sonraki 2.5 saniyelik pencerede geçici olarak kaydedilir.
* **Esnek Gösterim Modları:** Her araç `ToolPresentationMode.Window` (ekran ortasında boyutlandırılabilir `ToolWindowHost`) veya `ToolPresentationMode.TrayPopup` (sağ alt köşe kompakt `PopupHostWindow`) olarak açılabilir ve kendi `ToolWindowSize` boyutlarını belirleyebilir.
* **Güvenlik:** XML ayrıştırıcı DTD işlemeyi kapatarak (`DtdProcessing.Prohibit`, `XmlResolver = null`) XXE saldırılarına karşı korunur; şifre üretici yalnızca `RandomNumberGenerator` kullanır.
* **Tek Örnek Koruması:** İsimlendirilmiş `Mutex` ile uygulamanın aynı anda birden fazla kez çalışması engellenir.

---

### Yeni Bir Araç Nasıl Eklenir?

Çekirdek koda dokunmadan yeni bir mini araç eklemek yalnızca **2 adım** sürer:

#### 1. `ITool` Arayüzünü Uygulayın
`Tools/<AracAdi>/` altında bir `UserControl` ve `ITool` sınıfı oluşturun:

```csharp
using System.Windows;
using System.Windows.Input;
using Shortcut.Core;

namespace Shortcut.Tools.JsonViewer;

public sealed class JsonViewerTool : ITool
{
    private JsonViewerView? _view;

    public string Id => "json-viewer";
    public string DisplayName => "JSON Görüntüleyici";
    public string Subtitle => "Biçimlendirme, doğrulama ve ağaç görünümü";
    public string IconText => "{}";
    public string AccentHex => "#34D399";
    public ToolCategory Category => ToolCategory.Goruntuleyici;
    public string SearchKeywords => "json format pretty minify api";

    // Ctrl + Alt + F öneki otomatik olarak XML ve HTML ile aynı chord grubuna eklenir
    public HotkeyDefinition DefaultHotkey { get; } =
        new(ModifierKeys.Control | ModifierKeys.Alt, Key.F, Key.J);

    public ToolPresentationMode PresentationMode => ToolPresentationMode.Window;
    public ToolWindowSize WindowSize { get; } = new(1020, 680, 720, 480);

    public FrameworkElement CreateView(IToolHost host) => _view ??= new JsonViewerView(host);
    public void OnShown() => _view?.OnShown();
    public bool HandleKeyDown(KeyEventArgs e) => _view?.HandleKeyDown(e) ?? false;
}
```

#### 2. `App.xaml.cs` İçinde Kaydedin
```csharp
registry.Register(new JsonViewerTool());
```

Kayıt sonrasında araç otomatik olarak **Shortcut Hub** listesine, arama sonuçlarına, global kısayol dinleyicisine ve (chord kullanıyorsa) **ChordHintWindow** ipucu çubuğuna dahil olur.

---

### Lisans

Bu proje [MIT Lisansı](LICENSE) altında açık kaynak olarak lisanslanmıştır.

