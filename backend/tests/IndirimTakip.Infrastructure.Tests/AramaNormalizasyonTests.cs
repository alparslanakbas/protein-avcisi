using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Arama metni, veritabanının `lower()` çıktısıyla AYNI biçime indirgenmek
/// zorunda. Aksi halde eşleşme sessizce boş döner — hata vermez, sadece
/// "sonuç yok" der ve bunu fark etmek zordur.
/// </summary>
public class AramaNormalizasyonTests
{
    [Theory]
    // REGRESYON: .NET'te ToLower() invariant kültürde noktalı İ'yi HİÇ
    // küçültmüyor; "VİTAMİN" araması "vİtamİn" olup veritabanındaki
    // "vitamin" ile asla eşleşmiyordu. Canlıda ölçüldü: "vitamin" 260
    // sonuç verirken "VİTAMİN" 0 veriyordu.
    [InlineData("VİTAMİN", "vitamin")]
    [InlineData("vitamin", "vitamin")]
    [InlineData("VITAMIN", "vitamin")]
    [InlineData("Vitamin", "vitamin")]
    [InlineData("KREATİN", "kreatin")]
    public void BuyukHarfliTurkceYazimAyniSonucaIner(string girdi, string beklenen)
    {
        Assert.Equal(beklenen, DealsQueryService.NormalizeSearchText(girdi));
    }

    [Theory]
    // Noktasız ı da i'ye katlanıyor: Postgres "FISTIK"i "fistik" yapıyor ama
    // "Fıstık"ı "fıstık" bırakıyor. İki taraf da katlanmazsa aynı ürünün iki
    // yazımı birbirini bulmuyordu (canlıda "fıstık" 24, "FISTIK" 6 veriyordu).
    [InlineData("fıstık", "fistik")]
    [InlineData("FISTIK", "fistik")]
    [InlineData("Fıstık", "fistik")]
    public void NoktasizIveNoktaliIAyniHarfeIner(string girdi, string beklenen)
    {
        Assert.Equal(beklenen, DealsQueryService.NormalizeSearchText(girdi));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BosGirdiBosDonerAramaCalismaz(string? girdi)
    {
        Assert.Equal(string.Empty, DealsQueryService.NormalizeSearchText(girdi));
    }

    // İlk üçü Aralık'ta ziyaretçilerin yazıp boş sonuç aldığı aramalar.
    [Theory]
    [InlineData("bigjoy argine powder 300 gr.", "bigjoy argine powder 300")]
    [InlineData("bigjoy argine 300gr", "bigjoy argine 300")]
    [InlineData("nitrik oksit) - vişne", "nitrik oksit vişne")]
    [InlineData("magnesium complex 60 tablet / 105 g", "magnesium complex 60 tablet 105")]
    [InlineData("omega-3 1000mg", "omega-3 1000")]
    [InlineData("eaa+ 300 gram", "eaa+ 300")]
    [InlineData("whey 5kg", "whey 5kg")]
    [InlineData("torq protein", "torq protein")]
    [InlineData("g", "g")]
    [InlineData("...", "...")]
    public void NoktalamaVeGramYazimiAramayiBosaDusurmez(string yazilan, string kelimeler)
    {
        Assert.Equal(kelimeler.Split(' '), DealsQueryService.AramaKelimeleri(yazilan));
    }

    [Fact]
    public void BastakiVeSondakiBosluklarKirpilir()
    {
        Assert.Equal("torq protein", DealsQueryService.NormalizeSearchText("  Torq Protein  "));
    }

    [Fact]
    public void KelimeArasiBosluklarKORUNUR()
    {
        // Kelime bazlı arama bu boşluklara dayanıyor; sıkıştırılırsa
        // "Torq Protein" tek kelimeye dönüşür ve hata geri gelir.
        Assert.Contains(' ', DealsQueryService.NormalizeSearchText("Torq Protein"));
    }
}
