using System.Globalization;
using System.Text.RegularExpressions;
using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Scraping;

// Paketin ağırlığı ve servis sayısı, ürün adından. Aroma ve kategori ProductAttributeParser.cs'te.
public static partial class ProductAttributeParser
{
    /// <summary>
    /// Paket büyüklüğü. "mg" bir PAKET birimi değil, ETKEN MADDE DOZUdur —
    /// bu yüzden isimde başka bir birim varsa mg'li eşleşme atlanıyor.
    ///
    /// Gerçek örnek: "Herbina Magnezyum Sitrat 500 mg 120 Tablet". İlk
    /// eşleşmeyi almak paket boyutunu "500 Mg" yapıyordu; doğru cevap
    /// "120 Tablet". Aynı hata canlıda West Nutrition'ın üç ürününde de
    /// duruyordu ("200 Mg", "600 Mg", "8300 Mg"), yani Swiss'e özel değil.
    ///
    /// mg TAMAMEN elenmiyor: isimde başka birim hiç yoksa ("SWISS GH MATRIX
    /// 2900MG") elde olan tek ölçü odur, boş bırakmaktansa o gösteriliyor.
    ///
    /// Farklı ürünlerden oluşan setin boyu YOK: "Whey 2000 Gr + Creatine 509 Gr Kombinasyonu" 2.000 g'lık paket değil.
    /// </summary>
    public static string? ExtractSize(string productName)
    {
        // "24 g Protein x 60 Servis" bir servisteki protein, paketin boyu değil: 2.100 g'lık paket "24 Gr" görünüyordu.
        var ad = ProteinMiktariRegex().Replace(SetYazimi(productName), " ");

        if (FarkliUrunSeti(ad))
            return null;

        if ((AromaKarmasiGrami(ad) ?? CokluPaketGrami(ad)) is { } toplam)
            return $"{toplam.ToString("0.##", CultureInfo.InvariantCulture)} Gr";

        var olculer = SizeRegex().Matches(ad);
        var olcu = olculer.FirstOrDefault(m => !BirimMi(m, "mg")) ?? olculer.FirstOrDefault();
        if (olcu is null)
            return null;

        // Adet ile ağırlık çarpısız yan yana: "26 Adet - 780gr" ve "8 Saşe 48 gram" kutunun tamamı, "30 Saşe 5 Gr" tek
        // saşe (0,17 g'lık saşe olmaz). Ağırlık kutunun tamamı değilse doğru olduğu kesin olan adet yazılıyor.
        var agirlik = olculer.FirstOrDefault(m => BirimMi(m, "gram", "gr", "g"));
        var adet = olculer.FirstOrDefault(m => BirimMi(m, "adet", "şase", "sase", "şaşe", "saşe"));
        if (agirlik is not null && adet is not null)
        {
            var kutununTamami = Deger(agirlik) > EnFazlaPorsiyonGrami
                || Deger(adet) <= 1
                || (adet.Index < agirlik.Index && Deger(agirlik) / Deger(adet) >= 2.5m);
            olcu = kutununTamami ? agirlik : adet;
        }

        var birim = olcu.Groups["unit"].Value.ToLowerInvariant();
        return $"{olcu.Groups["value"].Value.Replace(',', '.')} {UnitCanonical.GetValueOrDefault(birim, birim)}";
    }

    private static bool BirimMi(Match olcu, params string[] birimler) =>
        birimler.Contains(olcu.Groups["unit"].Value, StringComparer.OrdinalIgnoreCase);

