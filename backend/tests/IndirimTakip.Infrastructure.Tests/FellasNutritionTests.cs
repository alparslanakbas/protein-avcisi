using System.Net;
using System.Text.Json;
using IndirimTakip.Infrastructure.Scraping.Fellas;

namespace IndirimTakip.Infrastructure.Tests;

// fellasfoods.com.tr'deki gerçek ürün sayfalarından (2026-09-05) alınmış
// parçalar. Fellas'ta besin tablosu Shopify body_html'inde DEĞİL — kataloğun
// tamamı (123 ürün) tarandı, hiçbirinde yok; blok yalnızca ürün sayfasında
// basılıyor. Bu yüzden ayrı bir detay isteği gerekiyor.
public class FellasNutritionTests
{
    // "yaklaşık 10 porsiyondur" bilgisi OLAN biçim (fıstık/yulaf ezmesi gibi
    // çok porsiyonlu ürünler).
    private const string CokPorsiyonlu = """
        <html><body>
        <div class="nutrition-box">
          <h2>Besin Değerleri</h2>
          <p class="nutrition-info">Değerler 1 porsiyon (30 g) içindir. 1 paket (300 g) yaklaşık 10 porsiyondur.</p>
          <div class="nutrition-large">99.0 kcal</div>
          <div class="nutrition-row nutrition-bold"><span>Toplam Yağ</span><span>0.9 g</span></div>
          <div class="nutrition-row nutrition-sub"><span>Doymuş Yağ</span><span>0.2 g</span></div>
          <div class="nutrition-row nutrition-bold"><span>Toplam Karbonhidrat</span><span>19.0 g</span></div>
          <div class="nutrition-row nutrition-sub"><span>Diyet Lifi</span><span>3.3 g</span></div>
          <div class="nutrition-row nutrition-bold"><span>Protein</span><span>3.5 g</span></div>
        </div>
        </body></html>
        """;

    // Tek porsiyonluk ürün (bar): porsiyon SAYISI cümlede hiç geçmiyor.
    private const string TekPorsiyonluk = """
        <html><body>
        <div class="nutrition-box">
          <p class="nutrition-info">Bir tüketim birimi 1 pakettir. Değerler 1 paket (50 g) içindir.</p>
          <div class="nutrition-row nutrition-bold"><span>Protein</span><span>20 g</span></div>
        </div>
        </body></html>
        """;

    private static FellasScraper Scraper(string html) =>
        new(new HttpClient(new SabitYanitHandler(html)) { BaseAddress = new Uri("https://fellasfoods.com.tr") });

    [Fact]
    public async Task BesinSatirlariOkunuyor()
    {
        var d = await Scraper(CokPorsiyonlu).FetchDetailsAsync("https://fellasfoods.com.tr/products/x");

        var tablo = JsonSerializer.Deserialize<Dictionary<string, string>>(d.NutritionJson!)!;
        Assert.Equal("19.0 g", tablo["Toplam Karbonhidrat"]);
        Assert.Equal("3.5 g", tablo["Protein"]);
        Assert.Equal(3.5m, d.ProteinPerServingGrams);
    }

    [Fact]
    public async Task PorsiyonBuyuklugu_PaketDegil_PorsiyonOlarakOkunuyor()
    {
        var d = await Scraper(CokPorsiyonlu).FetchDetailsAsync("https://fellasfoods.com.tr/products/x");

        // Cümlede hem 30 g (porsiyon) hem 300 g (paket) geçiyor; porsiyon
        // olan alınmalı, yoksa servis başı fiyat on kat yanlış çıkardı.
        Assert.Equal(30m, d.ServingSizeGrams);
        Assert.Equal(10, d.ServingsPerPackage);
    }

