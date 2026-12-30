# Toprak Executor

Windows (x64) için **.NET Framework 4.7.2** WinForms tabanlı, **Orion Module** köprüsünü kullanan modern, taşınabilir (universal) Lua/Luau executor arayüzü.

## Özellikler

- **Modern Koyu Arayüz (`Form2`) + Klasik Menü (`Form1`)**: Çoklu sekme desteği, sürükle-bırak dosya açma, dahili script tarayıcısı ve canlı durum göstergesi.
- **64 MB Script & Büyük Dosya Bellek Modu**: Büyük script dosyalarını arayüzü dondurmadan bellek tamponu üzerinden yükler ve çalıştırır.
- **Universal / Taşınabilir Yapı**: Hiçbir sabit disk veya kullanıcı yolu (`C:\Users\...`, `D:\...`) içermez; `Module.dll` ve `Scripts/` klasörünü çalıştırıldığı dizinden otomatik bulur.
- **Çoklu Bağlantı Katmanı (`OrionBridge`)**:
  1. Orion HTTP Bridge (`127.0.0.1:6970..6984`)
  2. Legacy TCP Kanalı (`127.0.0.1:6969`)
  3. Harici x64 `Module.dll` yükleyici yedeği
- **Opsiyonel RP2040-Zero Donanım Desteği (`Rp2040Bridge`)**: CircuitPython USB HID + WS2812 RGB LED ile durum senkronizasyonu ve donanımsal **HW Anti-AFK** modu.

---

## Gereksinimler

- **İşletim Sistemi:** Windows 10 / Windows 11 (x64)
- **Çalışma Zamanı:** [.NET Framework 4.7.2](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net472) (Windows 10/11'de varsayılan olarak kuruludur)
- **Hedef İstemci:** Roblox Player (x64)

---

## Nasıl Kurulur?

### Yöntem 1: Hazır Sürüm (Önerilen)

1. Sağdaki **[Releases](../../releases)** sayfasından en son `.zip` paketini indirin.
2. Arşivi bilgisayarınızda istediğiniz bir klasöre çıkarın (ör. `C:\toprak-executor\`).
   > Klasör içinde `toprak executor.exe` ve `Module.dll` dosyalarının yan yana olduğundan emin olun.
3. Antivirüs uyarısı çıkarsa çalıştıracağınız klasörü dışlamalara (exclusion) ekleyin.
4. `toprak executor.exe` dosyasını çalıştırın.

### Yöntem 2: Kaynak Koddan Derleme

Visual Studio 2022+ veya MSBuild ile kendiniz derlemek için:

```powershell
git clone https://github.com/trikoliban/toprak-executor.git
cd toprak-executor
msbuild "toprak executor.csproj" /p:Configuration=Release /t:Build
```

Derleme tamamlandığında çalıştırılabilir dosyalar `bin\Release\` klasöründe oluşur (`Module.dll` otomatik olarak çıktı klasörüne kopyalanır).

---

## Nasıl Kullanılır?

1. **Roblox'u açın** ve bir oyuna girin.
2. **Toprak Executor**'ı başlatın.
3. Sağ alttaki **Bağlan (Attach)** butonuna tıklayın (`Durum: Bağlı` ve yeşil nokta görünene kadar bekleyin).
4. Sol paneldeki **Scripts** listesinden bir scripte çift tıklayın veya kendi Lua/Luau kodunuzu editöre yapıştırın.
5. **Çalıştır (Execute)** butonuna basın (veya `F5` kısayolunu kullanın).

### Klavye Kısayolları

| Kısayol | İşlev |
| --- | --- |
| `F5` | Aktif sekmedeki scripti çalıştır |
| `Ctrl + O` | Dosyadan script aç |
| `Ctrl + S` | Aktif scripti kaydet |
| `Ctrl + T` | Yeni sekme aç |

### Opsiyonel: RP2040-Zero (HW Anti-AFK)

- CircuitPython yüklü bir **Waveshare RP2040-Zero** kartınız varsa bilgisayara takmanız yeterlidir.
- Uygulama açılışta `PING` / `PONG:RP2040-TE` el sıkışması ile COM portunu otomatik bulur.
- Sol menü altındaki **HW Anti-AFK** butonu ile donanımsal USB HID Anti-AFK özelliğini açıp kapatabilirsiniz.

---

## Proje Yapısı

```text
├── Program.cs              # Uygulama giriş noktası (Form2 başlatır)
├── Form2.cs                # Modern koyu arayüz, sekmeler ve aksiyonlar
├── Form1.cs                # Klasik alternatif menü
├── OrionBridge.cs          # Orion HTTP/TCP köprüsü ve DLL çözümleyici
├── Rp2040Bridge.cs         # Opsiyonel RP2040-Zero seri port köprüsü
├── Module.dll              # Orion native x64 modülü
├── bin/Orion/Scripts/      # Dahili hazır Lua scriptleri
└── toprak executor.csproj  # .NET Framework 4.7.2 proje dosyası
```
