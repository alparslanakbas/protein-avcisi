using System.Net;
using System.Text.Json;
using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Telegram;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>Telegram kanalının günlük mesajı: seçim, metin ve gönderim.</summary>
public class TelegramMesajiTests
{
    private static DealDto Indirim(int id, string ad, decimal fiyat, decimal olagan, decimal yuzde = 30,
        string marka = "ProteinOcean", string? satici = null, bool bayat = false, bool? stokta = true, int? kanonik = null) =>
        new(ProductId: id, ProductName: ad, ProductUrl: "https://example.com/p", ImageUrl: null, Category: "protein-tozu",
            Size: null, Flavor: null, ServingSizeGrams: null, ServingsPerPackage: null, Description: null,
            NutritionJson: null, ProteinPerServingGrams: null, BrandName: marka, CurrentPrice: fiyat,
            ReferencePrice: olagan, DiscountPercent: yuzde, StoreOldPrice: null, StoreDiscountPercent: null,
            ScrapedAt: DateTimeOffset.UtcNow, IsAtThirtyDayLow: false, IsStale: bayat, InStock: stokta,
            Seller: satici, CanonicalProductId: kanonik);

    private static readonly Dictionary<int, decimal> Bos = new();
    private static readonly Dictionary<int, int> BosGun = new();

    [Fact]
    public void Bayat_stoksuz_ve_kopya_satirlar_girmiyor()
    {
        var adaylar = new[]
        {
            Indirim(1, "Whey 2 kg", 1000, 1500, bayat: true),
            Indirim(2, "Kreatin 300 g", 400, 600, stokta: false),
            Indirim(3, "Whey Isolate 1 kg", 900, 1300),
            Indirim(4, "Whey Isolate 1 kg", 950, 1300, satici: "bayi.example"), // aynı ürün başka bayide
            Indirim(5, "Whey Isolate 1kg", 920, 1300, kanonik: 3),               // bayi kopyası
            Indirim(6, "BCAA 400 g", 300, 450, stokta: null),                     // stok bilinmiyor: giriyor
        };

        Assert.Equal(new[] { 3, 6 }, OneCikanIndirimler.Sec(adaylar, 5).Select(d => d.ProductId));
    }

    [Fact]
    public void Ayni_markada_ayni_fiyatli_tat_kopyasi_bir_kez_giriyor()
    {
        var adaylar = new[]
        {
            Indirim(1, "Protein Layer Beyaz Çikolata & Çilek", 1550, 2295, marka: "Multipower"),
            Indirim(2, "Protein Layer Karamel & Yerfıstığı", 1550, 2295, marka: "Multipower"),
            Indirim(3, "Protein Layer Karamel", 1550, 2295, marka: "Başka Marka"), // başka marka: giriyor
        };

        Assert.Equal(new[] { 1, 3 }, OneCikanIndirimler.Sec(adaylar, 5).Select(d => d.ProductId));
    }

    [Fact]
    public void Bugunku_fiyati_son_30_gunde_coktur_gorulen_girmiyor()
    {
        // 1: geçici zamdan sonra eski fiyata dönüş (ProteinOcean HIGH+, 13 Aralık); 2: üç gündür bu fiyatta;
        // 3: sınırda (6 gün); 4: geçmiş sayısı yok (yeni ürün): giriyor.
        var adaylar = new[] { Indirim(1, "HIGH+", 1499, 4399), Indirim(2, "Kreatin", 400, 600), Indirim(3, "BCAA", 300, 450), Indirim(4, "EAA", 500, 700) };
        var gun = new Dictionary<int, int> { [1] = 22, [2] = 3, [3] = OneCikanIndirimler.EnFazlaGorulduguGun };

        Assert.Equal(new[] { 2, 3, 4 }, OneCikanIndirimler.Sec(adaylar, 5, Bos, gun).Select(d => d.ProductId));
    }

    [Fact]
    public void Yakinda_paylasilan_yalniz_daha_da_ucuzladiysa_yeniden_giriyor()
    {
        var adaylar = new[] { Indirim(1, "Whey", 1000, 1500), Indirim(2, "Kreatin", 390, 600), Indirim(3, "BCAA", 300, 450) };
        var paylasilan = new Dictionary<int, decimal> { [1] = 1000, [2] = 400 };

        Assert.Equal(new[] { 2, 3 }, OneCikanIndirimler.Sec(adaylar, 5, paylasilan, BosGun).Select(d => d.ProductId));
    }

    [Fact]
    public void Adet_siniri_sitenin_sirasini_koruyor()
    {
        var adaylar = Enumerable.Range(1, 8).Select(i => Indirim(i, $"Ürün {i}", 100 + i, 200)).ToList();

        Assert.Equal(new[] { 1, 2, 3 }, OneCikanIndirimler.Sec(adaylar, 3).Select(d => d.ProductId));
    }

