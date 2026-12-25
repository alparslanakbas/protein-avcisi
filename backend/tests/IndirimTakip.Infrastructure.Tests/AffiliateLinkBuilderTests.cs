using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Tests;

public class AffiliateLinkBuilderTests
{
    // Gerçek takip kodu değil, test için uydurulmuş bir değer.
    private const string Code = "abc123test";

    // Ağ bağlantısı dışındaki her mağaza adresine eklenen kaynak etiketi (24 Aralık).
    private const string Kaynak = "utm_source=proteinavcisi&utm_medium=referral";

    private static AffiliateOptions Options() => new()
    {
        TrackingCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Hardline"] = Code,
        },
    };

    [Fact]
    public void ProgramiOlanMarkadaTakipKoduEkleniyor()
    {
        // Markanın yeni panelinin (25 Aralık 2026) ürettiği biçim: https://www.hardlinenutrition.com/<ürün>?ref=...
        var url = AffiliateLinkBuilder.Apply(
            "https://www.hardlinenutrition.com/meet-fit-paketi", "Hardline", Options());

        Assert.Equal($"https://www.hardlinenutrition.com/meet-fit-paketi?ref={Code}&{Kaynak}", url);
    }

    // Kod markanın kendi mağazasına ait; aynı markanın bayideki ürünü yalnız kaynak etiketi alıyor.
    [Theory]
    [InlineData("https://protein7.com/hardline-whey-3-matrix")]
    [InlineData("https://proteinpazari.com.tr/hardline-whey-3-matrix-908-gr-cikolata")]
    public void MarkaKoduBayiAdresineEklenmiyor(string original) =>
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "Hardline", Options()));

    [Fact]
    public void ProgramiOlmayanMarkadaYalnizKaynakEkleniyor()
    {
        const string original = "https://takehiq.com/products/creatine";
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "HIQ", Options()));
    }

    // Kaynak etiketi takip parametresiyle aynı kurallara uyuyor: doğru ayraç, çapadan önce. Adres başka bir
    // kaynak etiketi taşıyorsa ikisi de eklenmiyor.
    [Theory]
    [InlineData("https://takehiq.com/products/creatine?variant=41", "https://takehiq.com/products/creatine?variant=41&" + Kaynak)]
    [InlineData("https://takehiq.com/products/creatine#yorumlar", "https://takehiq.com/products/creatine?" + Kaynak + "#yorumlar")]
    [InlineData("https://takehiq.com/a?utm_source=baska", "https://takehiq.com/a?utm_source=baska")]
    [InlineData("https://www.provitamin.com.tr/90-kapsül", "https://www.provitamin.com.tr/90-kapsül?" + Kaynak)]
    public void KaynakEtiketiAdresiBozmuyor(string url, string beklenen) =>
        Assert.Equal(beklenen, AffiliateLinkBuilder.Apply(url, "HIQ", Options()));

    // Mutlak http(s) adresi olmayan değere dokunulmuyor: "/urun" Linux'ta file:// olarak ayrıştırılıyor.
    [Theory]
    [InlineData("")]
    [InlineData("/urun")]
    [InlineData("magaza yok")]
    [InlineData("mailto:destek@ornek.test")]
    public void HttpAdresiOlmayanaDokunulmuyor(string url) =>
        Assert.Equal(url, AffiliateLinkBuilder.Apply(url, "Hardline", Options()));

    [Fact]
    public void MarkaAdiBuyukKucukHarfeDuyarsizEslesiyor()
    {
        var url = AffiliateLinkBuilder.Apply("https://www.hardlinenutrition.com/a", "hardline", Options());
        Assert.Contains($"ref={Code}", url);
    }

    [Fact]
    public void AdresteZatenSorguVarsaAmpersandKullaniliyor()
    {
        // Yanlış ayraç linki tamamen bozardı.
        var url = AffiliateLinkBuilder.Apply(
            "https://www.hardlinenutrition.com/urun?renk=mavi", "Hardline", Options());

        Assert.Equal($"https://www.hardlinenutrition.com/urun?renk=mavi&ref={Code}&{Kaynak}", url);
    }

    [Fact]
    public void BaglantiCapasiVarsaParametreOndanOnceGeliyor()
    {
        // Çapadan sonra eklenirse sunucu parametreyi hiç görmez.
        var url = AffiliateLinkBuilder.Apply(
            "https://www.hardlinenutrition.com/urun#detay", "Hardline", Options());

        Assert.Equal($"https://www.hardlinenutrition.com/urun?ref={Code}&{Kaynak}#detay", url);
    }

    [Fact]
    public void AyniParametreZatenVarsaIkinciKezEklenmiyor()
    {
        const string original = "https://www.hardlinenutrition.com/urun?ref=baskabiri";
        Assert.Equal($"{original}&{Kaynak}", AffiliateLinkBuilder.Apply(original, "Hardline", Options()));
    }

    [Fact]
    public void KodBossaTakipParametresiEklenmiyor()
    {
        var options = new AffiliateOptions
        {
            TrackingCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Hardline"] = "  " },
        };
        const string original = "https://www.hardlinenutrition.com/urun";
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "Hardline", options));
    }

    [Fact]
    public void MarkaAdiYoksaTakipParametresiEklenmiyor()
    {
        const string original = "https://www.hardlinenutrition.com/urun";
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, null, Options()));
    }

    // ReklamAction (ReklamStore) bayi teklifi: yayıncı kimliği uydurma.
    private static AffiliateOptions AgOptions(string? yayinci = "12345") => new()
    {
        TrackingCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Hardline"] = Code },
        ReklamActionAffiliateId = yayinci,
    };

    [Fact]
    public void SupplementlerAdresiPanelinDeepLinkBicimindeSariliyor()
    {
        // Panelin teklif sayfasındaki "Add Deep Link" aracının 30 Kasım 2026'da ürettiği bağlantının aynısı
        // (yalnız aff_id değişti); {affiliate_id} ve {transaction_id} ağın tıklama anında doldurduğu yer tutucular.
        var url = AffiliateLinkBuilder.Apply(
            "https://www.supplementler.com/urun/scitec-whey-professional-whey-protein-920-gr-10044", "Scitec", AgOptions());

        Assert.Equal(
            "https://ad.reklm.com/aff_c?offer_id=60810&aff_id=12345&url=https%3A%2F%2Fwww.supplementler.com%2Furun%2F" +
            "scitec-whey-professional-whey-protein-920-gr-10044%3Futm_source%3Dreklamaction%26utm_medium%3Daffiliate" +
            "%26utm_campaign%3D{affiliate_id}%26transaction_id%3D{transaction_id}", url);
    }

    [Fact]
    public void AgdakiBayideMarkaKoduYerineAgBaglantisiKullaniliyor()
    {
        // Hardline'ın kendi kodu Supplementler'de geçmez; satış ağdan atfedilir.
        var url = AffiliateLinkBuilder.Apply("https://supplementler.com/urun/hardline-whey-3-matrix-908-gr-1", "Hardline", AgOptions());
        Assert.StartsWith("https://ad.reklm.com/aff_c?offer_id=60810&aff_id=12345&url=https%3A%2F%2Fsupplementler.com", url);
        Assert.DoesNotContain(Code, url);
    }

    [Fact]
    public void YayinciKimligiYoksaBayiAdresiSarilmiyor()
    {
        const string original = "https://www.supplementler.com/urun/x-1";
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "Scitec", AgOptions(yayinci: null)));
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "Scitec", AgOptions(yayinci: " ")));
    }

    [Fact]
    public void AgdaOlmayanBayiEtkilenmiyor()
    {
        const string original = "https://protein7.com/hardline-whey-3-matrix";
        Assert.Equal($"{original}?{Kaynak}", AffiliateLinkBuilder.Apply(original, "Scitec", AgOptions()));
        // Marka kodu kuralı eskisi gibi çalışıyor.
        Assert.Equal($"https://www.hardlinenutrition.com/urun?ref={Code}&{Kaynak}",
            AffiliateLinkBuilder.Apply("https://www.hardlinenutrition.com/urun", "Hardline", AgOptions()));
    }

    [Fact]
    public void BayiAdresindeSorguVarsaUtmAmpersandlaEkleniyor()
    {
        var url = AffiliateLinkBuilder.Apply("https://www.supplementler.com/urun/x-1?aroma=cilek", "Scitec", AgOptions());
        Assert.Contains("%2Furun%2Fx-1%3Faroma%3Dcilek%26utm_source%3Dreklamaction", url);
    }

    // Location başlığı yalnız ASCII alıyor; "ü"lü mağaza adresinde yönlendirme düşüyordu (3 Kasım).
    [Theory]
    [InlineData("https://www.provitamin.com.tr/big-joy-sports-multibig-vitamin-mineral-90-kapsül",
        "https://www.provitamin.com.tr/big-joy-sports-multibig-vitamin-mineral-90-kaps%C3%BCl")]
    [InlineData("https://www.bahsbar.com/products/fıstık-ezmeli-bar?variant=1",
        "https://www.bahsbar.com/products/f%C4%B1st%C4%B1k-ezmeli-bar?variant=1")]
    [InlineData("https://www.provitamin.com.tr/kaps%C3%BCl", "https://www.provitamin.com.tr/kaps%C3%BCl")]
    [InlineData("https://www.hardlinenutrition.com/urun?tracking=abc", "https://www.hardlinenutrition.com/urun?tracking=abc")]
    [InlineData("/urun", "/urun")]
    // Ağ bağlantısının yer tutucuları /go yönlendirmesinde de panelin biçiminde kalmalı.
    [InlineData("https://ad.reklm.com/aff_c?offer_id=60810&aff_id=12345&url=https%3A%2F%2Fwww.supplementler.com%2Furun%2Fx-1%3Futm_campaign%3D{affiliate_id}%26transaction_id%3D{transaction_id}",
        "https://ad.reklm.com/aff_c?offer_id=60810&aff_id=12345&url=https%3A%2F%2Fwww.supplementler.com%2Furun%2Fx-1%3Futm_campaign%3D{affiliate_id}%26transaction_id%3D{transaction_id}")]
    public void YonlendirmeAdresiAsciiOluyor(string url, string beklenen) =>
        Assert.Equal(beklenen, AffiliateLinkBuilder.ToLocation(url));
}
