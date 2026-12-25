using System.Net;
using System.Text;
using System.Text.Json;
using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure.Scraping.Hiq;

namespace IndirimTakip.Infrastructure.Tests;

// takehiq.com kataloğundaki gerçek tablo başlıkları (25 Aralık 2026, 123 ürün). Değerin hangi miktar için yazıldığını
// başlık söylüyor; hangi sütunun okunacağı da ondan çıkıyor.
public class HiqNutritionTests
{
    private static async Task<ScrapedProduct> Oku(string basliklar, string satirlar)
    {
        var govde = $"<div class=\"besin\"><table class=\"nutrition-table\"><tr>{basliklar}</tr>{satirlar}</table></div>";
        var json = JsonSerializer.Serialize(new
        {
            products = new[]
            {
                new
                {
                    id = 1L, title = "HIQ Test", handle = "hiq-test", body_html = govde, product_type = "", tags = Array.Empty<string>(),
                    images = Array.Empty<object>(),
                    variants = new[] { new { price = "100.00", compare_at_price = (string?)null, available = true } },
                },
            },
        });
        var istemci = new HttpClient(new SabitYanit(json)) { BaseAddress = new Uri("https://takehiq.com") };
        return Assert.Single(await new HiqScraper(istemci).ScrapeAsync());
    }

    private static Dictionary<string, string> Tablo(ScrapedProduct urun) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(urun.NutritionJson!)!;

    [Fact]
    public async Task TekSutunYuzGramsaPorsiyonSayilmiyor()
    {
        var urun = await Oku("<th>Bileşen</th><th>100 g</th>", "<tr><td>Protein</td><td>6.9 g</td></tr>");

        Assert.Null(urun.ServingSizeGrams);
        Assert.Null(urun.ProteinPerServingGrams);
        Assert.Equal("100 g başına", Tablo(urun)["Değerler"]);
        Assert.Equal("6.9 g", Tablo(urun)["Protein"]);
    }

    // Matcha latte: sondaki sütun günlük gereksinimin yüzdesi. "40%" okununca 30 g porsiyonda 40 g protein yazıyordu.
    [Fact]
    public async Task YuzdeSutunuMiktarSanilmiyor()
    {
        var urun = await Oku(
            "<th>Bileşen</th><th>100 g</th><th>30 g</th><th>%RI</th>",
            "<tr><td>Protein</td><td>66 g</td><td>20 g</td><td>40%</td></tr>");

        Assert.Equal(30m, urun.ServingSizeGrams);
        Assert.Equal(20m, urun.ProteinPerServingGrams);
        Assert.False(Tablo(urun).ContainsKey("Değerler"));
    }

    [Theory]
    [InlineData("<th>Bileşen</th><th>100 g</th><th>40 g</th>", "<tr><td>Protein</td><td>50 g</td><td>20 g</td></tr>", 40)]
    [InlineData("<th>Besin Öğesi</th><th>30 g</th>", "<tr><td>Protein</td><td>20 g</td></tr>", 30)]
    public async Task PorsiyonSutunuOkunuyor(string basliklar, string satirlar, int porsiyon)
    {
        var urun = await Oku(basliklar, satirlar);

        Assert.Equal(porsiyon, urun.ServingSizeGrams);
        Assert.Equal(20m, urun.ProteinPerServingGrams);
    }

    // İlk sayfada katalog, sonrakinde boş: tarayıcı 250'den az ürün görünce zaten duruyor.
    private sealed class SabitYanit(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage istek, CancellationToken iptal) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