    [Fact]
    public void Bir_marka_listeyi_tek_basina_kaplamiyor()
    {
        // 26 Aralık: kanalın beş, bültenin altı ürünü de mağaza çapında %50 yapan Torq Nutrition'dı.
        var adaylar = Enumerable.Range(1, 6).Select(i => Indirim(i, $"Torq {i}", 100 + i, 2 * (100 + i), 50, "Torq Nutrition"))
            .Concat(Enumerable.Range(11, 4).Select(i => Indirim(i, $"Hiq {i}", 300 + i, 400 + i, 25, "HIQ")))
            .Append(Indirim(21, "Bcaa 400 g", 792, 990, 20, "Muscle Pump"))
            .Append(Indirim(31, "Whey", 900, 1000, 10, "Kingsize")).ToList();

        Assert.Equal(new[] { 1, 2, 11, 12, 21 }, OneCikanIndirimler.Sec(adaylar, 5).Select(d => d.ProductId));
        // Marka adının yazılışı sınırı aşmaya yetmiyor.
        Assert.Equal(new[] { 1, 2, 4 }, OneCikanIndirimler.Sec(
            [Indirim(1, "A", 1, 2, marka: "Hiq"), Indirim(2, "B", 2, 4, marka: "HİQ "), Indirim(3, "C", 3, 6, marka: "hiq"), Indirim(4, "D", 4, 8, marka: "Gnc")],
            3).Select(d => d.ProductId));
    }

    [Fact]
    public void Baska_marka_kalmadiysa_bos_yerlere_sinira_takilanlar_giriyor()
    {
        var adaylar = Enumerable.Range(1, 4).Select(i => Indirim(i, $"Torq {i}", 100 + i, 200, 50, "Torq Nutrition"))
            .Append(Indirim(11, "Milk Thistle", 487, 649, 25, "HIQ")).ToList();

        Assert.Equal(new[] { 1, 2, 11, 3, 4 }, OneCikanIndirimler.Sec(adaylar, 6).Select(d => d.ProductId));
        Assert.Equal(new[] { 1, 2, 11, 3 }, OneCikanIndirimler.Sec(adaylar, 4).Select(d => d.ProductId));
    }

    [Fact]
    public void Turkce_harfler_kodlanmiyor_yalniz_ozel_isaretler_kaciriliyor()
    {
        var mesaj = TelegramMesaji.Olustur(
            new[] { Indirim(1, "Pirinç Patlağı & Çikolata", 79, 129, marka: "Clean Powders") },
            new DateOnly(2026, 12, 13), "https://www.proteinavcisi.com.tr");

        Assert.Contains(">Clean Powders Pirinç Patlağı &amp; Çikolata</a>", mesaj);
        Assert.DoesNotContain("&#", mesaj);
    }

    [Fact]
    public void Mesaj_turkce_fiyat_izlenen_baglanti_ve_kacisli_ad_tasiyor()
    {
        var indirimler = new[]
        {
            Indirim(3139, "Creatine <Monohydrate> & Co", 552, 1039.2m, 46.88m, marka: "Grizzone"),
            Indirim(42, "ProteinOcean Whey 2 kg", 1499, 4399, 65.92m, satici: "supplementler.com"),
        };

        var mesaj = TelegramMesaji.Olustur(indirimler, new DateOnly(2026, 12, 13), "https://www.proteinavcisi.com.tr/");

        Assert.StartsWith("<b>Günün gerçek indirimleri</b> · 13 Aralık\n", mesaj);
        Assert.Contains("1. <a href=\"https://www.proteinavcisi.com.tr/urun/3139?utm_source=telegram\">Grizzone Creatine &lt;Monohydrate&gt; &amp; Co</a>\n", mesaj);
        // Telegram href içindeki &amp;'yi çözmüyor (13 Aralık'ta canlıda görüldü): bağlantılarda "&" olmamalı.
        Assert.All(System.Text.RegularExpressions.Regex.Matches(mesaj, "href=\"([^\"]*)\"").Select(m => m.Groups[1].Value),
            adres => Assert.DoesNotContain("&", adres));
        Assert.Contains("<b>552 TL</b> · olağan 1.039,20 TL · %47 düşük\n", mesaj);
        // Ad markayla başlıyorsa marka iki kez yazılmıyor; bayi satırında mağaza adı var.
        Assert.Contains(">ProteinOcean Whey 2 kg</a>\n", mesaj);
        Assert.Contains("<b>1.499 TL</b> · olağan 4.399 TL · %66 düşük · supplementler.com\n", mesaj);
        Assert.EndsWith(">proteinavcisi.com.tr</a>", mesaj);
        Assert.True(mesaj.Length < 4096, "Telegram'ın tek mesaj sınırı");
    }

