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

    // Command Quadro Whey sayfasından (28 Aralık 2026): porsiyon tablosunun altında 100 g proteinin amino asit dağılımı var.
    // "Alanin 4992 mg" 30 g'lık porsiyonun satırı gibi yazılıyordu; porsiyonun kendi L-Alanin'i (300 mg) kalmalı.
    [Fact]
    public async Task YuzGramProteininAminoDagilimi_PorsiyonTablosunaGirmiyor()
    {
        const string sayfa = """
            <html><body><div class="block-content"><p>Porsiyon Büyüklüğü: 1 Ölçek / 30 g (Porsiyon adedi: 70)</p>
            <p><strong>Enerji</strong> — 488 kj / 115 kcal<br><strong>Yağ</strong> — 0,8 g — <strong>Doymuş Yağ</strong> — 0,5 g<br>
            <strong>Protein</strong> — 22,1 g · <strong>BCAA</strong> — 300 mg<br><strong>L-Alanin</strong> — 300 mg<br><strong>DigeZyme</strong> — 50 mg</p>
            <p>AMİNO ASİT PROFİLİ (100 g peyniraltı suyu proteininde)</p>
            <p>Lösin* (BCAA) — 12258 mg · Tirozin — 3204 mg · <strong>Alanin</strong> — 4992 mg · <strong>Arjinin</strong> — 2745 mg · Sistein — 1993 mg ·
            <strong>Glisin</strong> — 1722 mg · Histidin* — 1708 mg.</p>
            <p><strong>Tuz</strong> — 0,2 g</p></div></body></html>
            """;
        var scraper = new SsnScraper(new HttpClient(new SabitYanitHandler(sayfa)) { BaseAddress = new Uri("https://www.ssnsports.com.tr") });

        var d = await scraper.FetchDetailsAsync("https://www.ssnsports.com.tr/x");

        var tablo = JsonSerializer.Deserialize<Dictionary<string, string>>(d.NutritionJson!)!;
        Assert.Equal(["Enerji", "Yağ", "Doymuş Yağ", "Protein", "BCAA", "L-Alanin", "DigeZyme", "Tuz"], tablo.Keys);
        Assert.Equal("22,1 g", tablo["Protein"]);
        Assert.Equal("300 mg", tablo["L-Alanin"]);
        Assert.Equal(22.1m, d.ProteinPerServingGrams);
    }

    private sealed class SabitYanitHandler(string html) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
    }
}
