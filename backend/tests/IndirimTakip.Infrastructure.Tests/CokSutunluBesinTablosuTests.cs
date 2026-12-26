using System.Net;
using System.Text.Json;
using HtmlAgilityPack;
using IndirimTakip.Infrastructure.Scraping;
using IndirimTakip.Infrastructure.Scraping.Grizzone;
using IndirimTakip.Infrastructure.Scraping.SwissNutrition;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndirimTakip.Infrastructure.Tests;

// Swiss Nutrition, Grizzone, GNC ve Muscle Pump'ın 26 Aralık 2026'daki sayfalarından alınan tablolar (satırlar kısaltıldı).
// Yalnız başlığında "%" geçen sütun eleniyordu: "BRD*" ve "RA*" sütunları miktar sanılıp canlıya "Vitamin C: %1250",
// "Protein: %0" yazılmıştı.
public class CokSutunluBesinTablosuTests
{
    [Theory]
    [InlineData("Etken Madde|Miktar (1 tablet)|BRD*", 1)]
    [InlineData("Besin Ögeleri|Her Porsiyon (15g)|BRD* (1 Porsiyon)", 1)]
    [InlineData("ENERJİ VE BESİN ÖĞELERİ|100 g|1 Porsiyon|RA", 2)]
    [InlineData("Enerji ve Besin Öğeleri|100g İçin|1 porsiyon için|1 porsiyon için RA*", 2)]
    [InlineData("Enerji ve Besin Öğeleri|1 porsiyon için (4 tablet)|1 porsiyon için RA*", 1)]
    [InlineData("Besin ve Enerji Öğeleri|1 Servis (25ml)|100 ml|BRD** / DRV** (100ml)", 1)]
    [InlineData("ENERJİ VE BESİN ÖGELERİ|1 Porsiyon (6 g)|100 g|BRD** / DRV** (100 g)", 1)]
    [InlineData("Besin Öğeleri|Her Porsiyon||", 1)]
    [InlineData("Besin Değerleri|30 g|100 g", 1)]
    [InlineData("Enerji ve Besin Öğeleri|100 g|35 g|RA*", 2)]
    [InlineData("Besin Öğeleri|100 g|150 g|% GD", 2)]
    [InlineData("BESİN ÖĞELERİ|Her Porsiyon (15 g)|% Günlük Değer", 1)]
    [InlineData("AMİNOASİTLER VE DİĞER BİLEŞENLER|17 g|BRD*", 1)]
    [InlineData("ENERJİ VE BESİN ÖGELERİ|100gr İÇİN|100gr İÇİN RA* %|GÜNLÜK 2 ÖLÇEK (200gr) İÇİN|GÜNLÜK 2 ÖLÇEK(200gr) İÇİN RA* %", 3)]
    [InlineData("İçerik|Miktar", 1)]
    // Birden çok doz: etiketin temel dozu ilk sütunda (GNC Saw Palmetto, Selenyum; Muscle Pump CLA).
    [InlineData("Etken Madde|Miktar (3 kapsül)|Miktar (6 kapsül)", 1)]
    [InlineData("Etken Madde|1 Tabletteki Miktar|%BRD*|2 Tabletteki Miktar|%BRD*", 1)]
    [InlineData("ETKEN MADDE|3 KAPSÜL İÇİN MİKTAR (mg)|1 YUMUŞAK KAPSÜL İÇİN (mg)", 1)]
    public void PorsiyondakiMiktarinSutunuSeciliyor(string baslik, int beklenen)
    {
        var basliklar = baslik.Split('|');
        var tablo = Tablo(basliklar, [.. basliklar.Select((_, i) => i == 0 ? "Magnezyum" : $"{i} mg")]);

        Assert.Equal(("Magnezyum", $"{beklenen} mg"), Assert.Single(HtmlNutritionExtractor.FromMultiColumnTable(Kok(tablo))));
    }

    // EAA Matrix 11000: makrolardan sonrası başlıksız üç ayrı tablo. Kayıtta ürünün asıl içeriği (EAA, lösin) yoktu.
    [Fact]
    public void BasliksizDevamTablosununIlkSatiriDaOkunuyor()
    {
        var html = Tablo(["Enerji ve Besin Öğeleri", "Her Porsiyon (15g)", "% Günlük Değer"], ["Karbonhidrat", "0.4g", "**"])
            + Tablo(["B3 Vitamini", "10mg", "%62"], ["B1 Vitamini", "10mg", "%909"])
            + Tablo(["Taurin", "1000mg", "**"], ["EAA", "10000mg", "**"]);

        Assert.Equal(
            [("Karbonhidrat", "0.4g"), ("B3 Vitamini", "10mg"), ("B1 Vitamini", "10mg"), ("Taurin", "1000mg"), ("EAA", "10000mg")],
            HtmlNutritionExtractor.FromMultiColumnTable(Kok(html)));
    }

