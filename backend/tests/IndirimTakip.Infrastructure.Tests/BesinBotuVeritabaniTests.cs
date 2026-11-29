using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Catalog;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Besin botunun iş listesi ve yazma yolu, gerçek PostgreSQL'de. Sorgu Shopify ve
/// Supplementler adreslerini önek eşleşmesiyle (LIKE) dışarıda bırakıyor ve yazma
/// <c>ExecuteUpdate</c> ile kardeş satırlara gidiyor; ikisi de ancak gerçek veritabanında
/// sınanabilir.
/// </summary>
public class BesinBotuVeritabaniTests(BesinBotuVeritabani vt) : IClassFixture<BesinBotuVeritabani>
{
    // Canlı bir etiket (ProteinOcean whey, 30 g): 4×24,1 + 4×1,4 + 9×1,9 = 119,3 → 119 kcal.
    private static readonly ElleBesinIstegi Whey = new(30, 119, 24.1m, 1.4m, 1.9m, null, PaketPorsiyonSayisi: 30);

    [VeritabaniFact]
    public async Task Is_listesi_yalniz_botun_bakacagi_urunleri_tiklamaya_gore_veriyor()
    {
        await using var db = vt.Baglam();

        var adlar = await BesinBotuIsListesi.Sorgu(db, ["Hardline"]).Select(p => p.Name).ToListAsync();

        // Liste testi kendi ürünlerine bakıyor; yazma testleri "Yaz:" önekli ürünleri değiştiriyor.
        var listeUrunleri = adlar.Where(a => a.StartsWith("Liste:")).ToList();
        Assert.Equal(new[] { "Liste: çok tıklanan bayi", "Liste: ertelenmiş eski", "Liste: bayi", "Liste: detay bakılmış" }, listeUrunleri);
    }

    [VeritabaniFact]
    public async Task Arastirma_istenince_Shopify_ve_Supplementler_yalniz_arastirma_olarak_geliyor()
    {
        await using var db = vt.Baglam();

        var satirlar = await BesinBotuIsListesi.Sorgu(db, ["Hardline"], arastirmaDahil: true)
            .Where(p => p.Name.StartsWith("Liste:"))
            .Select(p => new { p.Name, p.Url })
            .ToListAsync();

        Assert.Equal(new[] { "Liste: Shopify", "Liste: Supplementler", "Liste: çok tıklanan bayi", "Liste: ertelenmiş eski", "Liste: bayi", "Liste: detay bakılmış" },
            satirlar.Select(s => s.Name));
        Assert.Equal(new[] { true, true, false, false, false, false }, satirlar.Select(s => BesinBotuIsListesi.YalnizArastirma(s.Url)));
    }

    [VeritabaniFact]
    public async Task Bot_tablosu_ayni_sayfanin_bos_satirlarina_kaynagiyla_yaziliyor()
    {
        await using var db = vt.Baglam();
        var hedef = await db.Products.SingleAsync(p => p.Name == "Yaz: bayi 1 kg");

        var sonuc = await new ManualProductDataService(db).BotBesinYazAsync(hedef.Id, Whey, "bot:metin https://bayi.example/whey", default);

        Assert.True(sonuc.Kabul, sonuc.Sebep);
        Assert.Equal(2, sonuc.GuncellenenSatir);
        await using var kontrol = vt.Baglam();
        var satirlar = await kontrol.Products.IgnoreQueryFilters()
            .Where(p => p.Name.StartsWith("Yaz: bayi")).OrderBy(p => p.Name).ToListAsync();
        var bos = satirlar.Where(p => p.Name != "Yaz: bayi elle").ToList();
        Assert.All(bos, p =>
        {
            Assert.NotNull(p.NutritionJson);
            Assert.Equal("bot:metin https://bayi.example/whey", p.NutritionSource);
            Assert.False(p.NutritionIsManual);
            Assert.Equal("yazıldı", p.NutritionBotNote);
            Assert.NotNull(p.NutritionBotCheckedAt);
            Assert.Equal(24.1m, p.ProteinPerServingGrams);
            Assert.Equal(30m, p.ServingSizeGrams);
        });
        // Paket porsiyonu yalnız istenen satıra: 500 g'lık kardeşin porsiyon sayısı başka.
        Assert.Equal(30, bos.Single(p => p.Name == "Yaz: bayi 1 kg").ServingsPerPackage);
        Assert.Null(bos.Single(p => p.Name == "Yaz: bayi 500 g").ServingsPerPackage);

        // Kişinin girdiği tablo bottan güvenilir: dokunulmuyor.
        var elle = satirlar.Single(p => p.Name == "Yaz: bayi elle");
        Assert.Equal("{\"Protein\":\"22 g\"}", elle.NutritionJson);
        Assert.Null(elle.NutritionSource);
    }

