using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Images;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndirimTakip.Infrastructure.Tests;

// /haftanin-avi: afiş botunun listesi, veritabanındaki bugünkü fiyatla birleşiyor (dosya okuma ve çizgi: HaftaninAviTests).
public partial class UrunListesiVeritabaniTests
{
    [VeritabaniFact]
    public async Task Haftanin_avi_afisin_sirasini_ve_bugunku_fiyati_veriyor()
    {
        var marka = GeciciMarka("Av Markası");
        var ucuzlayan = Gecmisli(marka, "Avlı Ucuzlayan", true, (70, 1000m), (15, 600m));
        var bayat = Gecici(marka, "Avlı Bayat", 500m, gunOnce: 5);
        await GeciciUrunlerle([bayat, ucuzlayan], async servis =>
        {
            var dizin = Directory.CreateTempSubdirectory("hafta");
            try
            {
                Directory.CreateDirectory(Path.Combine(dizin.FullName, "afis"));
                await File.WriteAllTextAsync(Path.Combine(dizin.FullName, HaftaninAviServisi.DosyaYolu), $$"""
                    {"gun":"2026-12-29","afis":"https://x/1-afis.jpg","urunler":[
                      {"id":{{ucuzlayan.Id}},"ad":"Av Ucuzlayan","fiyat":650,"gorsel":"https://x/a.webp"},
                      {"id":999999999,"ad":"Silinmiş Ürün","fiyat":1,"gorsel":null},
                      {"id":{{bayat.Id}},"ad":"Av Bayat","fiyat":500,"gorsel":null}]}
                    """);
                await using var db = veri.Baglam();

                var hafta = await new HaftaninAviServisi(servis, new PriceHistoryQueryService(db),
                    new ProductImageOptions { Dizin = dizin.FullName }, NullLogger<HaftaninAviServisi>.Instance).OkuAsync();

                Assert.NotNull(hafta);
                Assert.Equal([ucuzlayan.Id, bayat.Id], hafta.Urunler.Select(u => u.Urun.ProductId));
                var ilk = hafta.Urunler[0];
                Assert.Equal((650m, 600m, 1000m), (ilk.AfisFiyati, ilk.Urun.CurrentPrice, ilk.Urun.ReferencePrice));
                Assert.Equal((60, 2), (ilk.RafGunu, ilk.Raf.Count));
                Assert.Equal([new RafAdimi(0m, 1000m), new RafAdimi(0.75m, 600m)], ilk.Raf);
                Assert.Equal([false, true], hafta.Urunler.Select(u => u.Urun.IsStale));
            }
            finally
            {
                dizin.Delete(recursive: true);
            }
        });
    }
}