    [Fact]
    public void WhatsApp_metni_duz_yildizli_ve_acik_adresli()
    {
        var metin = TelegramMesaji.WhatsApp(
            new[] { Indirim(3139, "Creatine *Mono*_hydrate & Co", 552, 1039.2m, 46.88m, marka: "Grizzone", satici: "supplementler.com") },
            new DateOnly(2026, 12, 13), "https://www.proteinavcisi.com.tr/");

        Assert.StartsWith("*Günün gerçek indirimleri* · 13 Aralık\n", metin);
        // Ürün adındaki biçim işaretleri sökülüyor; HTML kaçırma yok (WhatsApp düz metin).
        Assert.Contains("\n1. Grizzone Creatine Mono hydrate & Co\n*552 TL* · olağan 1.039,20 TL · %47 düşük · supplementler.com\n", metin);
        Assert.Contains("\nhttps://www.proteinavcisi.com.tr/urun/3139?utm_source=whatsapp\n", metin);
        Assert.EndsWith("Bütün gerçek indirimler: https://www.proteinavcisi.com.tr/?utm_source=whatsapp", metin);
        Assert.DoesNotContain("<", metin);
    }

    [Fact]
    public void Marka_oneki_turkce_buyuk_kucuk_harfle_taniniyor()
    {
        // Kültürsüz karşılaştırmada "İ" ile "i" eşleşmez ve marka iki kez yazılırdı.
        Assert.Equal("intense Whey", TelegramMesaji.UrunAdi(Indirim(1, "intense Whey", 100, 200, marka: "İntense")));
    }

    private sealed class Yakalayici(HttpStatusCode durum, string govde) : HttpMessageHandler
    {
        public Uri? Adres { get; private set; }
        public string? Govde { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Adres = request.RequestUri;
            Govde = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(durum) { Content = new StringContent(govde) };
        }
    }

    private static (TelegramGonderici Gonderici, Yakalayici Isleyici) Gonderici(HttpStatusCode durum, string govde)
    {
        var isleyici = new Yakalayici(durum, govde);
        var http = new HttpClient(isleyici) { BaseAddress = new Uri("https://api.telegram.org/") };
        var ayar = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Telegram:BotToken"] = "123456789:GIZLI-anahtar" })
            .Build();
        return (new TelegramGonderici(http, ayar), isleyici);
    }

    [Fact]
    public async Task Gonderim_anahtarli_adrese_HTML_ve_onizlemesiz_gidiyor()
    {
        var (gonderici, isleyici) = Gonderici(HttpStatusCode.OK, "{\"ok\":true}");

        await gonderici.GonderAsync("@proteinavcisi", "<b>x</b>", html: true, default);

        // Anahtardaki iki nokta adresi şemalı okutmasın ("bot123456789:" şema değil).
        Assert.Equal("https://api.telegram.org/bot123456789:GIZLI-anahtar/sendMessage", isleyici.Adres!.AbsoluteUri);
        using var json = JsonDocument.Parse(isleyici.Govde!);
        Assert.Equal("@proteinavcisi", json.RootElement.GetProperty("chat_id").GetString());
        Assert.Equal("HTML", json.RootElement.GetProperty("parse_mode").GetString());
        Assert.True(json.RootElement.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean());
    }

    [Fact]
    public async Task Duz_metin_ayristirma_kipi_olmadan_gidiyor()
    {
        // WhatsApp metni: yıldızlar Telegram'da biçime dönüşmesin, kopyalanınca aynen kalsın.
        var (gonderici, isleyici) = Gonderici(HttpStatusCode.OK, "{\"ok\":true}");

        await gonderici.GonderAsync("123456", "*552 TL*", html: false, default);

        using var json = JsonDocument.Parse(isleyici.Govde!);
        Assert.Equal("*552 TL*", json.RootElement.GetProperty("text").GetString());
        Assert.False(json.RootElement.TryGetProperty("parse_mode", out _));
    }

    [Fact]
    public async Task Telegram_reddedince_hata_anahtari_tasimiyor()
    {
        var (gonderici, _) = Gonderici(HttpStatusCode.Forbidden,
            "{\"ok\":false,\"error_code\":403,\"description\":\"Forbidden: bot is not a member of the channel chat\"}");

        var hata = await Assert.ThrowsAsync<TelegramHatasi>(() => gonderici.GonderAsync("@kanal", "x", html: true, default));

        Assert.Equal(403, hata.Durum);
        Assert.Contains("not a member", hata.Message);
        Assert.DoesNotContain("GIZLI", hata.Message);
    }
}