    // Aminox Nitro Pump: devam tablolarının sütun sayısı da farklı (yüzde sütunu düşüyor, sonra 100 g sütunu da).
    [Fact]
    public void DevamTablosundaSutunAzalsaDaPorsiyonOkunuyor()
    {
        var html = Tablo(["Enerji ve Besin Öğeleri", "100g İçin", "1 porsiyon için", "1 porsiyon için RA*"], ["Karbonhidrat", "8 g", "0,4 g", "%0"])
            + Tablo(["Vitamin C", "5000 mg", "250 mg", "%313"], ["Vitamin B6", "200 mg", "10 mg", "%714"])
            + Tablo(["Sodyum", "3200 mg", "160 mg"], ["Kalsiyum", "3000 mg", "150 mg"])
            + Tablo(["L-Arjinin", "1750 mg"], ["Taurin", "500 mg"]);

        Assert.Equal(
            ["0,4 g", "250 mg", "10 mg", "160 mg", "150 mg", "1750 mg", "500 mg"],
            HtmlNutritionExtractor.FromMultiColumnTable(Kok(html)).Select(s => s.Value));
    }

    // İkinci tablonun kendi başlığı varsa ("17 g" miktara benzese de) veri sayılmıyor.
    [Fact]
    public void IkinciTablonunBasligiVeriSanilmiyor()
    {
        var html = Tablo(["BESİN ÖĞELERİ", "1 Porsiyon (17 g)"], ["Tuz", "0.5 g"])
            + Tablo(["AMİNOASİTLER VE DİĞER BİLEŞENLER", "17 g", "BRD*"], ["Kafein", "210 mg", "-"]);

        Assert.Equal([("Tuz", "0.5 g"), ("Kafein", "210 mg")], HtmlNutritionExtractor.FromMultiColumnTable(Kok(html)));
    }

    // GNC Spor Rutini Paketi: üç ürünün tablosu bir yerleşim tablosunun içinde. Dıştaki satırlar içtekileri de kapsayınca
    // ilk tablonun sütunu hepsine uygulanmış, "100 g için" sütunundan porsiyon başına 72,7 g protein yazılmıştı.
    [Fact]
    public void IcIceTablolarinHerBiriKendiSutunuylaOkunuyor()
    {
        var html = "<table><tr><td>" + Tablo(["Etken Madde", "Miktar (1 çay kaşığı)*"], ["Kreatin", "2100 mg"]) + "</td></tr><tr><td>"
            + Tablo(["Enerji ve Besin Öğeleri", "100 g için", "34,4 g için"], ["Protein (g)", "72,7 g", "25 g"]) + "</td></tr></table>";

        Assert.Equal([("Kreatin", "2100 mg"), ("Protein (g)", "25 g")], HtmlNutritionExtractor.FromMultiColumnTable(Kok(html)));
    }

    // Grizzone'un üç ürününde tek tablo başlıksız: PREFORCE FOCUS'un tablosunda L-Karnitin, DARKZONE NO CAFFEINE'de
    // arjinin yoktu. "BCAA | 30 g" ise porsiyon başlığı da olabilir, veri sayılmıyor.
    [Fact]
    public void TekTabloBasliksizsaIlkSatirKaybolmuyor()
    {
        Assert.Equal(
            [("L-Karnitin", "2000 mg"), ("Vitamin C", "1000 mg")],
            HtmlNutritionExtractor.FromMultiColumnTable(Kok(Tablo(["L-Karnitin", "2000 mg"], ["Vitamin C", "1000 mg"]))));
        Assert.Equal(
            [("Lösin", "15 g")],
            HtmlNutritionExtractor.FromMultiColumnTable(Kok(Tablo(["BCAA", "30 g"], ["Lösin", "15 g"]))));
    }

