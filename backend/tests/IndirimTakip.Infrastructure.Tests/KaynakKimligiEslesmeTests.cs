using IndirimTakip.Core.Entities;
using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Images;
using IndirimTakip.Infrastructure.Scraping;
using IndirimTakip.Infrastructure.Subscribers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Taramanın ürünü kaynak kimliğiyle (Shopify ürün kimliği) bulması, gerçek PostgreSQL'de. Sorgu adres
/// listesiyle kimlik listesini birlikte arıyor (<c>= ANY</c>); eşleşme kuralları da kaydın veritabanındaki
/// hâline bakıyor. Kiperin 23 Kasım 2026'da handle'ları değiştirince adresle eşleşme 60 kopya açmıştı.
/// Her test kendi markasında ve adreslerinde çalışıyor.
/// </summary>
public class KaynakKimligiEslesmeTests(KaynakKimligiVeritabani vt) : IClassFixture<KaynakKimligiVeritabani>
{
    private static ScrapedProduct Urun(string ad, string adres, string? kimlik, decimal fiyat = 100m) =>
        new(Name: ad, Url: adres, ImageUrl: null, Category: null, Price: fiyat, ExternalId: kimlik);

    private async Task<Product> Kaydet(string marka, string ad, string adres, string? kimlik)
    {
        await using var db = vt.Baglam();
        var brand = await db.Brands.FirstOrDefaultAsync(b => b.Name == marka)
                    ?? db.Brands.Add(new Brand { Name = marka, BaseUrl = "https://magaza.example" }).Entity;
        var urun = new Product { Brand = brand, Name = ad, Url = adres, ExternalId = kimlik, LatestScrapedAt = DateTimeOffset.UtcNow };
        urun.PriceHistories.Add(new PriceHistory { Price = 90m, ScrapedAt = DateTimeOffset.UtcNow.AddDays(-1) });
        db.Products.Add(urun);
        await db.SaveChangesAsync();
        return urun;
    }

    private async Task Tara(string marka, params ScrapedProduct[] urunler)
    {
        await using var db = vt.Baglam();
        var yapilandirma = new ConfigurationBuilder().Build();
        var servis = new ScrapeIngestionService(
            db,
            new ProductWatchNotifier(db, new GonderilmeyenEposta(), yapilandirma, new ProductImageOptions()),
            new IndexNowClient(new HttpClient(), yapilandirma, NullLogger<IndexNowClient>.Instance),
            yapilandirma,
            NullLogger<ScrapeIngestionService>.Instance);
        await servis.IngestAsync(new SahteKaynak(marka), urunler);
    }

    private async Task<List<Product>> MarkaUrunleri(string marka)
    {
        await using var db = vt.Baglam();
        return await db.Products.IgnoreQueryFilters().Include(p => p.PriceHistories)
            .Where(p => p.Brand!.Name == marka).OrderBy(p => p.Id).ToListAsync();
    }

    [VeritabaniFact]
    public async Task Handle_degisince_kayit_kimlikle_bulunuyor_adresi_guncelleniyor()
    {
        var eski = await Kaydet("Kimlik A", "Alpha Man", "https://magaza.example/products/alpha-man-120-kapsul-152-kpr", "shopify:1");

        await Tara("Kimlik A", Urun("Alpha Man", "https://magaza.example/products/alpha-man-120-kapsul", "shopify:1"));

        var u = Assert.Single(await MarkaUrunleri("Kimlik A"));
        Assert.Equal(eski.Id, u.Id);
        Assert.Equal("https://magaza.example/products/alpha-man-120-kapsul", u.Url);
        Assert.Equal(2, u.PriceHistories.Count);
    }

    [VeritabaniFact]
    public async Task Kimligi_olmayan_eski_kayit_adresle_bulunup_kimlik_kazaniyor()
    {
        var eski = await Kaydet("Kimlik B", "Kolajen", "https://magaza.example/products/kolajen", null);

        await Tara("Kimlik B", Urun("Kolajen", "https://magaza.example/products/kolajen", "shopify:2"));

        var u = Assert.Single(await MarkaUrunleri("Kimlik B"));
        Assert.Equal(eski.Id, u.Id);
        Assert.Equal("shopify:2", u.ExternalId);
    }

