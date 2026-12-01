# M3U Studio Pro

![M3U Studio Pro](docs/web-tanitim/images/hero-m3u-studio.jpg)

**M3U Studio Pro**, büyük IPTV oynatma listelerini (`M3U`, `M3U8`, `Enigma2 .tv`, `SIPTV .txt`) yüksek hızla, Türkçe karakter kaybı yaşamadan ve donmadan düzenlemek için **.NET 10 WPF** ile geliştirilmiş, kurulumsuz (taşınabilir) bir Windows masaüstü uygulamasıdır.

- **Geliştirici:** Erol Dizdar
- **Web Sitesi:** [https://www.eroldizdar.tr](https://www.eroldizdar.tr)
- **İndirme (Hazır Tek Dosya `.exe`):** [Releases (v1.0.0)](https://github.com/edizdar/M3U-Studio/releases/latest)

---

## Öne Çıkan Özellikler

- **Çoklu Format Desteği & Dönüştürme:** `.m3u`, `.m3u8`, Enigma2 Userbouquet (`.tv`) ve SIPTV/metin (`.txt`) dosyalarını okur, düzenler, birleştirir ve birbirine dönüştürür.
- **URL & Xtream Codes İçe Aktarma:** Doğrudan HTTP/HTTPS M3U bağlantısından veya Xtream Codes sunucu/kullanıcı/şifre bilgileriyle liste indirir.
- **Türkçe Karakter (UTF-8 / Windows-1254) ve Atomik Kayıt Güvenliği:** UTF-8 (BOM'lu/BOM'suz), UTF-16 ve eski Windows-1254 (Türkçe) dosyaları otomatik algılar. Kayıt sırasında geçici dosya + `.bak` yedeği ile dosya bozulmalarını önler.
- **Sağlam Ayrıştırıcı (Parser):** Tırnak içi virgülleri (`tvg-name`, `group-title`), `#EXTM3U` EPG başlıklarını (`url-tvg`), `#EXTGRP`, `#EXTVLCOPT` ve `#KODIPROP` satırlarını kaybetmeden korur.
- **60.000+ Kanalda Yüksek Performans:** Satır sanallaştırmalı (`VirtualizationMode="Recycling"`) tablo ve sabit `Guid` kimlikleri sayesinde sıralama, filtreleme, kes/kopyala/yapıştır ve toplu düzenleme işlemlerinde indeks kayması veya donma olmaz.
- **Tam Geri Al / İleri Al (`Ctrl+Z` / `Ctrl+Y`):** Ekleme, silme, kes/yapıştır, tekli/toplu düzenleme, grup yeniden adlandırma/birleştirme ve bul/değiştir işlemlerinin tamamı geri alınabilir.
- **Grup Yönetimi:** Sol panelden grup filtreleme, yeniden adlandırma, birleştirme, toplu dahil etme/hariç tutma, grup sırası değiştirme, tek grubu veya tüm grupları ayrı `.m3u` dosyaları olarak dışa aktarma.
- **Gelişmiş Link Kontrolü ve Açılmayanları Toplu Silme:** Arayüzü dondurmadan eşzamanlı HTTP/HTTPS (`GET ResponseHeadersRead`) ve RTSP/RTMP/MMS TCP taraması, Duraklat/Devam Et/Durdur kontrolü ve tek tıkla **Açılmayanları Sil** özelliği.
- **Akıcı Klavye Kullanımı:** Silme/kesme sonrası hemen alttaki satır otomatik seçilir ve aktif sütun sıralaması korunur.
- **Bul ve Değiştir (Önizlemeli & Regex):** Sütun bazlı değiştirme, önek/sonek ekleme, boşluk temizleme ve uygulamadan önce canlı önizleme.
- **Tekrar Eden Kanal Temizleyici & Liste Sağlık Raporu:** Normalize URL, birebir URL, kanal adı veya ad+grup eşleşmesiyle tekrarları temizler; hatalı/eksik satırları raporlar.
- **VLC Media Player & Enigma2 FTP Buket Yöneticisi:** Çift tıklama veya tek tuşla VLC'de tekli/çoklu oynatma; Enigma2 cihazlarına FTP ile seçili buket yükleme/silme, `bouquets.tv` güncelleme ve OpenWebif ile buket yenileme/GUI yeniden başlatma.
- **Koyu ve Açık Tema:** Tek tıkla tema değişimi ve taşınabilir `M3UStudio.settings.json` ayar dosyası.

---

## Kısayollar

| Kısayol | İşlem |
|---|---|
| `Ctrl+O` | Playlist dosyası aç |
| `Ctrl+S` / `Ctrl+Shift+S` | Kaydet / Farklı Kaydet |
| `Ctrl+N` | Yeni liste |
| `Ctrl+Z` / `Ctrl+Y` | Geri Al / İleri Al |
| `Ctrl+X` / `Ctrl+C` / `Ctrl+V` | Kes / Kopyala / Yapıştır |
| `Delete` | Seçili kanalları sil (sonraki satırı otomatik seçer) |
| `Ctrl+F` | Arama kutusuna odaklan |
| `Ctrl+H` | Bul ve Değiştir |

---

## Kaynak Koddan Derleme

Gereksinim: [.NET 10 SDK](https://dotnet.microsoft.com/) (Windows)

```powershell
# Testleri çalıştır
dotnet test M3UStudio.sln -c Release

# Taşınabilir tek dosya (.exe) üret -> publish\M3UStudio.exe
.\build-portable.ps1
```

---

## Yasal Uyarı

M3U Studio Pro yalnızca yerel/çevrimdışı bir oynatma listesi düzenleme aracıdır. Herhangi bir IPTV kanalı, yayın bağlantısı veya medya içeriği barındırmaz ve sağlamaz.

## Lisans

Bu proje [MIT Lisansı](LICENSE) altında lisanslanmıştır — © 2026 **Erol Dizdar** ([eroldizdar.tr](https://www.eroldizdar.tr)).
