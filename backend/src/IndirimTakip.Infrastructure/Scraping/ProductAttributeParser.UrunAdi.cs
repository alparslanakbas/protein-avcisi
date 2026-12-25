using System.Text.RegularExpressions;

namespace IndirimTakip.Infrastructure.Scraping;

// Kategorisi içindekinden değil, ürünün kendi adından bilinenler ("CreaBig", "NOX 2"). Öbür kurallar ProductAttributeParser.cs'te.
public static partial class ProductAttributeParser
{
    // Sıra önemli: birden fazla kalıba uyan setin ("Argi1500 + Crea1500") kategorisi ilk eşleşen.
    private static readonly (string Kategori, Regex Kalip)[] UrunAdlari =
    [
        ("protein-tozu", ProteinTozuAdlari()),
        ("kreatin", KreatinAdlari()),
        ("pre-workout", PreWorkoutAdlari()),
        ("amino-asitler", AminoAsitAdlari()),
        ("l-carnitine-cla", KarnitinAdlari()),
        ("yag-yakici", YagYakiciAdlari()),
        ("enerji-jeli-sporcu-icecekleri", EnerjiJeliAdlari()),
        ("kilo-hacim", KiloHacimAdlari()),
        (Atistirmalik, AtistirmalikAdlari()),
        ("vitamin", VitaminAdlari()),
    ];

    /// <summary>
    /// Hiçbir kural kategori bulamadığında son bakılan yer: adıyla tanınan ürünler ve madde adlarının listede olmayan
    /// yazımları. Kategorisi olan hiçbir ürünü taşımıyor.
    ///
    /// 26 Aralık 2026'da satıştaki 621 ürün hiçbir kategori sayfasında yoktu. Kelime listesi "cinko" arıyor, mağazalar
    /// "Çinko" yazıyor; bayiler BigJoy'un kreatinini yalnız "CreaBig" adıyla satıyor. Buraya giren her ad üç kanıttan
    /// birine dayanıyor: madde adda yazıyor, aynı ürün başka bir mağazada o kategoride duruyor (CreaBig'in 26 kaydı
    /// kreatindeydi) ya da ürünün kendi besin tablosu, adresi öyle söylüyor (PreX: arjinin, sitrülin, kafein, beta alanin).
    /// Kanıtı olmayan ad (Arginox GH Factor, Swiss Creafuel) tahmin edilmiyor, kategorisiz kalıyor.
    ///
    /// Kalıplar adın adres biçimine uygulanıyor (küçük harf, Türkçe harf yok, ayraç tek tire): "NOX 2", "Nox2" ve
    /// "GNC 5 - HTP" için ayrı yazım gerekmiyor. Biçim 80 karakterde kesiliyor; çok uzun bir adın sonunda geçen madde
    /// kategoriyi belirlemiyor.
    /// </summary>
    private static string? UrunAdindanKategori(string ad)
    {
        var sade = Slugifier.Slugify(ad);
        foreach (var (kategori, kalip) in UrunAdlari)
        {
            if (kalip.IsMatch(sade))
                return kategori;
        }

        return null;
    }

    // VMAX bitkisel protein; Hiqlear ve ProEspresso'nun mağaza adresinde "whey protein tozu" yazıyor. Marka adı (HIQ)
    // silinince Hiqlear'dan geriye "lear" kalıyor.
    [GeneratedRegex(@"\bv-?max\b|\b(?:hiq)?lear\b|\bproespresso\b|\bkolajen-peptit")]
    private static partial Regex ProteinTozuAdlari();

    [GeneratedRegex(@"\bcrea-?(?:big|mix|max|carb|complex|1500)\b")]
    private static partial Regex KreatinAdlari();