    // Servis sayısını ayrı alanda vermeyen kaynakta ürün adındaki beyan kaydediliyor (25 Aralık): ilk kayıtta da,
    // eski kaydın güncellenmesinde de. Kaynağın kendi alanı varsa o kazanıyor.
    [VeritabaniFact]
    public async Task Addaki_servis_sayisi_kaydediliyor()
    {
        await Kaydet("Servis A", "Kreatin 500 g", "https://magaza.example/products/kreatin", null);

        await Tara("Servis A",
            Urun("Kreatin 500 g, 100 Porsiyon", "https://magaza.example/products/kreatin", null),
            Urun("Mass Gainer 4000 gr 40 Servis", "https://magaza.example/products/gainer", null),
            Urun("Whey 900 gr 30 Servis", "https://magaza.example/products/whey", null) with { ServingsPerPackage = 36 },
            Urun("Whey 2300 Gr", "https://magaza.example/products/whey-2300", null));

        Assert.Equal([100, 40, 36, null], (await MarkaUrunleri("Servis A")).Select(p => p.ServingsPerPackage));

        // Etiketten elle girilen sayı, sonraki taramada adındaki sayıyla ezilmiyor.
        await using (var db = vt.Baglam())
            await db.Products.Where(p => p.Url == "https://magaza.example/products/gainer")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.ServingsPerPackage, 32).SetProperty(p => p.NutritionIsManual, true));
        await Tara("Servis A", Urun("Mass Gainer 4000 gr 40 Servis", "https://magaza.example/products/gainer", null));

        Assert.Equal([100, 32, 36, null], (await MarkaUrunleri("Servis A")).Select(p => p.ServingsPerPackage));
    }

    // Porsiyonu yalnız ürün sayfasında yazan mağazada onu detay işi bir kez okuyor; tarama boş değerle silmiyor.
    [VeritabaniFact]
    public async Task Detay_isinin_okudugu_porsiyon_taramada_silinmiyor()
    {
        const string adres = "https://magaza.example/products/kreatin-300";
        var urun = await Kaydet("Porsiyon A", "Kreatin 300 Gr", adres, null);
        await using (var db = vt.Baglam())
            await db.Products.Where(p => p.Id == urun.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ServingSizeGrams, 3m));

        await Tara("Porsiyon A", Urun("Kreatin 300 Gr", adres, null));
        Assert.Equal(3m, Assert.Single(await MarkaUrunleri("Porsiyon A")).ServingSizeGrams);

        // Kaynak kendisi verirse yenisi geçerli.
        await Tara("Porsiyon A", Urun("Kreatin 300 Gr", adres, null) with { ServingSizeGrams = 5m });
        Assert.Equal(5m, Assert.Single(await MarkaUrunleri("Porsiyon A")).ServingSizeGrams);
    }

    // Yiyecek biçimi kaynağın "protein tozu" demesini geçiyor, yöneticinin elle seçtiği kategoriyi geçmiyor.
    [VeritabaniFact]
    public async Task Taramada_yiyecek_kaynagin_kategorisinden_cikiyor_elle_secilen_kaliyor()
    {
        const string corba = "https://magaza.example/products/corba";
        const string puding = "https://magaza.example/products/puding";
        await Kaydet("Kategori A", "Proteinli Çorba Paketi", corba, null);
        await Kaydet("Kategori A", "Protein Pudding 500 Gr", puding, null);
        await using (var db = vt.Baglam())
        {
            await db.Products.Where(p => p.Url == corba || p.Url == puding).ExecuteUpdateAsync(s => s.SetProperty(p => p.Category, "protein-tozu"));
            await db.Products.Where(p => p.Url == puding).ExecuteUpdateAsync(s => s.SetProperty(p => p.CategoryIsManual, true));
        }

        await Tara("Kategori A",
            Urun("Proteinli Çorba Paketi", corba, null) with { Category = "protein-tozu" },
            Urun("Protein Pudding 500 Gr", puding, null) with { Category = "protein-tozu" });

        Assert.Equal(["saglikli-atistirmaliklar", "protein-tozu"], (await MarkaUrunleri("Kategori A")).Select(p => p.Category));
    }

    // Eski okuyucunun porsiyon diye yazdığı paket ağırlığı, kaynak porsiyon vermese de taramada siliniyor ve ürün sayfası
    // yeniden okunacaklar arasına dönüyor. Farklı ürünlerden oluşan setin de tek porsiyonu ve boyu yok.
    [VeritabaniFact]
    public async Task Paketle_tutmayan_porsiyon_ve_setin_porsiyonu_taramada_bosaliyor()
    {
        const string kreatin = "https://magaza.example/products/kreatin-255";
        const string gainerSeti = "https://magaza.example/products/gainer-seti";
        const string dogru = "https://magaza.example/products/kreatin-300";
        await Kaydet("Porsiyon B", "Creatine 255 Gr", kreatin, null);
        await Kaydet("Porsiyon B", "Mass Gainer 6000 gr + BCAA 480 gr Paketi", gainerSeti, null);
        await Kaydet("Porsiyon B", "Creatine 300 Gr", dogru, null);
        await using (var db = vt.Baglam())
        {
            await db.Products.Where(p => p.Url == kreatin).ExecuteUpdateAsync(s => s.SetProperty(p => p.ServingSizeGrams, 255m));
            await db.Products.Where(p => p.Url == gainerSeti).ExecuteUpdateAsync(s => s.SetProperty(p => p.ServingSizeGrams, 12.5m));
            await db.Products.Where(p => p.Url == dogru).ExecuteUpdateAsync(s => s.SetProperty(p => p.ServingSizeGrams, 3m));
            await db.Products.Where(p => p.Url == kreatin || p.Url == dogru)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.NutritionCheckedAt, DateTimeOffset.UtcNow.AddDays(-30)));
        }

        await Tara("Porsiyon B",
            Urun("Creatine 255 Gr", kreatin, null),
            Urun("Mass Gainer 6000 gr + BCAA 480 gr Paketi", gainerSeti, null),
            Urun("Creatine 300 Gr", dogru, null));

        var urunler = (await MarkaUrunleri("Porsiyon B")).OrderBy(p => p.Id).ToList();
        Assert.Equal([null, null, 3m], urunler.Select(p => p.ServingSizeGrams));
        Assert.Equal(["255 Gr", null, "300 Gr"], urunler.Select(p => p.Size));
        Assert.Null(urunler[0].NutritionCheckedAt);
        Assert.NotNull(urunler[2].NutritionCheckedAt);
    }

    // Bayi marka alanını "TREC NUTRİTİON" yapınca ikinci bir marka açılmıştı. Ürün sonraki taramada asıl markaya
    // dönüyor; ürünsüz kalan kayıt marka listesinden (marka dizini, site haritası, karşılaştırmalar) düşüyor.
    [VeritabaniFact]
    public async Task Ikinci_marka_kaydinin_urunu_asil_markaya_donuyor_bos_marka_listeden_dusuyor()
    {
        await Kaydet("Trec", "Trec Whey 100", "https://magaza.example/products/trec-whey", null);
        var ikinci = await Kaydet("TREC NUTRİTİON", "Trec Solid Mass", "https://magaza.example/products/trec-mass", null);

        await Tara("Bayi", Urun("Trec Solid Mass", "https://magaza.example/products/trec-mass", null) with { BrandName = "TREC NUTRİTİON" });

        Assert.Contains(await MarkaUrunleri("Trec"), p => p.Id == ikinci.Id && p.PriceHistories.Count == 2);
        await using var db = vt.Baglam();
        var markalar = (await new CatalogStatsQueryService(db).GetFilterOptionsAsync()).Brands;
        Assert.Contains("Trec", markalar);
        Assert.DoesNotContain("TREC NUTRİTİON", markalar);
    }

    // İki ürünün handle'ı takas edilirse her kayıt kendi ürününde kalıyor; adres eşleşmesi kazansaydı iki
    // ürünün fiyat geçmişi birbirine karışırdı.
    [VeritabaniFact]
    public async Task Handle_takasinda_her_kayit_kendi_urununde_kaliyor()
    {
        var a = await Kaydet("Kimlik C", "Ürün A", "https://magaza.example/products/a", "shopify:3");
        var b = await Kaydet("Kimlik C", "Ürün B", "https://magaza.example/products/b", "shopify:4");

        await Tara("Kimlik C",
            Urun("Ürün B", "https://magaza.example/products/a", "shopify:4"),
            Urun("Ürün A", "https://magaza.example/products/b", "shopify:3"));

        var urunler = await MarkaUrunleri("Kimlik C");
        Assert.Equal(2, urunler.Count);
        Assert.Equal("https://magaza.example/products/b", urunler.Single(p => p.Id == a.Id).Url);
        Assert.Equal("https://magaza.example/products/a", urunler.Single(p => p.Id == b.Id).Url);
        Assert.Equal("Ürün A", urunler.Single(p => p.Id == a.Id).Name);
    }

    // Eski adresi devralan ürün yeniyse, eski kaydı adresle kapamıyor (o kayıt kendi ürününe kimlikle
    // gidiyor); yeni ürün için yeni kayıt açılıyor. Sıra bilerek ters: yeni ürün önce geliyor.
    [VeritabaniFact]
    public async Task Eski_adresi_devralan_yeni_urun_eski_kaydi_almiyor()
    {
        var eski = await Kaydet("Kimlik D", "Eski Ürün", "https://magaza.example/products/x", "shopify:5");

        await Tara("Kimlik D",
            Urun("Yeni Ürün", "https://magaza.example/products/x", "shopify:6"),
            Urun("Eski Ürün", "https://magaza.example/products/x-yeni", "shopify:5"));

        var urunler = await MarkaUrunleri("Kimlik D");
        Assert.Equal(2, urunler.Count);
        Assert.Equal("https://magaza.example/products/x-yeni", urunler.Single(p => p.Id == eski.Id).Url);
        var yeni = urunler.Single(p => p.Id != eski.Id);
        Assert.Equal(("Yeni Ürün", "shopify:6"), (yeni.Name, yeni.ExternalId));
        Assert.Single(yeni.PriceHistories);
    }

    // Mağaza ürünü silip aynı adresle yeniden açtıysa (yeni kimlik, eski kimlik taramada yok) kayıt
    // adresle bulunuyor, geçmiş korunuyor, kimlik yenisiyle değişiyor.
    [VeritabaniFact]
    public async Task Ayni_adresle_yeniden_acilan_urun_eski_kayda_yaziliyor()
    {
        var eski = await Kaydet("Kimlik E", "Omega 3", "https://magaza.example/products/omega-3", "shopify:7");

        await Tara("Kimlik E", Urun("Omega 3", "https://magaza.example/products/omega-3", "shopify:8"));

        var u = Assert.Single(await MarkaUrunleri("Kimlik E"));
        Assert.Equal(eski.Id, u.Id);
        Assert.Equal("shopify:8", u.ExternalId);
        Assert.Equal(2, u.PriceHistories.Count);
    }

    // Aynı kimlik taramada iki kez gelirse kimlik kimseyi ayırt etmiyor: adres eşleşmesi eskisi gibi.
    [VeritabaniFact]
    public async Task Taramada_tekil_olmayan_kimlik_adres_eslesmesine_birakiliyor()
    {
        var eski = await Kaydet("Kimlik F", "Whey Çikolata", "https://magaza.example/products/whey?v=1", "shopify:9");

        await Tara("Kimlik F",
            Urun("Whey Çikolata", "https://magaza.example/products/whey?v=1", "shopify:9"),
            Urun("Whey Vanilya", "https://magaza.example/products/whey?v=2", "shopify:9"));

        var urunler = await MarkaUrunleri("Kimlik F");
        Assert.Equal(2, urunler.Count);
        Assert.Equal(2, urunler.Single(p => p.Id == eski.Id).PriceHistories.Count);
        Assert.Equal("https://magaza.example/products/whey?v=2", urunler.Single(p => p.Id != eski.Id).Url);
    }

    private sealed class SahteKaynak(string marka) : IBrandScraper
    {
        public string BrandName => marka;
        public string BaseUrl => "https://magaza.example";
        public Task<IReadOnlyList<ScrapedProduct>> ScrapeAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Bu testte kaynak taranmıyor; ürünler doğrudan veriliyor.");
    }

    private sealed class GonderilmeyenEposta : IEmailSender
    {
        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Bu testte e-posta gönderilmemeli.");
    }
}

/// <summary>Kendi veritabanı (TEST_DB'nin adı + "_kaynakkimligi"); diğer fikstürler kendi veritabanlarını silip kuruyor.</summary>
public sealed class KaynakKimligiVeritabani : IAsyncLifetime
{
    public string? Baglanti { get; } = Turet(Environment.GetEnvironmentVariable("TEST_DB"));

    private static string? Turet(string? testDb)
    {
        if (string.IsNullOrEmpty(testDb))
            return null;
        var builder = new NpgsqlConnectionStringBuilder(testDb);
        builder.Database += "_kaynakkimligi";
        return builder.ConnectionString;
    }

    public AppDbContext Baglam() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Baglanti).Options);

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Baglanti))
        {
            if (Environment.GetEnvironmentVariable("CI") == "true")
                throw new InvalidOperationException("CI'da TEST_DB tanımlı değil; veritabanı testleri koşamaz.");
            return;
        }

        var ad = new NpgsqlConnectionStringBuilder(Baglanti).Database ?? string.Empty;
        if (!ad.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"TEST_DB '{ad}' veritabanını gösteriyor; adında 'test' geçmeli.");

        await using var db = Baglam();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
