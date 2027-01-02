using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Tests;

// Mağaza ürünün adresini değiştirince eski kayıt donuyor, yenisi aynı adla başka bir kimlikte açılıyor. Asıl sayfa
// hâlâ okunan kayıt olmalı; canonical, eski adresin cevabı ve sitemap aynı kararı vermeli (2 Ocak 2027: 43 güncel
// ürün asıl sayfa diye donmuş eski kaydı gösteriyordu).
public partial class UrunListesiVeritabaniTests
{
    [VeritabaniFact]
    public async Task Adresi_degisen_urunun_asil_sayfasi_hala_okunan_kaydi()
    {
        var marka = GeciciMarka("Taşınan Marka");
        Product Kayit(string ad, int okuma, int gunOnce = 0)
        {
            var urun = Gecici(marka, ad, 100m, gunOnce: gunOnce);
            for (var i = 1; i < okuma; i++)
                urun.PriceHistories.Add(new PriceHistory { Price = 100m, ScrapedAt = DateTimeOffset.UtcNow.AddDays(-gunOnce - i) });
            return urun;
        }
        var (eski, yeni, yeniKopya) = (Kayit("Taşınan", 20, gunOnce: 5), Kayit("Taşınan", 6), Kayit("Taşınan", 3));
        // Otuz günlük özeti kalmamış kayıt: yerine geçen varsa adresi yine ona gidiyor, yoksa sayfası yok.
        var (coktanTasinan, yenisi) = (Kayit("Çoktan Taşınan", 20, gunOnce: 40), Kayit("Çoktan Taşınan", 2));
        var coktanKalkan = Kayit("Çoktan Kalkan", 3, gunOnce: 40);
        var (kalkan, kalkanKopya) = (Kayit("Kalkan", 5, gunOnce: 5), Kayit("Kalkan", 3, gunOnce: 5));
        Product[] urunler = [eski, yeniKopya, yeni, coktanTasinan, yenisi, coktanKalkan, kalkan, kalkanKopya];

        await GeciciUrunlerle(urunler, async servis =>
        {
            async Task<(int, int?, bool)?> Cevap(Product istenen) =>
                await servis.GetProductByIdAsync(istenen.Id) is { } d ? (d.ProductId, d.CanonicalProductId, d.IsStale) : null;

            Assert.Equal((yeni.Id, null, false), await Cevap(eski));
            Assert.Equal((yeni.Id, null, false), await Cevap(yeni));
            Assert.Equal((yeniKopya.Id, yeni.Id, false), await Cevap(yeniKopya));
            Assert.Equal((yenisi.Id, null, false), await Cevap(coktanTasinan));
            Assert.Null(await Cevap(coktanKalkan));
            Assert.Equal((kalkan.Id, null, true), await Cevap(kalkan));
            Assert.Equal((kalkanKopya.Id, kalkan.Id, true), await Cevap(kalkanKopya));

            await using var db = veri.Baglam();
            var harita = await new CatalogStatsQueryService(db).GetSitemapEntriesAsync();
            Assert.Equal(
                [yeni.Id, yenisi.Id],
                harita.Select(s => s.Id).Where(id => urunler.Any(u => u.Id == id)).Order());
        });
    }
}