    [VeritabaniFact]
    public async Task Bot_etiket_boyle_yaziyor_istisnasini_kullanamiyor()
    {
        await using var db = vt.Baglam();
        var hedef = await db.Products.SingleAsync(p => p.Name == "Yaz: tutmayan");
        // 10 g protein ama 0 kcal (gerçek BCAA etiketi); kişi onaylayabilir, bot onaylayamaz.
        var istek = new ElleBesinIstegi(10, 0, 10, 0, 0, null, EtiketBoyleYaziyor: true);

        var sonuc = await new ManualProductDataService(db).BotBesinYazAsync(hedef.Id, istek, "bot:etiket https://bayi.example/e.png", default);

        Assert.False(sonuc.Kabul);
        Assert.Equal("enerji-tutmuyor", sonuc.Kod);
        await using var kontrol = vt.Baglam();
        var urun = await kontrol.Products.IgnoreQueryFilters().SingleAsync(p => p.Id == hedef.Id);
        Assert.Null(urun.NutritionJson);
        Assert.Null(urun.NutritionSource);
        Assert.StartsWith("reddedildi: enerji", urun.NutritionBotNote);
        Assert.NotNull(urun.NutritionBotCheckedAt);
    }

    [VeritabaniFact]
    public async Task Bulunamayan_urun_damgalaniyor_ve_listeden_cikiyor()
    {
        await using var db = vt.Baglam();
        var hedef = await db.Products.SingleAsync(p => p.Name == "Yaz: tablosuz");

        var sonuc = await new ManualProductDataService(db).BotBakildiIsaretleAsync(hedef.Id, "bulunamadı", default);

        Assert.True(sonuc.Kabul);
        await using var kontrol = vt.Baglam();
        var urun = await kontrol.Products.SingleAsync(p => p.Id == hedef.Id);
        Assert.Equal("bulunamadı", urun.NutritionBotNote);
        Assert.NotNull(urun.NutritionBotCheckedAt);
        Assert.DoesNotContain(hedef.Id, await BesinBotuIsListesi.Sorgu(kontrol, []).Select(p => p.Id).ToListAsync());
    }

    [VeritabaniFact]
    public async Task Elle_temizlenen_bot_tablosu_bota_geri_donmuyor()
    {
        await using var db = vt.Baglam();
        var hedef = await db.Products.SingleAsync(p => p.Name == "Yaz: temizlenecek");
        var veri = new ManualProductDataService(db);
        Assert.True((await veri.BotBesinYazAsync(hedef.Id, Whey, "bot:metin https://bayi.example/t", default)).Kabul);

        await veri.BesinTemizleAsync(hedef.Id, default);

        await using var kontrol = vt.Baglam();
        var urun = await kontrol.Products.SingleAsync(p => p.Id == hedef.Id);
        Assert.Null(urun.NutritionJson);
        Assert.Null(urun.NutritionSource);
        Assert.DoesNotContain(hedef.Id, await BesinBotuIsListesi.Sorgu(kontrol, []).Select(p => p.Id).ToListAsync());
    }
}

/// <summary>Kendi veritabanı (TEST_DB'nin adı + "_besinbotu"); diğer fikstürler kendi veritabanlarını silip kuruyor.</summary>
public sealed class BesinBotuVeritabani : IAsyncLifetime
{
    public string? Baglanti { get; } = Turet(Environment.GetEnvironmentVariable("TEST_DB"));

