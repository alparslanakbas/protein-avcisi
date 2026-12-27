using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Images;
using Microsoft.Extensions.Options;

namespace IndirimTakip.Infrastructure.Tests;

// "Alma zamanı" işareti (27 Aralık 2026): fiyat özeti son 60 günün dibini yazıyor, kural AlmaZamani'da.
public partial class UrunListesiVeritabaniTests
{
    // Dönemler eskiden yeniye, her gün bir fiyat; sonuncusu bugün.
    private static Product Gecmisli(Brand marka, string ad, bool? stok, params (int Gun, decimal Fiyat)[] donemler)
    {
        decimal[] gunler = [.. donemler.SelectMany(d => Enumerable.Repeat(d.Fiyat, d.Gun))];
        var urun = Gecici(marka, ad, gunler[^1], boy: "1000 Gr", stok: stok);
        for (var i = 0; i < gunler.Length - 1; i++)
            urun.PriceHistories.Add(new PriceHistory { Price = gunler[i], ScrapedAt = DateTimeOffset.UtcNow.AddDays(-(gunler.Length - 1 - i)) });
        return urun;
    }

    [VeritabaniFact]
    public async Task Alma_zamani_isareti_yalnizca_altmis_gunun_dibindeki_gercek_indirimde()
    {
        var (a, b) = (GeciciMarka("Alma Markası"), GeciciMarka("Alma Markası B"));
        await GeciciUrunlerle(
        [
            Gecmisli(a, "Almalı Dipte", true, (70, 1000m), (3, 900m)),
            // Yetmiş gün önceki daha ucuz fiyat pencerenin dışında kalıyor; "… beri en düşük" rozeti bunda yok.
            Gecmisli(b, "Almalı Eskiden Daha Ucuz", null, (3, 850m), (70, 1000m), (3, 900m)),
            // 43 gün önce 850'ye satılmış: 30 günün dibi, 60 günün değil.
            Gecmisli(a, "Almalı Bir Buçuk Ay Önce Daha Ucuz", true, (30, 1000m), (3, 850m), (40, 1000m), (3, 900m)),
            Gecmisli(a, "Almalı Az İnmiş", true, (70, 1000m), (3, 950m)),
            Gecmisli(a, "Almalı Geçmişi Kısa", true, (40, 1000m), (3, 900m)),
            Gecmisli(a, "Almalı Tükenmiş", false, (70, 1000m), (3, 900m)),
            // Zam yapıp eski fiyatına dönmüş: 60 günün dibinde ama gerçek indirimde değil.
            Gecmisli(a, "Almalı Zamdan Dönen", true, (40, 900m), (25, 1300m), (3, 900m)),
        ], async servis =>
        {
            var liste = (await Getir(servis, null, null, "almalı", indirimli: false, sayfa: 1, boyut: 20)).Items;

            Assert.Equal(7, liste.Count);
            Assert.Equal(["Almalı Dipte", "Almalı Eskiden Daha Ucuz"],
                liste.Where(d => d.IsGoodTimeToBuy).Select(d => d.ProductName).Order(StringComparer.Ordinal));

            // Favoriler, ürün sayfası ve kilogram fiyatı listesi aynı kararı vermeli.
            var favoriler = (await servis.GetDealsByIdsAsync([.. liste.Select(d => d.ProductId)])).ToDictionary(d => d.ProductId);
            foreach (var urun in liste)
            {
                Assert.Equal(urun.IsGoodTimeToBuy, favoriler[urun.ProductId].IsGoodTimeToBuy);
                Assert.Equal(urun.IsGoodTimeToBuy, (await servis.GetProductByIdAsync(urun.ProductId))!.IsGoodTimeToBuy);
            }

            await using var db = veri.Baglam();
            var secilenler = await new ValuePicksQueryService(db, Options.Create(new AffiliateOptions()), new ProductImageOptions())
                .GetAsync("protein-tozu", null, 100);
            foreach (var secilen in secilenler.Items.Where(s => favoriler.ContainsKey(s.ProductId)))
                Assert.Equal(favoriler[secilen.ProductId].IsGoodTimeToBuy, secilen.IsGoodTimeToBuy);
            Assert.Contains(secilenler.Items, s => s.IsGoodTimeToBuy);
        });
    }
}
