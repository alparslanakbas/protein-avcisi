using System.Text.RegularExpressions;

namespace IndirimTakip.Infrastructure.Scraping;

// Yiyecek biçimleri (pankek, granola, cips...). Öbür kategori kuralları ProductAttributeParser.cs'te.
public static partial class ProductAttributeParser
{
    private const string Atistirmalik = "saglikli-atistirmaliklar";

    /// <summary>
    /// Taramanın yazacağı kategori: önce yiyecek biçimi, sonra kaynağın kendi kategorisi, o da yoksa ad.
    ///
    /// Biçim kaynağın da önünde: BigJoy çorba paketini, Supplementler puding ve pankek karışımını "protein tozu"
    /// başlığında listeliyor. Canlıda kaynağı ezilen yalnız bu dört ürün.
    /// </summary>
    public static string? KategoriSec(string? kaynaktaki, string ad, string? marka) =>
        YiyecekBicimi(KategoriMetni(StripBrandName(ad, marka)))
            ? Atistirmalik
            : kaynaktaki ?? InferCategory(ad, marka);

    /// <summary>
    /// Ad bir yiyecek mi söylüyor? Bar kuralının devamı: biçim, içerikten önce gelir.
    ///
    /// "Protein Pancake", "Protein Chips" ve "Proteinli Makarna" adlarındaki "protein" yüzünden protein tozu
    /// sayılıyor, "Nohut Cipsi" ve "Granola" hiçbir kategoride görünmüyordu. 26 Aralık 2026'da canlıdaki 6.425
    /// adda ölçüldü: 182 ürün protein tozundan, 82'si kategorisizden geliyor. Bite & More'un "protein tozu"
    /// sayfasındaki 50 üründen 43'ü pankek ve gofretti.
    ///
    /// Tozu söyleyen ad kalıyor; biçim orada ya aroma ("Vegan Protein Waffle Aromalı") ya setin öbür parçası
    /// ("Whey Protein 2000 Gr + Protein Gofret"). "Rice Pudding" ve "Rice Cream" pirinç unu, onlar da yiyecek sayılmıyor;
    /// protein7 "Yulaf Ezmesi &amp; Granola" başlığını adın sonuna ekliyor.
    /// "Atıştırmalık" tek başına zayıf bir işaret: bayi onu soğuk kahvenin ve öğün tozunun adına da ekliyor.
    /// </summary>
    private static bool YiyecekBicimi(string normalized) =>
        !TozAdiRegex().IsMatch(normalized)
        && (YiyecekAdiRegex().IsMatch(normalized)
            || (AtistirmalikAdiRegex().IsMatch(normalized) && !KahveAdiRegex().IsMatch(normalized)));

    // Büyük "I" ToLowerInvariant'ta noktalı "i" oluyor ("ÇORBASI" -> "çorbasi"); kalıplar iki yazımı da alıyor.
    [GeneratedRegex(
        @"(?:\bpan(?:cake|kek)|\bwaffles?\b|\bgofret|\bwafers?\b|\bgranola|\bm[üu]sli\b|\bmuesli\b|\bmakarna|\berişte|\bnoodle"
        + @"|\bcips|\bchips\b|\bcrisps\b|\bprotein\s+puffs?\b|\bpatla[ğg][ıi]|\brice\s+cakes?\b|\bçorba|\bsoups?\b|(?<!rice\s)\bpudd?ing"
        + @"|\bekme[kğ]|\btortilla|\blavaş|\bkek\s+kar[ıi]ş[ıi]m|\bproteinli\s+(?:dondurma|çikolata|kurabiye)|\bprotein\s+ice\s+cream"
        + @"|\bspreads?\b|\bprotein\s+(?:toplar[ıi]|layer\b|delight\b|crunchy\b)|\bf[ıi](?:st|nd)[ıi]k\s+kremas[ıi])(?!\w*\W+(?:aromal|flavou?r))")]
    private static partial Regex YiyecekAdiRegex();

    [GeneratedRegex(@"\bat[ıi]şt[ıi]rmal[ıi]k")]
    private static partial Regex AtistirmalikAdiRegex();

    [GeneratedRegex(@"kahve|coffee|macchiato|latte")]
    private static partial Regex KahveAdiRegex();

    [GeneratedRegex(@"whey|izole|isolate|casein|kazein|gainer|\bmass\b|creatine|kreatin|\bbcaa|\beaa\b|amino|pre-?\s?workout|kolajen|collagen|\b(?:protein|öğün)\s+tozu|\b(?:rice|oat)\s+cream")]
    private static partial Regex TozAdiRegex();
}
