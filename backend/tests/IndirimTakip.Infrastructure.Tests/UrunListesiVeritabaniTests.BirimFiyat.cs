using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndirimTakip.Infrastructure.Tests;

// Servis ve gram fiyatı tabloları ile en yakın alternatifler, gerçek PostgreSQL'de (25 Aralık 2026). Kuralları gerçek
// kategorilere bağlı, o yüzden ürünler ortak kataloğa kalıcı eklenmiyor: her test kendininkini ekleyip siliyor.
public partial class UrunListesiVeritabaniTests
{
    private static int _geciciSira;

    private static Brand GeciciMarka(string ad, bool aktif = true) =>
        new() { Name = ad, BaseUrl = "https://gecici.example", IsActive = aktif };

    private static Product Gecici(
        Brand marka, string ad, decimal fiyat, string? kategori = "protein-tozu", string? boy = null,
        decimal? porsiyon = null, int? servis = null, bool? stok = true, int gunOnce = 0) =>
        new()
        {
            Brand = marka,
            Name = ad,
            Url = $"https://gecici.example/{++_geciciSira}",
            Category = kategori,
            Size = boy,
            ServingSizeGrams = porsiyon,
            ServingsPerPackage = servis,
            InStock = stok,
            PriceHistories = { new PriceHistory { Price = fiyat, ScrapedAt = DateTimeOffset.UtcNow.AddDays(-gunOnce).AddMinutes(-1) } },
        };

    private async Task GeciciUrunlerle(Product[] urunler, Func<DealsQueryService, Task> sinama)
    {
        await using var db = veri.Baglam();
        db.Products.AddRange(urunler);
        await db.SaveChangesAsync();
        try
        {
            await new PriceSummaryRefresher(db, NullLogger<PriceSummaryRefresher>.Instance).RefreshAsync();
            await sinama(Servis(db));
        }
        finally
        {
            // Ürünler ve fiyatları markayla birlikte siliniyor.
            db.Brands.RemoveRange(urunler.Select(u => u.Brand!).Distinct());
            await db.SaveChangesAsync();
        }
    }

    [VeritabaniFact]
    public async Task Servis_basi_liste_kategorinin_tamamini_en_ucuzdan_diziyor()
    {
        var (a, b) = (GeciciMarka("Servis Markası A"), GeciciMarka("Servis Markası B"));
        await GeciciUrunlerle(
        [
            Gecici(b, "Whey 450 Gr", 750m, boy: "450 Gr", porsiyon: 30m),
            Gecici(a, "Whey Çikolata 900 Gr", 900m, boy: "900 Gr", porsiyon: 30m, stok: false),
            Gecici(a, "Whey Vanilya 900 Gr", 900m, boy: "900 Gr", porsiyon: 30m),
            Gecici(b, "BEYAN EDİLEN PROTEİN", 1400m, servis: 40),
            Gecici(a, "Ucuz Whey 2000 Gr", 1600m, boy: "2000 Gr", porsiyon: 25m),
            Gecici(b, "Porsiyonu Bilinmeyen Whey 900 Gr", 1m, boy: "900 Gr"),
            Gecici(b, "Whey 1000 Gr + BCAA 500 Gr", 1m, boy: "1000 Gr", porsiyon: 25m),
            Gecici(b, "Collagen Powder 300 Gr", 1m, boy: "300 Gr", porsiyon: 10m),
            Gecici(b, "Bayat Whey 900 Gr", 1m, boy: "900 Gr", porsiyon: 30m, gunOnce: 5),
            Gecici(a, "En Ucuz Whey 1000 Gr", 100m, boy: "1000 Gr", porsiyon: 25m, stok: false),
        ], async servis =>
        {
            async Task<(IEnumerable<string> Adlar, int Toplam)> Liste(string[]? markalar, string? arama, int sayfa, int boyut)
            {
                var sonuc = await servis.GetBestValuePerServingAsync("protein-tozu", markalar, arama, sayfa, boyut);
                return (sonuc.Items.Select(d => d.ProductName), sonuc.TotalCount);
            }

            // Çikolata ve vanilya aynı ürün: tek satır, stokta olanı.
            var ilk = await Liste(null, null, 1, 3);
            Assert.Equal(["Ucuz Whey 2000 Gr", "Whey Vanilya 900 Gr", "BEYAN EDİLEN PROTEİN"], ilk.Adlar);
            Assert.Equal(5, ilk.Toplam);
            // Servisi en ucuz olan satışta değil: sonda.
            Assert.Equal(["Whey 450 Gr", "En Ucuz Whey 1000 Gr"], (await Liste(null, null, 2, 3)).Adlar);
            Assert.Empty((await Liste(null, null, 3, 3)).Adlar);

            Assert.Equal(["BEYAN EDİLEN PROTEİN", "Whey 450 Gr"], (await Liste(["Servis Markası B"], null, 1, 10)).Adlar);
            Assert.Equal(["BEYAN EDİLEN PROTEİN"], (await Liste(null, "beyan edilen", 1, 10)).Adlar);
            Assert.Equal(["Servis Markası A", "Servis Markası B"], await servis.GetBestValueBrandsAsync("protein-tozu"));
        });
    }

