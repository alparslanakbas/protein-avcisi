using IndirimTakip.Infrastructure.Scraping;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Adında ne olduğu yazmayan ya da listedekinden başka yazılan ürünler: satıştaki 621 ürün hiçbir kategori sayfasında
/// yoktu (26 Aralık 2026). Adlar canlı katalogdan.
/// </summary>
public class UrunAdiKategoriTests
{
    [Theory]
    [InlineData("Bigjoy CreaBig Powder Aromasız 120 Gr", "BigJoy", "kreatin")]
    [InlineData("Big Joy Sports Crea Big Go! 21 Drink Packets Yeşil Elma", "BigJoy", "kreatin")]
    [InlineData("BİG JOY CREAMİX 7000 350 GR", "BigJoy", "kreatin")]
    [InlineData("HIQ Creamax 300g Unflavored", "HIQ", "kreatin")]
    [InlineData("KİNGSİZE NUTRİTİON CREA COMPLEX 750 GR", "Kingsize", "kreatin")]
    [InlineData("EFFİVE ARGI1500 + CREA1500", "Effive Nutrition", "kreatin")]
    [InlineData("HARDLİNE NOX 2 540 GR  36X15 ADET YEŞİL ELMA", "Hardline", "pre-workout")]
    [InlineData("NOX2 1090 Gr", "Hardline", "pre-workout")]
    [InlineData("Prex 20 Adet (30 Ml)", "Hardline", "pre-workout")]
    [InlineData("Big Joy Pre-Dator 510 Gr", "BigJoy", "pre-workout")]
    [InlineData("Bigjoy Noxone 442gr", "BigJoy", "pre-workout")]
    [InlineData("NOX (Nitrik Oksit)", "MLA Protein", "pre-workout")]
    [InlineData("OLİMP R-WEİLER SHOT(60 ML) - 1 AMPUL", "Olimp", "pre-workout")]
    [InlineData("HYDROPRIME", "ProteinOcean", "pre-workout")]
    [InlineData("Kafein 210 mg 90 Tablet", "West Nutrition", "pre-workout")]
    [InlineData("Hardline KGT +CAFFEIN 5:5:2 1000 Gr", "Hardline", "pre-workout")]
    [InlineData("BİG JOY ARGİMAX 120 KAPSÜL", "BigJoy", "amino-asitler")]
    [InlineData("Arg 1250 120 Kapsül", "Hardline", "amino-asitler")]
    [InlineData("HIQ Gh-Up 60 Kapsül", "HIQ", "amino-asitler")]
    [InlineData("S4U Strake Series Taurin 300 g", "S4U Nutrition", "amino-asitler")]
    [InlineData("Carnifıt 500 Ml 1 Adet", "Hardline", "l-carnitine-cla")]
    [InlineData("Universal Animal Advanced Cuts 235,2 Gr", "Universal", "l-carnitine-cla")]
    [InlineData("PREFORCE FOCUS ULTRA YAĞ YAKICI", "Grizzone", "yag-yakici")]
    [InlineData("KİNGSİZE NUTRİTİON WAT3R-OUT 120 KAPSÜL", "Kingsize", "yag-yakici")]
    [InlineData("Green Tea 60 Kapsül", "Hardline", "yag-yakici")]
    [InlineData("ON THE GO PROGEL 60 ML - 1 ADET", "On The Go", "enerji-jeli-sporcu-icecekleri")]
    [InlineData("HARDLİNE VMAX 908 GR", "Hardline", "protein-tozu")]
    // Marka adı silinince geriye "lear" kalıyor.
    [InlineData("HIQ Hiqlear 510g", "HIQ", "protein-tozu")]
    [InlineData("GRIZZY RİCE PACK ( 5 ADET )", "Grizzone", "kilo-hacim")]
    [InlineData("BADEM EZMESİ", "Grizzone", "saglikli-atistirmaliklar")]
    [InlineData("Apple Pie Crunchie 4'lü Stok Paketi (115g x 4)", "Gigi's", "saglikli-atistirmaliklar")]
    [InlineData("Aprivex Çinko + Selenyum 30 Jel Kapsül", "Aprivex", "vitamin")]
    [InlineData("SİNDİRİM ENZİMLERİ", "Grizzone", "vitamin")]
    [InlineData("GNC 5 - HTP", "GNC", "vitamin")]
    [InlineData("OPTİMUM OPTİ-MEN - 90 TABLET", "Optimum Nutrition", "vitamin")]
    [InlineData("Artitab Glukozamin Sülfat - Kondroitin Sülfat - MSM", "West Nutrition", "vitamin")]
    [InlineData("KİNGSİZE NUTRİTİON MONSTER PAK 500 GR PORTAKAL", "Kingsize", "vitamin")]
    [InlineData("RELAX", "ProteinOcean", "vitamin")]
    public void Adiyla_taninan_urun_kategorisini_buluyor(string ad, string marka, string beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.InferCategory(ad, marka));
    }

    // Kural yalnız kategorisiz kalana bakıyor: listede geçen madde adı önce gelir.
    [Theory]
    [InlineData("Supplementler.com Whey Isolate 1000 Gr + Green Tea Extract 120 Kapsül Kombinasyonu", "Supplementler", "protein-tozu")]
    [InlineData("Olimp CLA With Green Tea + L-Carnitine 60 Kapsül", "Olimp", "l-carnitine-cla")]
    [InlineData("On The Go Progel + Caffeine 24 x 60ml Enerji ve Dayanıklılık On The Go Diğer", "On The Go", "pre-workout")]
    [InlineData("Hardline KGT - Kreatin, Glutamin, Taurin - 1000gr Enerji ve Dayanıklılık Hardline Diğer", "Hardline", "kreatin")]
    public void Baska_kuralin_buldugu_kategori_degismiyor(string ad, string marka, string beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.InferCategory(ad, marka));
    }

    [Fact]
    public void Kaynagin_kategorisi_addan_once()
    {
        Assert.Equal("amino-asitler", ProductAttributeParser.KategoriSec("amino-asitler", "Bigjoy Predator 255g", "BigJoy"));
    }

    // Kanıtı olmayan ad, karışık paket ve kozmetik tahmin edilmiyor.
    [Theory]
    [InlineData("FORM 1", "Hardline")]
    [InlineData("TANIŞMA PAKETİ 10", "Hardline")]
    [InlineData("Black Plants Kolajen Paketi", "Renovafood")]
    [InlineData("Diyet Paketi | Kolajen, Burn, Multi Digestive Enzymes", "Kiperin")]
    [InlineData("Melatonin Serum | Melatonin, Niasinamid, Hyaluronik Asit, Gül | 30mL", "Kiperin")]
    [InlineData("Yüzde Eriyen Kolajen Maskesi | 5 ADET", "Kiperin")]
    [InlineData("Arginox GH Factor 400 GR 40 SERVİS - Kola Jelibon", "Swiss Nutrition")]
    [InlineData("Swiss Fusion Creafuel 9300", "Swiss Nutrition")]
    [InlineData("Nature's Bounty Multi-Day with Green Tea 50 Tablet", "Torq Nutrition")]
    [InlineData("ULTRA FOCUS", "ProteinOcean")]
    [InlineData("BETAIN HCL + PEPSIN", "ProteinOcean")]
    [InlineData("bahs. Öğün Tozu", "Bahs")]
    public void Kaniti_olmayan_urun_kategorisiz_kaliyor(string ad, string marka)
    {
        Assert.Null(ProductAttributeParser.InferCategory(ad, marka));
    }
}
