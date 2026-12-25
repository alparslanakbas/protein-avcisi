using System.Net;
using System.Text;
using System.Text.Json;
using IndirimTakip.Infrastructure.Scraping.Hardline;

namespace IndirimTakip.Infrastructure.Tests;

// Mağaza 24 Aralık 2026'da yeni altyapıya geçti. Kartlar ve ayrıntı canlı yanıttan alındı (24 Aralık),
// okunmayan alanlar çıkarıldı.
public class HardlineScraperTests
{
    private const string IlkSayfa = """
        {"total":6,"hasMore":true,"products":[
          {"product_id":3714,"name":"Whey 3Matrix","subgroup_value":"908 Gr","variant_value":"Çikolata",
           "canonical_path":"whey-3-matrix-908gr-cikolata","image":"/image/cache/catalog/whey-3matrix-908-png-450x450.webp",
           "price_with_tax":3099,"special_with_tax":2634.15,"is_in_stock":true,"category_ids":[1,48,1046],
           "variant_attributes":[{"product_id":3714},{"product_id":3713},{"product_id":38830}]},
          {"product_id":39268,"name":"Cla One","subgroup_value":"45 Jel Kapsül","variant_value":"none",
           "canonical_path":"cla-one-45-kapsul","image":"/image/cache/catalog/cla-one-png-450x450.webp",
           "price_with_tax":339,"special_with_tax":null,"is_in_stock":true,"category_ids":[1,19],
           "variant_attributes":[{"product_id":39268}]},
          {"product_id":3846,"name":"Atlet","subgroup_value":null,"variant_value":"S Beden",
           "canonical_path":"atlet-maskotlu","image":"/image/cache/catalog/aksesuar/atlet.webp",
           "price_with_tax":679,"special_with_tax":577.15,"is_in_stock":false,"category_ids":[1,151]}
        ]}
        """;

    private const string SonSayfa = """
        {"total":6,"hasMore":false,"products":[
          {"product_id":39357,"name":"23.YIL AVANTAJ PAKETİ 1","subgroup_value":null,
           "canonical_path":"22-yil-avantaj-paketi-1","image":"/image/cache/catalog/paket-1-png-450x450.webp",
           "price_with_tax":2675,"special_with_tax":2279,"is_in_stock":false,"category_ids":[1]},
          {"product_id":39100,"name":"Hardline Academy Temel Bilimler Kitabı","subgroup_value":null,
           "canonical_path":"hardline-academy-temel-bilimler-kitabi","image":"/image/kitap.webp",
           "price_with_tax":399,"special_with_tax":339.16,"is_in_stock":true,"category_ids":[1,1029]}
        ]}
        """;

    private const string AyrintiJson = """
        {"product_id":3732,"serving_size":"30 gr",
         "description":"<p><strong>Amino Full</strong>&nbsp;peptid form amino asit formülüdür.</p><p> </p><p>Vitamin B6 içerir.*</p>",
         "usage_instructions":"Günde 1 porsiyon,\r\n 1 ölçek (30 g) su ile alınır.",
         "nutritional_values":[
           {"tur":"BDG","baslik":"Karbonhidrat/Carbohydrate","deger":"&lt;0.5 g"},
           {"tur":"BDG","baslik":"Protein/Protein","deger":"24.6 g"},
           {"tur":"ICR","baslik":"Gluten","deger":"x"},
           {"tur":"ETM","baslik":"PROTEIN","deger":"24.600 mg"},
           {"tur":"AAP","baslik":"Lösin/Leucine*","deger":"10720 mg"}]}
        """;

    private static HardlineScraper Scraper(Func<string, string?> yanit) =>
        new(new HttpClient(new AdreseGoreYanit(yanit)) { BaseAddress = new Uri("https://www.hardlinenutrition.com/") });

    private static string? Katalog(string yol) => yol switch
    {
        "/api/categories/1/full?page=1&fetch_limit=100" => IlkSayfa,
        "/api/categories/1/full?page=2&fetch_limit=100" => SonSayfa,
        _ => null,
    };

    // Ad ve adres eski sitedeki kayıtlarla aynı biçimde olmalı; değişirse 168 ürün kopya açılır.
    [Fact]
    public async Task Butun_sayfalar_okunuyor_aksesuar_ve_kitap_eleniyor()
    {
        var urunler = await Scraper(Katalog).ScrapeAsync();

        Assert.Equal(["Whey 3Matrix 908 Gr", "Cla One 45 Jel Kapsül", "23.YIL AVANTAJ PAKETİ 1"], urunler.Select(u => u.Name));
        Assert.Equal("https://www.hardlinenutrition.com/whey-3-matrix-908gr-cikolata", urunler[0].Url);
        Assert.Equal("https://www.hardlinenutrition.com/image/cache/catalog/whey-3matrix-908-png-450x450.webp", urunler[0].ImageUrl);
        Assert.Equal([true, true, false], urunler.Select(u => u.InStock));
    }

