using System.Net;
using System.Text.Json;
using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure.Scraping.Kiperin;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndirimTakip.Infrastructure.Tests;

// Kiperin (kiperin.com, 5 Kasım 2026'dan beri Shopify) tabloyu ürün açıklamasının (body_html) içine
// koyuyor; tablo normal taramada products.json'dan okunuyor. Yapılar canlı katalogdan (5 Aralık 2026):
//   - kapsül/vitamin: "Etken Madde | Miktar | %BRD" ya da "İçerik | Miktar" (GNC ile aynı karar:
//     vitamin ürününde besin değerinin karşılığı porsiyon başına etken madde)
//   - kolajen tozu: "Bileşen | Miktar" içinde Enerji/Protein/Karbonhidrat/Yağ
//   - besin tablosu OLMAYANLAR: matcha "Bilgi | Değer", paketler "Ürün | İçerik Özeti"
public class KiperinNutritionTests
{
    private const string AlphaMan = """
        <h2>Kiperin Alpha Man Nedir?</h2><p>Bitki ekstreleri.</p>
        <table><tr><th>Etken Madde</th><th>Miktar</th><th>%BRD</th></tr>
        <tr><td>Çoban Çökerten (Tribulus) Ekstresi</td><td>400 mg</td><td>-</td></tr>
        <tr><td>Magnezyum</td><td>250 mg</td><td>-</td></tr></table>
        """;

    private const string ClassicCollagen = """
        <h2>Kiperin Classic Collagen Nedir?</h2>
        <table><tr><td>Bileşen</td><td>Miktar</td></tr>
        <tr><td>Enerji</td><td>36 kcal</td></tr><tr><td>Protein</td><td>9 g</td></tr>
        <tr><td>Kolajen Peptitleri</td><td>10 g</td></tr><tr><td>Karbonhidrat</td><td>0 g</td></tr>
        <tr><td>Toplam Yağ</td><td>0 g</td></tr></table>
        """;

    // Matcha saşe: tek tablosu besin değil, ürün bilgisi; "30 saşe" sayı içerdiği için besin süzgecinden
    // geçerdi.
    private const string MatchaBilgi = """
        <table style="width: 100%;"><tbody><tr><td><strong>Bilgi</strong></td><td><strong>Değer</strong></td></tr>
        <tr><td>Form</td><td>Toz</td></tr><tr><td>Paket</td><td>30 saşe, saşe başına 1 servis</td></tr></tbody></table>
        <p>Kullanım önerisi</p>
        """;

    private const string PaketOzeti = """
        <table><tr><th>Ürün</th><th>İçerik Özeti</th></tr>
        <tr><td>Lipozomal C Vitamini</td><td>500 mg C vitamini, lipozomal (kapsül)</td></tr>
        <tr><td>Kiperin Multivitamin</td><td>13 vitamin ve 6 mineral (kapsül)</td></tr></table>
        """;

    private static string Katalog(long kimlik, string govde) =>
        JsonSerializer.Serialize(new
        {
            products = new[]
            {
                new
                {
                    id = kimlik,
                    title = "Alpha Man | 120 Kapsül",
                    handle = "alpha-man-120-kapsul",
                    body_html = govde,
                    images = Array.Empty<object>(),
                    variants = new[] { new { price = "1299.00", compare_at_price = (string?)null, available = true } },
                    tags = Array.Empty<string>(),
                },
            },
        });

    private static async Task<ScrapedProduct> Tara(string govde, long kimlik = 10578351784219)
    {
        var istemci = new HttpClient(new SabitYanitHandler(Katalog(kimlik, govde))) { BaseAddress = new Uri("https://kiperin.com/") };
        var urunler = await new KiperinScraper(istemci, NullLogger<KiperinScraper>.Instance).ScrapeAsync();
        return Assert.Single(urunler);
    }

    private static Dictionary<string, string> Tablo(string? json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json!)!;

    // "%BRD" en sağdaki sütun ama yüzde; "Miktar" okunmalı, "-" değil.
    [Fact]
    public async Task EtkenMaddeTablosundaMiktarSutunuOkunuyor()
    {
        var u = await Tara(AlphaMan);

        var tablo = Tablo(u.NutritionJson);
        Assert.Equal("400 mg", tablo["Çoban Çökerten (Tribulus) Ekstresi"]);
        Assert.Equal("250 mg", tablo["Magnezyum"]);
        Assert.DoesNotContain("Etken Madde", tablo.Keys);
        // mg cinsinden etken madde protein sanılmamalı; başlık gram vermiyor.
        Assert.Null(u.ProteinPerServingGrams);
        Assert.Null(u.ServingSizeGrams);
    }

    [Fact]
    public async Task KolajenTozundaProteinOkunuyor()
    {
        var u = await Tara(ClassicCollagen);

        Assert.Equal("36 kcal", Tablo(u.NutritionJson)["Enerji"]);
        Assert.Equal(9m, u.ProteinPerServingGrams);
    }

    // Shopify ürün kimliği eşleşmeye gidiyor: handle değişse de kayıt bulunuyor.
    [Fact]
    public async Task ShopifyUrunKimligiTasiniyor()
    {
        var u = await Tara(AlphaMan);

        Assert.Equal("shopify:10578351784219", u.ExternalId);
        Assert.Equal("https://kiperin.com/products/alpha-man-120-kapsul", u.Url);
    }

    // Canlıda TUDCA, Urolithin A, Omega 3 gibi tabloların son satırı kutudaki adet; besin tablosuna
    // girmemeli, etken madde satırı kalmalı.
    [Theory]
    [InlineData("Kapsül Sayısı")]
    [InlineData("KAPSÜL SAYISI")]
    [InlineData("Softgel Sayısı")]
    public async Task KutudakiAdetSatiriTabloyaGirmiyor(string etiket)
    {
        var tudca = $"""
            <table><tr><td>Bileşen</td><td>Miktar</td></tr>
            <tr><td>TUDCA (Tauroursodeoksikolik Asit)</td><td>250 mg</td></tr>
            <tr><td>{etiket}</td><td>30</td></tr></table>
            """;

        var tablo = Tablo((await Tara(tudca)).NutritionJson);

        Assert.Equal("250 mg", tablo["TUDCA (Tauroursodeoksikolik Asit)"]);
        Assert.DoesNotContain(etiket, tablo.Keys);
        Assert.Single(tablo);
    }

    [Theory]
    [InlineData(MatchaBilgi)]
    [InlineData(PaketOzeti)]
    [InlineData("<p>Yüz serumu, günde iki kez uygulanır.</p>")]
    [InlineData("")]
    public async Task BesinTablosuOlmayanAciklamadaAlanlarBosKaliyor(string govde)
    {
        var u = await Tara(govde);

        Assert.Null(u.NutritionJson);
        Assert.Null(u.ProteinPerServingGrams);
        Assert.Null(u.ServingSizeGrams);
    }

    // Bilgi tablosu besin tablosunun önünde dursa da yalnız besin satırları okunuyor.
    [Fact]
    public async Task BilgiTablosuBesinTablosunaKarismiyor()
    {
        var tablo = Tablo((await Tara(MatchaBilgi + ClassicCollagen)).NutritionJson);

        Assert.Equal("9 g", tablo["Protein"]);
        Assert.DoesNotContain("Paket", tablo.Keys);
    }

    private sealed class SabitYanitHandler(string govde) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(govde) });
    }
}