/// <summary>Paylaşım kaydının sorgusu gerçek PostgreSQL'de (gruplama ve en düşük fiyat).</summary>
public class TelegramVeritabaniTests(TelegramVeritabani vt) : IClassFixture<TelegramVeritabani>
{
    [VeritabaniFact]
    public async Task Son_paylasilanlar_pencere_icindeki_en_dusuk_fiyati_veriyor()
    {
        await using var db = vt.Baglam();
        var simdi = DateTimeOffset.UtcNow;
        db.TelegramPaylasimlari.AddRange(
            new TelegramPaylasimi { ProductId = 1, Fiyat = 120, PaylasildiAt = simdi.AddDays(-2) },
            new TelegramPaylasimi { ProductId = 1, Fiyat = 100.5m, PaylasildiAt = simdi.AddDays(-1) },
            new TelegramPaylasimi { ProductId = 2, Fiyat = 50, PaylasildiAt = simdi.AddDays(-10) }); // pencere dışında
        await db.SaveChangesAsync();

        var sonuc = await TelegramGunlukIndirim.SonPaylasilanlarAsync(db, simdi.AddDays(-7), default);

        Assert.Equal(new Dictionary<int, decimal> { [1] = 100.5m }, sonuc);
    }

    [VeritabaniFact]
    public async Task Bugunku_fiyatin_goruldugu_gunler_gune_gore_sayiliyor()
    {
        await using var db = vt.Baglam();
        var marka = new Brand { Name = "Telegram Deneme", BaseUrl = "https://telegram.example" };
        var donen = new Product { Brand = marka, Name = "Zamdan dönen", Url = "https://telegram.example/a", LatestScrapedAt = DateTimeOffset.UtcNow };
        var yeni = new Product { Brand = marka, Name = "Yeni düşen", Url = "https://telegram.example/b", LatestScrapedAt = DateTimeOffset.UtcNow };
        db.Products.AddRange(donen, yeni);
        var bugun = new DateTimeOffset(DateTimeOffset.UtcNow.UtcDateTime.Date.AddHours(12), TimeSpan.Zero);
        for (var g = 0; g < 20; g++)
        {
            // Dönen: 20 günün 12'sinde 1.499, 8'inde 4.399; günde iki okuma (aynı gün bir kez sayılmalı).
            var fiyat = g is >= 4 and < 12 ? 4399m : 1499m;
            db.PriceHistories.Add(new PriceHistory { Product = donen, Price = fiyat, ScrapedAt = bugun.AddDays(-g) });
            db.PriceHistories.Add(new PriceHistory { Product = donen, Price = fiyat, ScrapedAt = bugun.AddDays(-g).AddHours(-6) });
            // Yeni: son 2 gün 400, öncesi 600.
            db.PriceHistories.Add(new PriceHistory { Product = yeni, Price = g < 2 ? 400m : 600m, ScrapedAt = bugun.AddDays(-g) });
        }
        // Pencere dışında kalan eski ucuz okuma sayılmamalı.
        db.PriceHistories.Add(new PriceHistory { Product = yeni, Price = 350m, ScrapedAt = bugun.AddDays(-40) });
        await db.SaveChangesAsync();

        static DealDto Aday(int id, decimal fiyat) => new(
            ProductId: id, ProductName: "x", ProductUrl: "https://telegram.example", ImageUrl: null, Category: null,
            Size: null, Flavor: null, ServingSizeGrams: null, ServingsPerPackage: null, Description: null,
            NutritionJson: null, ProteinPerServingGrams: null, BrandName: "Telegram Deneme", CurrentPrice: fiyat,
            ReferencePrice: fiyat * 2, DiscountPercent: 50, StoreOldPrice: null, StoreDiscountPercent: null,
            ScrapedAt: DateTimeOffset.UtcNow, IsAtThirtyDayLow: true);

        var gunler = await TelegramGunlukIndirim.BugunkuFiyatGunleriAsync(
            db, new[] { Aday(donen.Id, 1499), Aday(yeni.Id, 400) }, bugun.AddDays(-30), default);

        Assert.Equal(12, gunler[donen.Id]);
        Assert.Equal(2, gunler[yeni.Id]);
    }
}

public sealed class TelegramVeritabani : IAsyncLifetime
{
    public string? Baglanti { get; } = Turet(Environment.GetEnvironmentVariable("TEST_DB"));

    private static string? Turet(string? testDb)
    {
        if (string.IsNullOrEmpty(testDb))
            return null;
        var builder = new NpgsqlConnectionStringBuilder(testDb);
        builder.Database += "_telegram";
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

    public async Task DisposeAsync()
    {
        if (string.IsNullOrEmpty(Baglanti))
            return;
        await using var db = Baglam();
        await db.Database.EnsureDeletedAsync();
    }
}