    [Theory]
    [InlineData("Besin Değerleri|Miktar (100 g)", "100 g başına", null)]
    [InlineData("Besin Değerleri|100ml için", "100 ml başına", null)]
    [InlineData("Besin Değeri (100 GR)|Miktar", "100 g başına", null)]
    [InlineData("Besin Öğeleri|1 Porsiyon (100 g)", null, 100)]
    [InlineData("ETKEN MADDE|1 AMPUL (100ml) İÇİN MİKTAR/MG", null, null)]
    [InlineData("Bir Porsiyon (30 g)|Miktar", null, 30)]
    [InlineData("Besin|Miktar", null, null)]
    public void TablonunOlcusuBaslikHucrelerindenOkunuyor(string baslik, string? taban, int? porsiyon)
    {
        var okunan = HtmlNutritionExtractor.MultiColumnNutrition(Kok(Tablo(baslik.Split('|'), ["Protein", "35,64 g"])));

        Assert.Equal(taban, JsonSerializer.Deserialize<Dictionary<string, string>>(okunan.Json!)!.GetValueOrDefault("Değerler"));
        Assert.Equal(porsiyon, okunan.PorsiyonGram);
        Assert.Equal(taban is null ? 35.64m : null, okunan.Protein);
    }

    // PUMPSHOT: aynı ürün için önce 100 g, sonra porsiyon tablosu. Glutamine Prime: 100 g tablosunun hepsi sıfır, glutamin
    // 7 g'lık porsiyonda. "100 g başına" yazılsaydı 5.000 mg glutamin 100 gramın sanılırdı.
    [Fact]
    public void IkiOlcuBirdenVarsaPorsiyonunkiKaliyor()
    {
        var okunan = HtmlNutritionExtractor.MultiColumnNutrition(Kok(
            Tablo(["ENERJİ VE BESİN ÖGELERİ", "100gr İÇİN", "BDR* (%)"], ["ENERJİ", "0KJ / 0 kcal", "-"], ["Protein", "11,33 g", "-"])
            + Tablo(["AMİNO ASİT ÖGELERİ", "7gr İÇİN"], ["L-GLUTAMİN", "5.000mg"])));

        Assert.Equal(
            new Dictionary<string, string> { ["ENERJİ"] = "0KJ / 0 kcal", ["L-GLUTAMİN"] = "5.000mg" },
            JsonSerializer.Deserialize<Dictionary<string, string>>(okunan.Json!));
        Assert.Equal(7m, okunan.PorsiyonGram);
        Assert.Null(okunan.Protein);
    }

    // Muscle Pump L-Carnitine'in tablosu tam ortada ikinci bir başlık satırı taşıyor; BigJoy'da "Vitamin E: 1 Servis 34g".
    [Theory]
    [InlineData("100ml İÇİN", false)]
    [InlineData("1 Servis 34g", false)]
    [InlineData("1000 mg", true)]
    [InlineData("1 mg (%BRD 71)", true)]
    public void AraBaslikSatiriTabloyaGirmiyor(string deger, bool girer) =>
        Assert.Equal(girer, NutritionParser.BuildNutritionJson([("VİTAMİN VE MİNERALLER", deger)]) is not null);

    [Fact]
    public void BirimYalnizBasliktaysaDegereEkleniyor() =>
        Assert.Equal(("Lösin (BCAA)", "3,2 g"), Assert.Single(
            HtmlNutritionExtractor.FromMultiColumnTable(Kok(Tablo(["Amino Asit", "Miktar (g)"], ["Lösin (BCAA)", "3,2"])))));

    // "Protein Oranı: %80–82" (Grizzone Egg White) 80 gram değil; "<0.1" da ölçülmüş miktar değil.
    [Theory]
    [InlineData("%80–82", null)]
    [InlineData("80 %", null)]
    [InlineData("<0.1", null)]
    [InlineData("24 g (%48)", 24)]
    public void YuzdeVeUstSinirProteinGramiSayilmiyor(string deger, int? beklenen) =>
        Assert.Equal(beklenen, NutritionParser.ExtractProteinGrams(JsonSerializer.Serialize(new Dictionary<string, string> { ["Protein Oranı"] = deger })));