    // Hydroprime gliserol, riboz da aynı mağazalarda pre-workout'ta.
    [GeneratedRegex(
        @"\bpre-?dator\b|\bnox-?(?:2|one)\b|\bnoxtreme\b|\bnitrik-oksit\b|\bprex\b|\bsmash-(?:pro|max)\b|\bnockout\b|\b(?:r-|red)weiler\b"
        + @"|\bpmp\b|\bmoons-truck\b|\bboogieman\b|\bc4\b|\bboost-one-shot\b|\bbeast-mode\b|\bhydro-?prime\b|\bribo(?:z|se)\b"
        + @"|\bkafein\b|\bcaffein\b|\btriple-effect\b|\bantrenman-oncesi\b")]
    private static partial Regex PreWorkoutAdlari();

    // AOL ve GH-Up arjinin + ornitin + lizin.
    [GeneratedRegex(
        @"\bargimax\b|\baol\b|\barg-?1250\b|\bargi-?1500\b|\bargi-?power\b|\bglutabig\b|\bbeta-ala-9\b|\bgh-(?:up|complex|matrix|max)\b"
        + @"|\btaurin\b")]
    private static partial Regex AminoAsitAdlari();

    // Animal Advanced Cuts: L-karnitin, taurin ve L-tirozin.
    [GeneratedRegex(@"\bcarnifit\b|\banimal-advanced-cuts\b")]
    private static partial Regex KarnitinAdlari();

    // "Multi-Day with Green Tea" yeşil çaylı multivitamin, yeşil çay özü değil.
    [GeneratedRegex(
        @"\byag-yakici\b|\bblack-ops\b|\bthe-ripper\b|\bclenburexin\b|\bfire-caps\b|\bwat3r-out\b|(?<!\bwith-)\bgreen-tea\b")]
    private static partial Regex YagYakiciAdlari();

    // "Enerji ve Dayanıklılık" protein7'nin ada eklediği başlık (On The Go Body Fuel).
    [GeneratedRegex(@"\bprogel\b|\bhydro-fuel\b|\benerji-ve-dayaniklilik\b")]
    private static partial Regex EnerjiJeliAdlari();

    // Grizzy Rice'ın mağaza adresi "pirinc-unu".
    [GeneratedRegex(@"\bgrizzy-rice\b")]
    private static partial Regex KiloHacimAdlari();

    [GeneratedRegex(@"\bbadem-ezmesi\b|\bfistigi-ezmeleri\b|\bcrunchies?\b|\bbandirmalik\b")]
    private static partial Regex AtistirmalikAdlari();

    // Bitki özleri, sindirim enzimi, eklem, uyku ve hormon desteği de burada: aynı ürünler öbür mağazalarda bu kategoride.
    [GeneratedRegex(
        @"\bcinko\b|\bselenyum\b|\bdemir\b|\biyot\b|\bb12\b|\bd3\b|\bb-complex\b|\bcal-d-mag\b|\bsodium-plus\b|\bkoenzim-q-?10\b"
        + @"|\bgl[ui]kozamin\b|\bkondroitin\b|\bjoint-(?:health|breath)\b|\bkeratin\b|\bkolajen-\d+-tablet\b"
        + @"|\bresveratrol\b|\bkuersetin\b|\bberberin\b|\balfa-lipoik\b"
        + @"|\blutein\b|\breishi\b|\breisi\b|\bsilimarin\b|\bdevedikeni\b|\bmelatonin-\d|\b5-htp\b|\bsitikolin\b|\bciticoline\b"
        + @"|\b(?:pro|post)biyotik\b|\bprebiotics\b|\bsindirim-enzim|^multi-digestive-enzymes\b|^digestion\b"
        + @"|\bmulti-?big\b|\bmulti-?1250\b|\bmultipack\b|\bvita-min\b|\bopti-(?:men|women)\b|\bmonster-pak\b|\befferwell\b"
        + @"|\btribusteron\b|\balpha-(?:t-man|king|man)\b|\bt-prime\b|\bprst-formula\b|\bherbal-plus\b|\brlx\b"
        + @"|\bblack-guardian\b|\bon-cycle\b|\bcycle-pak\b|\bliver-6\b|\blvr\b|\bkdny\b"
        + @"|\b(?:beauty|focus|sleep)-formula\b|^focus-\d+-kapsul\b|\bgood-night\b|\bhunger-buster\b|^relax$")]
    private static partial Regex VitaminAdlari();
}