    private static decimal Deger(Match olcu) =>
        decimal.Parse(olcu.Groups["value"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);

    /// <summary>
    /// Farklı ürünlerden oluşan set: "Mass Gainer 6000 gr + BCAA 480 gr Paketi", "Creatine + Arginine Kombinasyonu".
    ///
    /// Tek bir boyu ve porsiyonu olamaz. İlk ürününki yazılınca o gainer seti "480 servis (6000 Gr ÷ 12,5 g)" görünüyordu
    /// (25 Aralık 2026, yaklaşık 150 set). Artı işareti tek başına yetmiyor: "BCAA + Glutamine 600 g" tek karışım,
    /// "Paprika (50g) x 4 + Deniz Tuzlu (50g) x 4" tek ürünün aromaları.
    /// </summary>
    public static bool FarkliUrunSeti(string productName)
    {
        var ad = SetYazimi(productName);
        if (!ad.Contains('+') || AromaKarmasiGrami(ad) is not null)
            return false;

        return ad.Split('+').Count(parca => SetOlcusuRegex().IsMatch(parca)) > 1
            || SetAdiRegex().IsMatch(HarfKatla(ad));
    }

    // "Müsli (270 g) & Yulaf Ezmesi (300 g)": iki yanında da kendi ağırlığı yazan "&" artı yerine geçiyor.
    private static string SetYazimi(string ad) => AgirlikliVeRegex().Replace(ad, ") + ");

    /// <summary>
    /// Birden çok parçalı paketin toplam ağırlığı: "33 gr x 66 saşe", "24x5 gr", "(270 g) - 3'lü Paket".
    ///
    /// Boy eskiden tek parçanın ağırlığı oluyordu ve servis sayısı ondan çıktığı için 78 saşelik kutu "1 servis,
    /// 7.659 TL" görünüyordu (25 Aralık 2026). Çarpı işareti ya da "3'lü" yoksa ağırlık kutunun tamamı da olabilir
    /// ("1040 Gr 32 Saşe"); o zaman yalnız tek porsiyonluk ağırlıklar ve en çok üç adetlik alımlar ("240 Gr 2 Adet")
    /// çarpılıyor. Tersi de var: "240 GR (10 GR) - 1 ADET" kutunun değil tek saşenin fiyatı.
    /// </summary>
    private static decimal? CokluPaketGrami(string ad)
    {
        foreach (Match m in CokluPaketRegex().Matches(ad))
        {
            var parca = Gram(m);
            var adet = int.Parse(m.Groups["adet"].Value, CultureInfo.InvariantCulture);
            var carpilir = m.Groups["carpi"].Success
                || parca <= EnFazlaPorsiyonGrami
                || (adet <= 3 && m.Groups["parca"].Value.Equals("adet", StringComparison.OrdinalIgnoreCase));
            if (adet is >= 1 and <= 200 && parca > 0 && carpilir)
                return parca * adet;
        }

        return null;
    }

    /// <summary>
    /// Tek ürünün aromalarından kurulu paket: "Mevsim Yeşillikleri (50 g) x 4 + Paprika (50g) x 4". Parçaların ağırlığı
    /// farklıysa ve adında karma/mix yazmıyorsa ayrı ürünlerdir ("Creatine (120 g) + Protein Tozu (525 g)"), toplanmıyor.
    /// </summary>
    private static decimal? AromaKarmasiGrami(string ad)
    {
        var parcalar = KarmaParcasiRegex().Matches(ad);
        if (parcalar.Count < 2 || !ad.Contains('+'))
            return null;

        if (parcalar.Select(Gram).Distinct().Count() > 1 && !KarmaAdiRegex().IsMatch(ad))
            return null;

        return parcalar.Sum(m =>
            Gram(m) * (m.Groups["adet"].Success ? int.Parse(m.Groups["adet"].Value, CultureInfo.InvariantCulture) : 1));
    }

    private static decimal Gram(Match m) =>
        decimal.Parse(m.Groups["gram"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);

    private const decimal EnFazlaPorsiyonGrami = 60m;

    /// <summary>
    /// Ürün adında beyan edilen servis sayısı: "Mass Gainer 4000 gr 40 Servis", "500 g, 100 Porsiyon Kreatin".
    ///
    /// Porsiyon bilgisi vermeyen kaynaklarda tek servis kaynağı bu; verenlerde yanlış okunmuş porsiyonu ele veriyor
    /// (o gainer'ın porsiyonu 12,5 g sanılıyordu, 320 servis çıkıyordu). 25 Aralık 2026'da 226 üründe ölçüldü: porsiyondan
    /// hesaplanabilen 56'nın yalnız ikisi tutmuyor.
    ///
    /// Sayı paketin TAMAMI için: "24 g Protein x 60 Servis (525 g) x 4" dört poşette 60 servis, "18 Servis x 3 Adet" 54.
    /// </summary>
    public static int? ExtractServingCount(string productName)
    {
        if (FarkliUrunSeti(productName))
            return null;

        var match = ServisSayisiRegex().Match(HarfKatla(productName));
        if (!match.Success)
            return null;

        var kutu = match.Groups["kutu"].Success ? int.Parse(match.Groups["kutu"].Value, CultureInfo.InvariantCulture) : 1;
        var adet = int.Parse(match.Groups["adet"].Value, CultureInfo.InvariantCulture) * kutu;
        return adet > 0 ? adet : null;
    }

    /// <summary>
    /// Porsiyon paketle ve proteinle tutuyor mu? Tutmuyorsa hangisinin yanlış olduğu bilinmiyor, porsiyon kullanılmıyor.
    ///
    /// Açıklama okuyucusu eskiden "84 Servislik Ekonomik Boy: 255 g" cümlesinden paketin tamamını, "bir servisinde 24 gram
    /// yüksek protein" cümlesinden proteini porsiyon yazmıştı. Okuyucu düzeldi ama kaynak porsiyon vermeyince eldeki değer
    /// korunduğu için yanlışlar kalıyordu (25 Aralık 2026, 25 ürün). 200 g'a kadar olan paket tek porsiyonluk olabilir
    /// ("Progainer 100 Gr"). Amino asitlerde porsiyonun kendisi protein sayılıyor, kreatinde de yanlış olan protein.
    /// </summary>
    public static bool PorsiyonInandirici(decimal? porsiyon, decimal? paketGrami, decimal? protein, string? kategori) =>
        porsiyon is > 0
        && (paketGrami is not > 200m || porsiyon <= paketGrami / 2)
        && (kategori is "amino-asitler" or "kreatin" || protein is null || protein < porsiyon * 0.92m);

    /// <summary>
    /// Adaylardan paketle ve proteinle tutan ilk porsiyon; hiçbiri tutmuyorsa boş. Farklı ürünlerden oluşan setin tek
    /// porsiyonu yok.
    ///
    /// Tarama ile detay işi aynı süzgeci kullanmalı: birinin yazdığını öbürü silseydi aynı ürün sayfası her turda
    /// yeniden istenirdi.
    /// </summary>
    public static decimal? PorsiyonSec(string ad, string? boy, decimal? protein, string? kategori, params decimal?[] adaylar)
    {
        if (FarkliUrunSeti(ad))
            return null;

        var paket = DealsQueryService.ParsePackageGrams(boy);
        return adaylar.FirstOrDefault(aday => PorsiyonInandirici(aday, paket, protein, kategori));
    }

    // Çoklu paket adlarının ortak parçaları.
    private const string TekAgirlik = @"(?<gram>\d+(?:[.,]\d+)?)\s*(?:gram|gr|g)\b";
    private const string ParcaAdi = @"(?:adet|sachets?|[şs]a[şs]e?|paket|kutu)";
    private const string ServisAdi = @"(?:servis|porsiyon|servings?|öğün)";
    private const string Ekli = @"\s*['’´`]?\s*l[iıuü]"; // 3'lü, 16lı, 2 li

    [GeneratedRegex(@"(?<value>\d+(?:[.,]\d+)?)\s*(?<unit>gram|gr|g|kg|mg|ml|lt|l|adet|tablet|kaps[uü]l|kaps|caps|softjel|[şs]a[şs]e)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SizeRegex();

    [GeneratedRegex(@"\)\s*&\s*(?=[^()]*\(\s*" + TekAgirlik + ")", RegexOptions.IgnoreCase)]
    private static partial Regex AgirlikliVeRegex();

    // Setteki her ürünün kendi ölçüsü var; 20 g'ın altı bir servisteki miktar ("+ 5 g BCAA"), mg etken madde dozu,
    // "Duble Kakaolu x 12 Adet + Fındıklı x 12 Adet" kutudaki aroma dağılımı.
    [GeneratedRegex(
        @"(?<![\d.,])(?:[2-9]\d|\d{3,})\s*(?:gram|gr|g|ml)\b|(?<![\d.,]|(?<!\p{L})[x×*]\s*)\d+(?:[.,]\d+)?\s*(?:kg|lt|adet|tablet|kaps[uü]l|softjel|[şs]a[şs]e)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex SetOlcusuRegex();

    // HarfKatla'dan geçmiş ada uygulanıyor. "HighPro+", "+GH" ürün adının parçası: artının iki yanı da açık olmalı.
    // "3'lü Mix Paket - Kırmızı Meyveler + Kuruyemişli", "Karışık Dip Paketi – 6 Muzlu + 6 Elmalı" tek ürünün aromaları;
    // "(x3 paket) + Shaker hediye" sayılı paket.
    [GeneratedRegex(@"kombinasyon|^(?!.*\b(?:mix|karma|karişik)\b)(?=.*[\s)]\+\s).*(?<!\d\s*)\b(?:paketi?|seti?)\b")]
    private static partial Regex SetAdiRegex();

    [GeneratedRegex(
        // "24x5 gr", "78 adet*30gr", "16lı Kutu x 50 gram"
        @"(?<!\d|[.,])(?<adet>\d{1,3})(?:" + Ekli + @")?\s*" + ParcaAdi + @"?\s*(?<carpi>[x×*])\s*" + TekAgirlik
        // "(525 g) x 4", "34g X 12 ANANAS", "540 gr 18 Servis x 3 Adet"
        + "|" + TekAgirlik + @"\s*\)?\s*(?:\d{1,3}\s*" + ServisAdi + @"\s*)?(?<carpi>[x×*])\s*(?<adet>\d{1,3})\b(?!\s*(?:[.,]\d|(?:gram|gr|g|kg|mg|mcg|ml|cl|lt|l)\b))"
        // "300g Kombo Paket ( 5 x SSN Creatine300g )"
        + "|" + TekAgirlik + @"[^\d+]{0,45}?\(\s*(?<adet>\d{1,2})\s*(?<carpi>[x×*])\s+\p{L}"
        // "(270 g) - 3'lü Paket", "240 Gr 2'li Set", "900 gr 15 Öğün 2 li". "ve" başka bir ürüne geçiyor.
        + "|" + TekAgirlik + @"(?:(?!\bve\b)[^\d+&]){0,45}?(?:\d{1,3}\s*" + ServisAdi + @"\s*)?(?<adet>\d{1,2})(?<carpi>" + Ekli + @")\b"
        // "30 Gr 15 Saşe", "30 Gr Çikolata - 15 Paket", "240 Gr 2 Adet"
        + "|" + TekAgirlik + @"[^\d+]{0,45}?(?<carpi>(?<!\p{L})[x×*])?\s*(?<adet>\d{1,3})\s*(?<parca>" + ParcaAdi + @")\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex CokluPaketRegex();

    [GeneratedRegex(
        @"\(\s*" + TekAgirlik + @"\s*(?:[x×*]\s*(?<adet>\d{1,3})\s*(?:adet)?\s*)?\)(?:\s*[x×*]\s*(?<adet>\d{1,3}))?",
        RegexOptions.IgnoreCase)]
    private static partial Regex KarmaParcasiRegex();

    [GeneratedRegex(@"\b(?:karma|mix|kar[ıi]ş[ıi]k)\b", RegexOptions.IgnoreCase)]
    private static partial Regex KarmaAdiRegex();

    // "24 g Protein x 60 Servis", "20,6 g Protein". "50 gr Protein Bar" barın kendi ağırlığı.
    [GeneratedRegex(
        @"(?<![\d.,])\d{1,2}(?:[.,]\d+)?\s*(?:gram|gr|g)\s+protein\b(?!\s+(?:tozu|bar))(?:\s*[x×*]\s*\d{1,3}\s*" + ServisAdi + @"\b)?",
        RegexOptions.IgnoreCase)]
    private static partial Regex ProteinMiktariRegex();

    // "63 + 100 Porsiyon" iki ayrı ürünün sayısı; "CARBOEFFECT+ 20 SERVİS" adın parçası.
    [GeneratedRegex(
        @"(?<![\d.,]|\d\s*\+\s*)(?<adet>\d{1,3})\s*" + ServisAdi + @"\b(?:\s*[x×*]\s*(?<kutu>\d{1,2})\b|\s+(?<kutu>\d{1,2})" + Ekli + @"\b)?")]
    private static partial Regex ServisSayisiRegex();
}