    private static string? Turet(string? testDb)
    {
        if (string.IsNullOrEmpty(testDb))
            return null;
        var builder = new NpgsqlConnectionStringBuilder(testDb);
        builder.Database += "_besinbotu";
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

        var hardline = new Brand { Name = "Hardline", BaseUrl = "https://www.hardline.example" };
        var bahs = new Brand { Name = "Bahs", BaseUrl = "https://www.bahsbar.com" };
        var bayiMarka = new Brand { Name = "Bayi Markası", BaseUrl = "https://bayi.example" };
        db.Brands.AddRange(hardline, bahs, bayiMarka);

        // Taramada bugün görülmüş (bayat olmayan) ürün.
        Product Urun(Brand marka, string ad, string adres, string? satici, int tik = 0) =>
            new() { Brand = marka, Name = ad, Url = adres, Seller = satici, ClickCount = tik, LatestScrapedAt = DateTimeOffset.UtcNow };

        var simdi = DateTimeOffset.UtcNow;
        db.Products.AddRange(
            // İş listesine GİRENLER (tıklamaya göre).
            Urun(bayiMarka, "Liste: bayi", "https://bayi.example/liste-1", "bayi.example", tik: 3),
            Urun(bayiMarka, "Liste: çok tıklanan bayi", "https://bayi.example/liste-2", "bayi.example", tik: 9),
            new Product { Brand = hardline, Name = "Liste: detay bakılmış", Url = "https://www.hardline.example/l3", NutritionCheckedAt = simdi, LatestScrapedAt = simdi },
            // GİRMEYENLER.
            new Product { Brand = bayiMarka, Name = "Liste: dolu", Url = "https://bayi.example/l4", Seller = "bayi.example", NutritionJson = "{\"Protein\":\"20 g\"}", LatestScrapedAt = simdi },
            new Product { Brand = bayiMarka, Name = "Liste: tablo yok kararı", Url = "https://bayi.example/l5", Seller = "bayi.example", NutritionIsManual = true, LatestScrapedAt = simdi },
            new Product { Brand = bayiMarka, Name = "Liste: bot bakmış", Url = "https://bayi.example/l6", Seller = "bayi.example", NutritionBotCheckedAt = simdi, LatestScrapedAt = simdi },
            // Üç gündür taranmıyor: sitede listelenmiyor (çok tıklansa da).
            new Product { Brand = bayiMarka, Name = "Liste: bayat", Url = "https://bayi.example/l10", Seller = "bayi.example", ClickCount = 99, LatestScrapedAt = simdi.AddDays(-3) },
            // Araştırması yapılamadığı için ertelenmiş: 20 saat sonra geri döner, daha önce dönmez.
            new Product { Brand = bayiMarka, Name = "Liste: ertelenmiş eski", Url = "https://bayi.example/l11", Seller = "bayi.example", ClickCount = 5, LatestScrapedAt = simdi,
                          NutritionBotCheckedAt = simdi.AddDays(-2), NutritionBotNote = "ertelendi: araştırma yapılamadı (hız sınırı)" },
            new Product { Brand = bayiMarka, Name = "Liste: ertelenmiş yeni", Url = "https://bayi.example/l12", Seller = "bayi.example", ClickCount = 7, LatestScrapedAt = simdi,
                          NutritionBotCheckedAt = simdi, NutritionBotNote = "ertelendi: araştırma yapılamadı (hız sınırı)" },
            Urun(bahs, "Liste: Shopify", "https://www.bahsbar.com/products/pea", null, tik: 50),
            Urun(bayiMarka, "Liste: Supplementler", "https://www.supplementler.com/urun/x", "supplementler.com", tik: 40),
            Urun(hardline, "Liste: detay bekliyor", "https://www.hardline.example/l9", null, tik: 30),
            // Yazma testleri: aynı sayfanın üç satırı (boylar), biri elle girilmiş.
            Urun(bayiMarka, "Yaz: bayi 1 kg", "https://bayi.example/whey?boy=1000", "bayi.example"),
            Urun(bayiMarka, "Yaz: bayi 500 g", "https://bayi.example/whey?boy=500", "bayi.example"),
            new Product
            {
                Brand = bayiMarka, Name = "Yaz: bayi elle", Url = "https://bayi.example/whey", Seller = "bayi.example",
                NutritionJson = "{\"Protein\":\"22 g\"}", NutritionIsManual = true,
            },
            Urun(bayiMarka, "Yaz: tutmayan", "https://bayi.example/bcaa", "bayi.example"),
            Urun(bayiMarka, "Yaz: tablosuz", "https://bayi.example/shaker", "bayi.example"),
            Urun(bayiMarka, "Yaz: temizlenecek", "https://bayi.example/temiz", "bayi.example"));
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