    [Fact]
    public async Task Indirim_yoksa_liste_fiyati_okunuyor_eski_fiyat_bos_kaliyor()
    {
        var urunler = await Scraper(Katalog).ScrapeAsync();

        Assert.Equal((2634.15m, 3099m), (urunler[0].Price, urunler[0].StoreOldPrice));
        Assert.Equal((339m, (decimal?)null), (urunler[1].Price, urunler[1].StoreOldPrice));
    }

    // Kartın hangi aromaya bağlandığını mağaza değiştiriyor (24 Aralık'ta 10 üründe değişmişti);
    // kimlik aynı kalmalı, yoksa ürün geçmişsiz kopya olarak yeniden açılır.
    [Fact]
    public async Task Kimlik_one_cikan_aromaya_bagli_degil()
    {
        var baskaAroma = IlkSayfa
            .Replace("\"product_id\":3714,\"name\"", "\"product_id\":38830,\"name\"")
            .Replace("whey-3-matrix-908gr-cikolata", "whey-3matrix-908gr-limon-cheesecake");

        var once = await Scraper(Katalog).ScrapeAsync();
        var sonra = await Scraper(yol => yol.Contains("page=1&") ? baskaAroma : Katalog(yol)).ScrapeAsync();

        Assert.NotEqual(once[0].Url, sonra[0].Url);
        Assert.Equal("hardline:3713", once[0].ExternalId);
        Assert.Equal(once[0].ExternalId, sonra[0].ExternalId);
    }

    [Fact]
    public async Task Bos_katalog_hata_sayiliyor()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Scraper(_ => """{"total":0,"hasMore":false,"products":[]}""").ScrapeAsync());
    }

    [Fact]
    public async Task Ayrinti_porsiyon_tablosunu_aliyor_amino_asit_dagilimini_almiyor()
    {
        var ayrinti = await Scraper(yol => yol switch
        {
            "/amino-full-300-tablet" => """<script id="__NUXT_DATA__">[{"product_3732_g5":4}]</script>""",
            "/api/products/3732" => AyrintiJson,
            _ => null,
        }).FetchDetailsAsync("https://www.hardlinenutrition.com/amino-full-300-tablet");

        var besin = JsonSerializer.Deserialize<Dictionary<string, string>>(ayrinti.NutritionJson!)!;
        Assert.Equal(["Karbonhidrat/Carbohydrate", "Protein"], besin.Keys);
        Assert.Equal("<0.5 g", besin["Karbonhidrat/Carbohydrate"]);
        Assert.Equal((24.6m, 30m), (ayrinti.ProteinPerServingGrams, ayrinti.ServingSizeGrams));
        Assert.Equal(
            "Amino Full peptid form amino asit formülüdür.\n\nVitamin B6 içerir.*\n\nNasıl kullanılır: Günde 1 porsiyon, 1 ölçek (30 g) su ile alınır.",
            ayrinti.Description);
    }

    [Fact]
    public async Task Pakette_urun_adi_kendi_paragrafinin_basina_geliyor()
    {
        const string paket = """
            {"product_id":39357,"serving_size":null,"usage_instructions":null,"nutritional_values":[],
             "description":"<div class=\"bundle-item-description\"><h3>ZMA</h3><p style=\"margin:0cm\"><span>Magnezyum ve çinko.</span></p> </div><br><br><div class=\"bundle-item-description\"><h3>Omega 3</h3><p>160 kapsül.</p></div>"}
            """;

        var ayrinti = await Scraper(yol => yol.StartsWith("/api/") ? paket : "\"product_39357_g5\"")
            .FetchDetailsAsync("https://www.hardlinenutrition.com/22-yil-avantaj-paketi-1");

        Assert.Equal("ZMA: Magnezyum ve çinko.\n\nOmega 3: 160 kapsül.", ayrinti.Description);
        Assert.Null(ayrinti.NutritionJson);
        Assert.Null(ayrinti.ServingSizeGrams);
    }

    // Null dönmek ürünü "bakıldı" diye damgalatır ve bir daha denenmezdi.
    [Fact]
    public async Task Sayfada_kimlik_yoksa_hata()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Scraper(_ => "<html></html>").FetchDetailsAsync("https://www.hardlinenutrition.com/kaldirilan-urun"));
    }

    private sealed class AdreseGoreYanit(Func<string, string?> yanit) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(yanit(request.RequestUri!.PathAndQuery) is { } govde
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(govde, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