    [Fact]
    public async Task SwissteTabloUrunIcerigiAlanindaysaDaOkunuyor()
    {
        var sayfa = IkasSayfasi(
            ("Kullanım Şekli", "<p>1 ölçek (30 g) suyla karıştırılır.</p>"),
            ("Ürün İçeriği", Tablo(["Besin Değerleri", "30 g", "100 g"], ["Protein", "24 g", "80 g"])));

        var detay = await new SwissNutritionScraper(new HttpClient(new SabitYanit(sayfa))).FetchDetailsAsync("https://swissnutrition.com/x");

        Assert.Equal(24m, detay.ProteinPerServingGrams);
        Assert.Equal(30m, detay.ServingSizeGrams);
    }

    // Grizzone'da BCAA + GLUTAMINE'in tablosu yalnız açıklamada; paketlerin açıklamasındaki tablo ise kutunun içeriği.
    [Theory]
    [InlineData("Besin Öğeleri|1 Porsiyon ( 10 g )", "Protein|8 g", 8)]
    [InlineData("L-CARNITINE 120 GR|LİMON|40 Servis|1 adet", "PROTEIN 100 GR|LİMON|50 Servis|1 adet", null)]
    public async Task AciklamadakiTabloYalnizBesinTablosuysaOkunuyor(string baslik, string satir, int? protein)
    {
        var sayfa = "<html><body><script id=\"__NEXT_DATA__\" type=\"application/json\">" + JsonSerializer.Serialize(new
        {
            props = new { pageProps = new { pageSpecificData = new { description = Tablo(baslik.Split('|'), satir.Split('|')), attributes = Array.Empty<object>() } } },
        }) + "</script></body></html>";

        var detay = await Grizzone(sayfa).FetchDetailsAsync("https://grizzone.com.tr/x");

        Assert.Equal(protein, detay.ProteinPerServingGrams);
        Assert.Equal(protein is null, detay.NutritionJson is null);
    }

    // Alanın adı "Ölçek / Gram", değeri çoğunlukla birimsiz. Tablo porsiyonunu kendisi söylüyorsa o geçerli: GH Factors
    // Gainer'da tablo 100 g'lık porsiyonun, ölçek 50 g.
    [Theory]
    [InlineData("30", "Miktar", 30)]
    [InlineData("30gr", "Miktar", 30)]
    [InlineData("2 Ölçek 21 gr", "Miktar", 21)]
    [InlineData("50", "1 Porsiyon (100 g)", 100)]
    public async Task GrizzonedaPorsiyonOnceTablodanSonraOlcekAlanindanOkunuyor(string olcek, string baslik, int beklenen)
    {
        var sayfa = IkasSayfasi(("Ölçek / Gram", olcek), ("Besin Değerleri", Tablo(["Besin", baslik], ["Protein", "24 g"])));

        var detay = await Grizzone(sayfa).FetchDetailsAsync("https://grizzone.com.tr/x");

        Assert.Equal(beklenen, detay.ServingSizeGrams);
    }

    [Fact]
    public async Task YuzGramTablosundaPorsiyonVeProteinBosKaliyor()
    {
        var sayfa = IkasSayfasi(("Besin Değerleri", Tablo(["Besin Değerleri", "Miktar (100 g)"], ["Protein", "35,64 g"])));

        var detay = await Grizzone(sayfa).FetchDetailsAsync("https://grizzone.com.tr/protein-fistik-ezmesi");

        Assert.Contains("100 g başına", JsonSerializer.Deserialize<Dictionary<string, string>>(detay.NutritionJson!)!.Values);
        Assert.Null(detay.ProteinPerServingGrams);
        Assert.Null(detay.ServingSizeGrams);
    }

    private static GrizzoneScraper Grizzone(string sayfa) =>
        new(new HttpClient(new SabitYanit(sayfa)), NullLogger<GrizzoneScraper>.Instance);

    private static string IkasSayfasi(params (string Ad, string Deger)[] alanlar) =>
        "<html><body><script id=\"__IKAS_DATA__\">window.__IKAS_DATA__ = " + JsonSerializer.Serialize(new
        {
            pageSpecificData = new { attributes = alanlar.Select(a => new { productAttribute = new { name = a.Ad, type = "HTML" }, value = a.Deger }) },
        }) + ";</script></body></html>";

    private static string Tablo(params string[][] satirlar) =>
        "<table>" + string.Concat(satirlar.Select(s => "<tr>" + string.Concat(s.Select(h => $"<td><strong>{WebUtility.HtmlEncode(h)}</strong></td>")) + "</tr>")) + "</table>";

    private static HtmlNode Kok(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        return doc.DocumentNode;
    }

    private sealed class SabitYanit(string html) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(html) });
    }
}
