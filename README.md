# PassDPI

Türkiye'de Discord erişim engelini aşmak için sürücüsüz, yönetici izni istemeyen Windows aracı.

> Yalnızca Discord için çalışır. Discord ile resmi bir bağlantısı yoktur.

## Özellikler

- Sürücü kurmaz, yönetici izni istemez
- Çalışan yöntemi açılışta kendisi bulur
- Yalnızca Discord adresleri programdan geçer, diğer siteler etkilenmez
- Şifreli DNS (DoH) kullanır
- Sağ alta küçülür, istenirse Windows ile arka planda başlar
- Kapanınca değiştirdiği ayarları geri alır

## Kullanım

1. **Releases** bölümünden exe'yi indir ve çalıştır.
2. **HAZIR** yazısını bekle.
3. Discord'u uygulamadan ya da tarayıcıdan aç.

Pencereyi küçültürsen program sağ altta çalışmaya devam eder. Çarpıya basarsan kapanır.

| Tuş | Ayar |
| --- | --- |
| **1** | Windows ile arka planda başlat |
| **2** | Tamamen gizli çalış: Windows ile başlar, sağ altta simgesi de görünmez |

Gizli çalışırken pencereyi geri getirmek için `PassDPI.exe` dosyasını yeniden aç. Oradan ayarı
değiştirebilir ya da çarpıya basıp programı kapatabilirsin.

## Kaspersky kullanıyorsan

Kaspersky şifreli bağlantıları taradığı için yöntemi bozabilir. Kaspersky'yi kapatma, yalnızca bu
programı **Güvenilir uygulamalar** bölümüne ekleyip **ağ trafiğini tarama** seçeneğini işaretle.

## Nasıl çalışır?

Program bilgisayarında yerel bir proxy açar. Bağlantının ilk paketindeki alan adını, engelleme
sisteminin (DPI) okuyamayacağı biçimde böler. Bağlantı uçtan uca şifreli kalır. Discord'un güncelleme
istekleri yerelde karşılanır ve gerçek sunucudan sertifikası doğrulanarak alınır.

Program açıkken şunları geçici olarak değiştirir:

- Windows'un otomatik proxy ayarı (`AutoConfigURL`)
- Discord'un `settings.json` dosyasındaki güncelleme adresi

## Bilinen sınırlar

- Türk Telekom VDSL hattında denendi, diğer sağlayıcılarda sonuç değişebilir.
- Sesli sohbet (UDP) bu programdan geçmez.
- Windows'ta zaten bir proxy ayarı varsa program ona dokunmaz ve çalışmaz.

## Lisans

[MIT](LICENSE) © 2026 Zylodux

## Derleme

.NET 10 SDK veya daha yenisi ile Visual Studio'nun **C++ ile masaüstü geliştirme** bileşeni gerekir.

```powershell
dotnet publish -c Release -o yayin
```
