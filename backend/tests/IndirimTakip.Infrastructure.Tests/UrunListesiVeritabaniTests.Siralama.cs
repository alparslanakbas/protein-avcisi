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

    // On gün 1000 lira, sonra bugünkü fiyat.
    private static Product Dusen(Brand marka, string ad, decimal fiyat, bool? stok = true)
    {
        var urun = Gecici(marka, ad, fiyat, stok: stok);
        for (var gun = 1; gun <= 10; gun++)
            urun.PriceHistories.Add(new PriceHistory { Price = 1000m, ScrapedAt = DateTimeOffset.UtcNow.AddDays(-gun) });
        return urun;
    }

    // Sırayı biz seçtiğimizde liste bir öneri; stoğu bilinmeyen satılıyor sayılıyor.
    [VeritabaniFact]
    public async Task Satista_olmayan_urun_sirayi_biz_sectigimizde_sonda()
    {
        var marka = GeciciMarka("Stok Markası");
        await GeciciUrunlerle(
        [
            Dusen(marka, "Stoksal", 500m, stok: false),
            Dusen(marka, "Stoksal Var", 800m),
            Dusen(marka, "Stoksal Bilinmiyor", 900m, stok: null),
        ], async servis =>
        {
            async Task<IEnumerable<string>> Adlar(string? sira, string? arama) =>
                (await Getir(servis, sira, null, arama, indirimli: true, sayfa: 1, boyut: 100)).Items
                    .Where(d => d.BrandName == "Stok Markası").Select(d => d.ProductName);

            Assert.Equal(["Stoksal Var", "Stoksal Bilinmiyor", "Stoksal"], await Adlar(null, null));
            Assert.Equal(["Stoksal", "Stoksal Var", "Stoksal Bilinmiyor"], await Adlar("price_asc", null));
            // Aramada adı birebir tutan yine başta, gerisi kendi alaka grubunda.
            Assert.Equal(["Stoksal", "Stoksal Var", "Stoksal Bilinmiyor"], await Adlar(null, "stoksal"));
        });
    }

    // Aynı yorum sayısı aynı ürünün boyları demek: en ucuz boy tükendiyse yerine satışta olan geçiyor.
    [VeritabaniFact]
    public async Task One_cikan_seritte_satista_olmayan_urun_yok()
    {
        static Product Puanli(Product urun, int kisi)
        {
            (urun.RatingValue, urun.RatingCount) = (4.9m, kisi);
            return urun;
        }

        var (a, b) = (GeciciMarka("Şerit A"), GeciciMarka("Şerit B"));
        await GeciciUrunlerle(
        [
            Puanli(Gecici(a, "Şerit A 300 Gr", 100m, stok: false), 9000),
            Puanli(Gecici(a, "Şerit A 900 Gr", 300m), 9000),
            Puanli(Gecici(b, "Şerit B Tükendi", 100m, stok: false), 8000),
            Puanli(Gecici(b, "Şerit B Bilinmiyor", 100m, stok: null), 7000),
        ], async servis =>
            Assert.Equal(["Şerit A 900 Gr", "Şerit B Bilinmiyor"], (await servis.GetPreferredProductsAsync(10)).Select(d => d.ProductName)));
    }

    [VeritabaniFact]
    public async Task Yuzde_birden_az_dusus_indirim_sayilmiyor()
    {
        var marka = GeciciMarka("Kuruş Markası");
        await GeciciUrunlerle([Dusen(marka, "Bir Lira Düşen", 999m), Dusen(marka, "Yüzde Bir Düşen", 990m)], async servis =>
        {
            var liste = await Getir(servis, "price_desc", null, "düşen", indirimli: false, sayfa: 1, boyut: 10);

            Assert.Equal([(999m, 999m), (990m, 1000m)], liste.Items.Select(d => (d.CurrentPrice, d.ReferencePrice)));
        });
    }
}
