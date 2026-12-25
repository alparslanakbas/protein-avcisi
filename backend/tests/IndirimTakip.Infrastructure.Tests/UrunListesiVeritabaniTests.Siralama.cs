using IndirimTakip.Core.Entities;

namespace IndirimTakip.Infrastructure.Tests;

// Ziyaretçinin seçtiği sıra aramada da geçerli, yuvarlama kadar düşüş indirim değil (25 Aralık 2026).
public partial class UrunListesiVeritabaniTests
{
    // Ad uzunluğu alaka sırasında her ürünü ayırdığı için, arkasından gelen seçim hiç etki etmiyordu.
    [VeritabaniFact]
    public async Task Aramada_secilen_siralama_uygulaniyor()
    {
        var marka = GeciciMarka("Sıra Markası");
        await GeciciUrunlerle(
        [
            Gecici(marka, "Siralamaz", 300m),
            Gecici(marka, "Siralamaz Orta Ad", 100m),
            Gecici(marka, "Aromalı Siralamaz Uzun Ad", 200m),
        ], async servis =>
        {
            async Task<IEnumerable<decimal>> Fiyatlar(string? sira) =>
                (await Getir(servis, sira, null, "siralamaz", indirimli: false, sayfa: 1, boyut: 10)).Items.Select(d => d.CurrentPrice);

            // Seçim yoksa alaka: tam eşleşme, adı onunla başlayan, adında geçen.
            Assert.Equal([300m, 100m, 200m], await Fiyatlar(null));
            Assert.Equal([100m, 200m, 300m], await Fiyatlar("price_asc"));
            Assert.Equal([300m, 200m, 100m], await Fiyatlar("price_desc"));
            Assert.Equal([200m, 300m, 100m], await Fiyatlar("name_asc"));
            Assert.Equal([200m, 100m, 300m], await Fiyatlar("newest"));
        });
    }

    [VeritabaniFact]
    public async Task Yuzde_birden_az_dusus_indirim_sayilmiyor()
    {
        var marka = GeciciMarka("Kuruş Markası");
        Product Dusen(string ad, decimal fiyat)
        {
            var urun = Gecici(marka, ad, fiyat);
            for (var gun = 1; gun <= 10; gun++)
                urun.PriceHistories.Add(new PriceHistory { Price = 1000m, ScrapedAt = DateTimeOffset.UtcNow.AddDays(-gun) });
            return urun;
        }

        await GeciciUrunlerle([Dusen("Bir Lira Düşen", 999m), Dusen("Yüzde Bir Düşen", 990m)], async servis =>
        {
            var liste = await Getir(servis, "price_desc", null, "düşen", indirimli: false, sayfa: 1, boyut: 10);

            Assert.Equal([(999m, 999m), (990m, 1000m)], liste.Items.Select(d => (d.CurrentPrice, d.ReferencePrice)));
        });
    }
}
