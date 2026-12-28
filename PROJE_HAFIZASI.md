# PROJE HAFIZASI — M3U Studio Pro
Son güncelleme: 2026-12-28 | Sürüm: v1.1.4 | Branch: main

## 1. Amaç
Büyük IPTV oynatma listelerini (`M3U`, `M3U8`, `Enigma2 .tv`, `SIPTV .txt`) yüksek hızla, Türkçe karakter kaybı olmadan ve donmadan düzenlemek için geliştirilmiş taşınabilir Windows masaüstü uygulaması (C-M3U Editor alternatifi). Geliştirici: Erol Dizdar (`https://www.eroldizdar.tr`).

## 2. Teknoloji ve Çalıştırma
- Teknoloji: C# / .NET 10 WPF (`net10.0-windows`), xUnit `2.9.3`
- Test: `dotnet test M3UStudio.sln -c Release` (18/18 test)
- Derleme: `dotnet build M3UStudio.sln -c Release --no-restore`
- Taşınabilir `.exe` üretimi: `powershell -ExecutionPolicy Bypass -File .\build-portable.ps1` -> `publish\M3UStudio.exe`

## 3. Dosya Haritası
| Dosya / Klasör | Görevi |
|---|---|
| `M3UStudio.sln` | Ana çözüm dosyası (Core, App, Tests) |
| `src/M3UStudio.Core/` | Modeller (`ChannelItem`, `PlaylistDocument`), IO (`PlaylistParser`, `PlaylistWriter`, `TurkishEncodingHelper`), servisler (`UndoRedoManager`, `LinkCheckerService`, `Enigma2FtpService`, `FindReplaceService`, `DuplicateFinderService`, `MediaPlayerService`, `PlaylistDownloaderService`, `AppSettingsService`, `ChannelOrderHelper`, `UpdateCheckerService`) |
| `src/M3UStudio.App/` | WPF arayüzü (`MainWindow`, `Themes/`, `Helpers/` — `ThemeManager`, `LocalizationManager`, `Views/` — 10 diyalog: `AboutDialog`, `MergePlaylistsDialog` vb.) |
| `tests/M3UStudio.Tests/` | 18 adet xUnit birim ve 60k kanal performans testi |
| `docs/web-tanitim/` | Blogger uyumlu HTML tanıtım yazısı ve 3 adet `.jpg` görsel |
| `publish/` | Self-contained tek dosya Windows x64 `.exe` sürümleri (`.gitignore` içinde) |

## 4. Alınan Kritik Kararlar
- Her kanala sabit `Guid Id` verildi — sıralama/kes/kopyala/yapıştır sonrası indeks kayması önlendi.
- `ChannelOrderHelper` ile yukarı/aşağı/en üste/en alta taşıma ve sürükle-bırak sıralama ayrıştırıldı; aktif sütun sıralaması varken taşıma yapılırsa sıralama önce otomatik kalıcılaştırılır.
- `DarkTheme.xaml` içinde WPF Aero2 beyaz-üstü-beyaz sorunlarını gidermek için `ToolTip`, `ComboBox`/`ComboBoxItem`, `TabItem`, `MenuItem` (4 rol), `ContextMenu`, `Separator` ve `ListBoxItem` için tam özel şablonlar tanımlandı; menü `ScrollViewer`ları `VerticalScrollBarVisibility="Auto"` yapıldı.
- WPF implicit `Style TargetType="Window">` türetilmiş sınıflara uygulanmadığı için 11/11 pencereye açık `DynamicResource` `Background`/`Foreground` eklendi ve `ThemeManager` içinde `DwmSetWindowAttribute` koyu başlık çubuğu + global `Window.Loaded` handler bağlandı.
- `LocalizationManager` ile `TR / EN` anlık dil geçişi, `UpdateCheckerService` ile GitHub Releases güncelleme kontrolü ve `MergePlaylistsDialog` ile çoklu liste birleştirme (tekrar URL atlama + dosya adını grup atama) eklendi.

## 5. Mevcut Durum
- Tamamlanan: `v1.1.4` — responsive açılış/panel gizleme, seçim/dahil çubuğu (`Esc`, `Space`), taşıma/sürükle-bırak/hızlı sıralama, çoklu liste birleştirme, `TR/EN` dil desteği, güncelleme kontrolü, tam koyu tema düzeltmeleri, 18/18 test, `publish\v1.1.4\M3UStudio.exe`.
- Yarım kalan: Yok.

## 6. Bilinen Sorunlar ve Yapılacaklar
- [ ] `DataGrid` sütun başlıkları ve bazı alt diyalogların (`SettingsDialog`, `FindReplaceDialog` vb.) tam `EN` çevirisi genişletilebilir.

## 7. Dikkat Edilecek Kurallar
- `publish\M3UStudio.exe` çalışırken üzerine yazma yapılamaz; yeniden derlemeden önce açık uygulama kapatılmalı veya ayrı alt klasöre (`publish\vX.Y.Z\`) derlenmeli.
- `DarkTheme.xaml` içinde `ComboBox`, `MenuItem`, `ToolTip`, `TabItem` gibi Aero2 kontrollerinde yalnızca `Background`/`Foreground` yeterli değildir; özel `ControlTemplate` korunmalıdır.
- `docs/web-tanitim/m3u-studio-pro-tanitim.html` Blogger beyaz zeminine göre ayarlıdır (`body` stili yok, kutu dışı metinler siyah, görsellerde `opacity: 1 !important`).
