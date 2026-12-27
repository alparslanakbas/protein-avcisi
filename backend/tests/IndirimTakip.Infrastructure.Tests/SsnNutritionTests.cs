using System.Net;
using System.Text.Json;
using IndirimTakip.Infrastructure.Scraping.Ssn;

namespace IndirimTakip.Infrastructure.Tests;

// ssnsports.com.tr'deki gerçek ürün sayfalarından (27 Aralık 2026) alınmış parçalar; yazı tipi etiketleri atıldı.
public class SsnNutritionTests
{
    private static string Sayfa(string beyan) => $"""
        <html><body><div class="block-content"><p><strong>BESİN ÖĞELERİ</strong></p>
        <p><font><span>{beyan}</span></font></p>
        <p><font><strong><span>Enerji</span></strong> <span>— 1455 kj / 343 kcal (%17)</span><br>
        <strong><span>Yağ</span></strong> <span>— 1,0 g (%1)</span><br>
        <strong><span>Karbonhidrat</span></strong> <span>— 73,6 g (%28)</span><br>
        <strong><span>Protein</span></strong> <span>— 9,8 g (%20)</span></font></p>
        </div></body></html>
        """;

    private static async Task<(Dictionary<string, string> Tablo, decimal? Protein)> Oku(string beyan)
    {
        var scraper = new SsnScraper(new HttpClient(new SabitYanitHandler(Sayfa(beyan)))
        {
            BaseAddress = new Uri("https://www.ssnsports.com.tr"),
        });
        var d = await scraper.FetchDetailsAsync("https://www.ssnsports.com.tr/x");
        return (JsonSerializer.Deserialize<Dictionary<string, string>>(d.NutritionJson!)!, d.ProteinPerServingGrams);
    }

    // İki cümle de Rice Refuel'in sayfalarından: porsiyon 50 g, tablo 100 g için.
    [Theory]
    [InlineData("Porsiyon Büyüklüğü: 1 Ölçek / 50 g (Tablo değerleri 100 g = 2 porsiyon içindir)")]
    [InlineData("Porsiyon Büyüklüğü: 1 Ölçek / 50 g (Tabloda değerler 100 g = 2 porsiyon üzerinden verilmiştir)")]
    public async Task YuzGramIcinYazilmisTablo_PorsiyonSayilmiyor(string beyan)
    {
        var (tablo, protein) = await Oku(beyan);

        Assert.Equal("100 g başına", tablo["Değerler"]);
        Assert.Equal("9,8 g (%20)", tablo["Protein"]);
        Assert.Null(protein);
    }

    // 100 g'ın geçtiği ama tablonun porsiyon için olduğu gerçek cümleler.
    [Theory]
    [InlineData("Porsiyon Büyüklüğü: 1 Ölçek / 30 g")]
    [InlineData("Porsiyon Büyüklüğü: 2 Ölçek / 100 g (Porsiyon adedi: 50)")]
    [InlineData("AMİNO ASİT PROFİLİ (100 g peyniraltı suyu proteininde)")]
    [InlineData("(100 g'da: 418 kcal · 80,1 g protein · 6,0 g yağ · 11,0 g karbonhidrat)")]
    public async Task PorsiyonIcinYazilmisTablo_OlduguGibi(string beyan)
    {
        var (tablo, protein) = await Oku(beyan);

        Assert.False(tablo.ContainsKey("Değerler"));
        Assert.Equal(9.8m, protein);
    }

    private sealed class SabitYanitHandler(string html) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
    }
}
