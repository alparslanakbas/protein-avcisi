using IndirimTakip.Infrastructure.Scraping.Protein7;

namespace IndirimTakip.Infrastructure.Tests;

public class Protein7ScraperTests
{
    [Theory]
    [InlineData("Xpro Creatine Monohydrate 500 g, 100 Porsiyon Kreatin | Protein7", "Xpro Creatine Monohydrate 500 g, 100 Porsiyon Kreatin")]
    [InlineData("Xpro Large Creatine Paketi | 2 x 500 g Kreatin Monohidrat | Protein7", "Xpro Large Creatine Paketi | 2 x 500 g Kreatin Monohidrat")]
    [InlineData(" HIQ Creatine 240g ", "HIQ Creatine 240g")]
    public void Urun_adindan_magazanin_adi_atiliyor(string baslik, string beklenen)
    {
        Assert.Equal(beklenen, Protein7Scraper.UrunAdi(baslik));
    }
}