    // Çoklu paketin sayfasında da cümle tek paketi anlatıyor (25 Aralık 2026, gerçek başlıklar).
    [Theory]
    [InlineData("Glutensiz Yulaf Ezmesi 300g | Fellas Foods", 10)]
    [InlineData("Glutensiz Yulaf Ezmesi 300g - 3&#39;lü Paket | Fellas Foods", 30)]
    [InlineData("Glutensiz Yulaf Ezmesi (300 g) x 3 Adet | Fellas Foods", 30)]
    [InlineData("Fellas Yulaf | Fellas Foods", 10)]
    public async Task CokluPaketteServisPaketSayisiylaCarpiliyor(string baslik, int beklenen)
    {
        var html = CokPorsiyonlu.Replace("<html>", $"<html><head><meta property=\"og:title\" content=\"{baslik}\"></head>");
        var d = await Scraper(html).FetchDetailsAsync("https://fellasfoods.com.tr/products/x");

        Assert.Equal(beklenen, d.ServingsPerPackage);
        Assert.Equal(30m, d.ServingSizeGrams);
    }

    // Mağaza paketi büyütünce og:title eski adla kalmış (canlıdaki ürünün gerçek iki başlığı).
    [Fact]
    public async Task PaketSayisiGorunenBasliktanOkunuyor()
    {
        var html = CokPorsiyonlu.Replace("<html>",
            "<html><head><meta property=\"og:title\" content=\"Glutensiz Yulaf Ezmesi 300g x 2 Adet | Glutensiz Kahvaltılık\"></head>"
            + "<h1 class=\"product__title h2\">  Glutensiz Yulaf Ezmesi (300 g) x 3 Adet  </h1>");
        var d = await Scraper(html).FetchDetailsAsync("https://fellasfoods.com.tr/products/x");

        Assert.Equal(30, d.ServingsPerPackage);
    }

    // ASIL TUZAK: cümle "Değerler 1 porsiyon…" diye başlıyor. Metindeki ilk
    // sayıyı alan genel bir okuyucu her üründe 1 servis derdi ve servis başı
    // fiyat paketin tamamına eşitlenirdi.
    [Fact]
    public async Task CumledekiIlkSayiPorsiyonSayisiSanilmiyor()
    {
        var d = await Scraper(TekPorsiyonluk).FetchDetailsAsync("https://fellasfoods.com.tr/products/y");

        Assert.Equal(50m, d.ServingSizeGrams);
        Assert.Null(d.ServingsPerPackage);
    }

    // Nohut cipsi, krema ve fıstık ezmesi sayfalarının gerçek cümlesi (25 Aralık 2026): 100 g porsiyon değil, tablonun
    // ölçüsü. Porsiyon sanılırsa 50 g'lık cipsten "1 servis" ve porsiyon başına 23 g protein çıkıyor.
    [Fact]
    public async Task YuzGramIcinYazilanTabloPorsiyonSayilmiyor()
    {
        var d = await Scraper("""
            <html><body>
              <p class="nutrition-info">Değerler 100 g içindir.</p>
              <div class="nutrition-row nutrition-bold"><span>Toplam Yağ</span><span>12.0 g</span></div>
              <div class="nutrition-row nutrition-bold"><span>Protein</span><span>23.0 g</span></div>
            </body></html>
            """).FetchDetailsAsync("https://fellasfoods.com.tr/products/nohut-cipsi");

        Assert.Null(d.ServingSizeGrams);
        Assert.Null(d.ProteinPerServingGrams);
        var tablo = JsonSerializer.Deserialize<Dictionary<string, string>>(d.NutritionJson!)!;
        Assert.Equal(["Değerler", "Toplam Yağ", "Protein"], tablo.Keys);
        Assert.Equal("100 g başına", tablo["Değerler"]);
    }

    // Çoklu paketler ve shaker gibi ürünlerde blok hiç basılmıyor — ölçüldü,
    // 12 üründe 4'ü böyle. Boş sonuç hata değil, uydurma veri üretilmiyor.
    [Fact]
    public async Task BesinBloguYoksaNullDonuyor()
    {
        var d = await Scraper("<html><body><div>Shaker 450ml</div></body></html>")
            .FetchDetailsAsync("https://fellasfoods.com.tr/products/shaker-450ml");

        Assert.Null(d.NutritionJson);
        Assert.Null(d.ServingSizeGrams);
        Assert.Null(d.ServingsPerPackage);
    }

    [Fact]
    public async Task AciklamaCekilmiyor()
    {
        var d = await Scraper(CokPorsiyonlu).FetchDetailsAsync("https://fellasfoods.com.tr/products/x");
        Assert.Null(d.Description);
    }

    private sealed class SabitYanitHandler(string html) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
    }
}