    [VeritabaniFact]
    public async Task Gram_basi_liste_takviyenin_butun_urunlerini_diziyor()
    {
        var (a, b) = (GeciciMarka("Gram Markası A"), GeciciMarka("Gram Markası B"));
        var gizli = Gecici(a, "Beta Alanin Gizli 300 Gr", 1m, "amino-asitler", "300 Gr");
        gizli.IsActive = false;
        await GeciciUrunlerle(
        [
            Gecici(a, "BETA ALANİNE 300 GR", 450m, "amino-asitler", "300 Gr"),
            // Boyu yok; porsiyon ve servis sayısı markanın kendi verisi.
            Gecici(b, "Beta Alanin Tozu", 300m, "amino-asitler", porsiyon: 3m, servis: 100, stok: false),
            Gecici(b, "Glutamin 500 Gr", 250m, "amino-asitler", "500 Gr"),
            Gecici(b, "Betain 500 Gr", 900m, kategori: null, boy: "500 Gr"),
            Gecici(b, "Beta Alanin 120 Kapsül", 1m, "amino-asitler", "120 Kapsül"),
            Gecici(b, "Beta Alanin Bayat 300 Gr", 1m, "amino-asitler", "300 Gr", gunOnce: 5),
            Gecici(GeciciMarka("Gram Gizli Marka", aktif: false), "Beta Alanin 300 Gr", 1m, "amino-asitler", "300 Gr"),
            gizli,
        ], async servis =>
        {
            async Task<IEnumerable<string>> Liste(string? kategori, params string[] terimler) =>
                (await servis.GetPricePerGramAsync(kategori, terimler)).Select(u => u.ProductName);

            // Tozun gramı daha ucuz ama satışta değil: sonda.
            Assert.Equal(["BETA ALANİNE 300 GR", "Beta Alanin Tozu"], await Liste("amino-asitler", "alanin"));
            Assert.Equal(["Glutamin 500 Gr", "BETA ALANİNE 300 GR", "Beta Alanin Tozu"], await Liste("amino-asitler", "alanin", "GLUTAMİN"));
            Assert.Equal(["Glutamin 500 Gr", "BETA ALANİNE 300 GR", "Beta Alanin Tozu"], await Liste("amino-asitler"));
            Assert.Equal(["Betain 500 Gr"], await Liste(null, "betain"));

            var tozu = (await servis.GetPricePerGramAsync("amino-asitler", ["alanin"]))[1];
            Assert.Equal(("Gram Markası B", 300m, 300m, false), (tozu.BrandName, tozu.PackageGrams, tozu.CurrentPrice, tozu.InStock));
        });
    }

    [VeritabaniFact]
    public async Task En_yakin_alternatifler_her_markadan_bir_urun_en_yakin_fiyat_once()
    {
        var (a, b, c, d) = (GeciciMarka("Yakın A"), GeciciMarka("Yakın B"), GeciciMarka("Yakın C"), GeciciMarka("Yakın D"));
        var urun = Gecici(a, "Whey A 1000 Gr", 10_000m);
        var kolajen = Gecici(GeciciMarka("Yakın E"), "Collagen E 300 Gr", 10_002m);
        var kategorisiz = Gecici(a, "Kategorisiz", 10_000m, kategori: null);
        await GeciciUrunlerle(
        [
            urun, kolajen, kategorisiz,
            Gecici(a, "Whey A 2000 Gr", 10_001m),
            Gecici(b, "Whey B Uzak", 10_100m),
            Gecici(b, "Whey B Yakın", 10_050m),
            Gecici(c, "Whey C", 9_700m),
            Gecici(d, "Whey D", 10_500m),
            Gecici(GeciciMarka("Yakın F"), "Whey F", 12_000m),
            Gecici(GeciciMarka("Yakın G"), "Whey G Tükendi", 10_001m, stok: false),
            Gecici(GeciciMarka("Yakın H"), "Whey H Bayat", 10_001m, gunOnce: 5),
            Gecici(GeciciMarka("Yakın I", aktif: false), "Whey I Gizli Marka", 10_001m),
            Gecici(GeciciMarka("Yakın J"), "Whey J + BCAA J", 10_004m),
        ], async servis =>
        {
            async Task<IEnumerable<string>> Alternatifler(int id) => (await servis.GetAlternativesAsync(id)).Select(x => x.ProductName);

            Assert.Equal(["Whey B Yakın", "Whey C", "Whey D"], await Alternatifler(urun.Id));
            // Kategoride duran başka ürün kendi türünden az örneği olduğu için kategorinin tamamıyla karşılaştırılıyor.
            Assert.Equal(["Whey A 2000 Gr", "Whey J + BCAA J", "Whey B Yakın"], await Alternatifler(kolajen.Id));
            Assert.Empty(await Alternatifler(kategorisiz.Id));
            Assert.Empty(await Alternatifler(999_999));

            // Kart fiyatı listelerin gösterdiğiyle aynı.
            Assert.All(await servis.GetAlternativesAsync(urun.Id), x => Assert.True(x.CurrentPrice is 10_050m or 9_700m or 10_500m));
        });
    }
}
