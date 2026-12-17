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
* Tüm araçları ve kısayollarını tek yerde listeleyen kompakt başlatıcı.
* Açıldığı anda arama kutusuna odaklanır (`şifre`, `xml`, `html`, `format` vb. yazıp `Enter` ile açabilirsiniz).
* Sağ üstteki **⚙ Ayarlar** ikonu üzerinden **Windows ile Başlat** ve **Başlangıç Bildirimi** seçeneklerini yönetebilirsiniz.

#### 2. Şifre Üretici (`Ctrl + Alt + P`)
* `System.Security.Cryptography.RandomNumberGenerator` kullanarak kriptografik olarak güvenli şifreler üretir.
* Uzunluk (`6–64`), karakter grupları (`A-Z`, `a-z`, `0-9`, `!@#$`) ve karışabilen karakterleri hariç tutma (`0/O`, `1/l/I`) seçeneklerini kaydeder.
* Entropi tabanlı güç göstergesi sunar.
* Panonuzu gereksiz yere bozmaz; yalnızca **`Enter`** veya **Kopyala** butonuna bastığınızda şifreyi kopyalar ve pencereyi kapatır (`R`: yeni şifre, `Esc`: kapat).

#### 3. XML Viewer (`Ctrl + Alt + F + X`)
* **Formatla** (`Ctrl + Shift + F`) ve **Sıkıştır (Minify)** desteği.
* Sürüklenebilir **Bölünmüş / Metin / Ağaç** görünüm modları.
* Sözdizimi renklendirmeli etkileşimli XML ağacı, ağaç içi anlık arama (`Ctrl + F`) ve satır/sütun numaralı doğrulama hataları.
* Herhangi bir düğüme sağ tıklayarak **Değeri Kopyala**, **XPath Kopyala** veya **Alt XML'i Kopyala**.
* `.xml`, `.config`, `.xaml`, `.csproj`, `.svg` dosyalarını pencereye sürükleyip bırakma desteği.

#### 4. HTML Viewer (`Ctrl + Alt + F + H`)
* **Sol Panel (HTML Kodu):** HTML yapıştırın veya dosya sürükleyip bırakın. Satır içi (`<a>`, `<strong>`, `<span>`) etiketleri koruyan, `<style>` (CSS) ve `<script>` (JS) bloklarını da düzenli biçimlendiren **Formatla** (`Ctrl + Shift + F`) ve boşluk korumalı **Sıkıştır** araçları.
* **Sağ Panel (Canlı Tarayıcı Önizleme):** Microsoft Edge **WebView2 (Chromium)** motoru ile HTML/CSS/SVG çıktısını tarayıcıda göründüğü gibi canlı olarak gösterir. Sağ tık → **İncele (DevTools)** ve tek tıkla **Tarayıcıda Aç** desteklidir.
* İstenirse sağ paneldeki **DOM** sekmesine geçilerek etiket ağacı, arama (`Ctrl + F`) ve **CSS Seçici** kopyalama kullanılabilir.

---

### Kısayol Referansı

| Kısayol | İşlev |
| :--- | :--- |
| **`Ctrl + Alt + Space`** | Shortcut Hub'ı aç / kapat |
| **`Ctrl + Alt + P`** | Şifre Üretici penceresini aç |
| **`Ctrl + Alt + F`** → **`X`** | XML Viewer penceresini aç |
| **`Ctrl + Alt + F`** → **`H`** | HTML Viewer penceresini aç |

> **İki Aşamalı (Chord) Kısayollar:** `Ctrl + Alt + F` bastığınızda sağ alt köşede mevcut formatlama kısayollarını gösteren küçük bir bilgi çubuğu belirir. `Ctrl + Alt` tuşlarını basılı tutarak ya da bıraktıktan hemen sonra `X` veya `H` tuşuna basabilirsiniz (`Esc` veya 2.5 saniye sonunda otomatik iptal olur).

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
* HTML Viewer önizleme önbelleği `%LocalAppData%\Shortcut\WebView2` klasöründe tutulur.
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
│   └── ClipboardHelper.cs           # Kilit çakışmalarına karşı yeniden denemeli pano yardımcısı
├── Tools/
│   ├── PasswordGenerator/           # Kriptografik şifre üretici aracı ve görünümü
│   ├── XmlViewer/                   # XXE korumalı XML ayrıştırıcı, ağaç ve XPath aracı
│   └── HtmlViewer/                  # HTML5 DOM ayrıştırıcı, CSS/JS/HTML beautifier ve WebView2 önizleme
├── UI/
│   ├── HubWindow.xaml(.cs)          # Sağ altta açılan aranabilir Shortcut Hub & hızlı ayarlar
│   ├── ToolWindowHost.xaml(.cs)     # Ekran ortasında açılan boyutlandırılabilir özel koyu pencere
│   ├── PopupHostWindow.xaml(.cs)    # Sağ alt köşe mini pano taşıyıcısı (TrayPopup araçları için)
│   ├── ChordHintWindow.xaml(.cs)    # Odağı çalmayan iki aşamalı kısayol ipucu çubuğu
│   ├── TrayIconManager.cs           # System Tray ikonu, bağlam menüsü ve Windows bildirimleri
│   └── AppIconProvider.cs           # Gömülü shortcut.ico kaynağını WPF ve WinForms'a sunar
├── App.xaml(.cs)                    # Tek örnek (Mutex) kontrolü, kayıtlar ve yaşam döngüsü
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
    public string DisplayName => "JSON Viewer";
    public string Subtitle => "Biçimlendirme, doğrulama ve ağaç görünümü";
    public string IconText => "{}";
    public string AccentHex => "#34D399";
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

Kayıt sonrasında araç otomatik olarak **Shortcut Hub** listesine, arama sonuçlarına, **System Tray** sağ tık menüsüne, global kısayol dinleyicisine ve (chord kullanıyorsa) **ChordHintWindow** ipucu çubuğuna dahil olur.

---

### Lisans

Bu proje kişisel kullanım ve açık kaynak paylaşım için geliştirilmiştir. İhtiyacınıza göre MIT veya tercih ettiğiniz bir lisans dosyası (`LICENSE`) ekleyebilirsiniz.

