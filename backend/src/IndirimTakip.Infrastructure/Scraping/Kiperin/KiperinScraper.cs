using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using IndirimTakip.Core.Scraping;
using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Scraping.Kiperin;

/// <summary>
/// kiperin.com — otuz birinci kaynak. Shopify; Bahs/Fellas ile aynı desen.
///
/// <b>ikas'tan Shopify'a geçti (5 Kasım 2026).</b> Eski adres kiperinturkiye.com artık 301 ile
/// kiperin.com'a gidiyor, ikas'ın <c>products.xml</c>'i 404: 5 Kasım 10:12 UTC'den sonra her tur
/// boş döndü, sağlık ucu 32 saatte kırmızıya düştü. Shopify mağazası olduğu için öbür yedi Shopify
/// kaynağı gibi: <c>products.json</c>, bot kimliği, robots.txt, imza, 429'da Retry-After
/// (bkz. <see cref="ShopifyKatalog"/>). Ürün adresleri <c>/products/&lt;handle&gt;</c>; eski ikas
/// adresleri geçişte veritabanında bu biçime çevrildi ki fiyat geçmişi kopmasın.
///
/// <b>Handle'lar 23 Kasım'da yine değişti</b> (kısaltıldı; eski adres 301 ile yenisine gidiyor, 5 Aralık'ta
/// ölçüldü): 60 ürün geçmişsiz kopya olarak açıldı. Eşleşme artık önce Shopify ürün kimliğine bakıyor
/// (<c>Product.ExternalId</c>), adres değişse de kayıt aynı kalıyor.
///
/// <b>ÖLÇÜM (3 Eylül, ikas):</b> 48 adresin 48'i de veri verdi, hata yok.
/// Süzgeç HİÇBİR ürünü elemiyor — katalogun tamamı takviye: kolajen, B/D3K2
/// vitaminleri, B12 sprey, multivitamin. Vitamin ağırlıklı bir marka
/// (Vitabear ve GNC ile aynı kategori).
/// </summary>
public sealed class KiperinScraper(HttpClient httpClient, ILogger<KiperinScraper>? logger = null) : IBrandScraper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    // Besin/etken madde tablosunun ilk başlık hücresi bunlardan biriyle başlıyor (katlanmış hâliyle).
    private static readonly string[] BesinTablosuBasliklari = ["etken madde", "içerik", "bileşen", "besin"];

    private static readonly Regex Bosluklar = new(@"\s+", RegexOptions.Compiled);

    public string BrandName => "Kiperin";
    public string BaseUrl => "https://kiperin.com";

    public async Task<IReadOnlyList<ScrapedProduct>> ScrapeAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<ScrapedProduct>();

        for (var page = 1; ; page++)
        {
            var response = await ShopifyKatalog.SayfaGetirAsync(httpClient, page, JsonOptions, BrandName, logger, cancellationToken);

            if (response is null || response.Products.Count == 0)
                break;

            foreach (var product in response.Products)
            {
                if (NonSupplementProductFilter.IsAccessoryOrApparel(product.Title))
                    continue;

                var variant = product.Variants.Find(v => v.Available) ?? product.Variants.FirstOrDefault();
                if (variant is null || variant.Price <= 0)
                    continue;

                var (besinJson, protein, porsiyonGram) = BesinTablosu(product.BodyHtml);

                result.Add(new ScrapedProduct(
                    Name: product.Title,
                    Url: $"{BaseUrl}/products/{product.Handle}",
                    ImageUrl: product.Images.Count > 0 ? product.Images[0].Src : null,
                    Category: null,
                    Price: variant.Price,
                    ServingSizeGrams: porsiyonGram,
                    StoreOldPrice: variant.CompareAtPrice > variant.Price ? variant.CompareAtPrice : null,
                    NutritionJson: besinJson,
                    ProteinPerServingGrams: protein,
                    InStock: product.Variants.Any(v => v.Available),
                    ExternalId: ShopifyKatalog.Kimlik(product)));
            }

            if (response.Products.Count < 250)
                break;
        }

        return result;
    }

    /// <summary>
    /// Porsiyon başına besin/etken madde tablosu — ürünün KENDİ açıklamasından (<c>body_html</c>),
    /// normal taramada; tablo yoksa üçü de null.
    /// </summary>
    /// <remarks>
    /// <b>Neden taramada (5 Aralık 2026).</b> ikas döneminde tablo ayrı bir sayfa isteğiyle (detay
    /// tamamlama) ikas'ın <c>pageSpecificData.description</c> alanından okunuyordu. Shopify sayfasında o
    /// alan yok: 6 Kasım'dan sonra açılan ürünlerin hiçbirinde besin değeri dolmadı (24 Kasım yedek
    /// uyarısı: 61 ürün, 0 besin). Aynı tablo <c>products.json</c>'daki <c>body_html</c>'de zaten geliyor,
    /// ek istek gerekmiyor (HIQ ile aynı yol).
    ///
    /// <b>ÖLÇÜM (5 Aralık, imzalı tek istek, 60 ürün):</b> 52 açıklamada tablo var, 48'i etken madde ya da
    /// besin tablosu (4'ünde protein satırı) ("Etken Madde | Miktar | %BRD", "İçerik | Miktar", "Bileşen | Miktar"; kolajen
    /// tozlarında Enerji/Protein satırları). Gerisi başka şey: matcha'da "Bilgi | Değer" (Form: Toz;
    /// Paket: 30 saşe), paketlerde "Ürün | İçerik Özeti", serum kutusunda "Serum | İçerik". Sayı içeren
    /// satırları ("Paket: 30 saşe") besin süzgeci eleyemiyordu; bu yüzden tablo BAŞLIĞINA bakılıyor.
    ///
    /// <b>Sütun:</b> <see cref="HtmlNutritionExtractor.FromMultiColumnTable"/> başlığında "%" geçmeyen en
    /// sağdaki sütunu alıyor, yani "%BRD" değil "Miktar" okunuyor.
    ///
    /// <b>Porsiyon gramı:</b> başlık çoğunlukla "Miktar" diyor, gram vermiyor; alan boş kalıyor, kapsül
    /// sayısından uydurulmuyor.
    /// </remarks>
    internal static (string? Json, decimal? Protein, decimal? PorsiyonGram) BesinTablosu(string? aciklamaHtml)
    {
        if (string.IsNullOrWhiteSpace(aciklamaHtml) || !aciklamaHtml.Contains("<table", StringComparison.OrdinalIgnoreCase))
            return (null, null, null);

        var doc = new HtmlDocument();
        doc.LoadHtml(aciklamaHtml);

        var tablolar = doc.DocumentNode.SelectNodes(".//table")?.Where(BesinTablosuMu).ToList();
        if (tablolar is not { Count: > 0 })
            return (null, null, null);

        // "Kapsül Sayısı | 30" gibi satırlar kutudaki adet, besin ya da etken madde değil. ikas
        // döneminde 58 sayfada 10'dan fazla tablonun son satırıydı, Shopify açıklamalarında da duruyor;
        // besin tablosunda "Kapsül Sayısı: 30" görünmesi yanıltıcı olurdu.
        var json = NutritionParser.BuildNutritionJson(
            tablolar.SelectMany(HtmlNutritionExtractor.FromMultiColumnTable)
                .Where(satir => !AdetSatiri(satir.Label)));
        if (json is null)
            return (null, null, null);

        return (json,
            NutritionParser.ExtractProteinGrams(json),
            NutritionServingParser.Grams(HtmlNutritionExtractor.MultiColumnPortionHeader(tablolar[0])));
    }

    // Başlık, en az iki hücresi olan ilk satır (HtmlNutritionExtractor ile aynı kural).
    private static bool BesinTablosuMu(HtmlNode tablo)
    {
        var baslik = tablo.SelectNodes(".//tr")
            ?.Select(satir => satir.SelectNodes("./td|./th"))
            .FirstOrDefault(hucreler => (hucreler?.Count ?? 0) >= 2);
        if (baslik is null)
            return false;

        var ilkHucre = Katla(Bosluklar.Replace(HtmlEntity.DeEntitize(baslik[0].InnerText) ?? string.Empty, " ").Trim());
        return BesinTablosuBasliklari.Any(b => ilkHucre.StartsWith(b, StringComparison.Ordinal));
    }

    // "Kapsül Sayısı", "Softgel Sayısı", "Tablet Sayısı".
    private static bool AdetSatiri(string etiket)
    {
        var katli = Katla(etiket);
        return katli.Contains("sayısı", StringComparison.Ordinal)
            && (katli.Contains("kapsül", StringComparison.Ordinal)
                || katli.Contains("softgel", StringComparison.Ordinal)
                || katli.Contains("tablet", StringComparison.Ordinal));
    }

    // Türkçe harfler elle katlanıyor (bkz. turkce-metin-tuzaklari: invariant küçültme İ'yi çevirmez).
    private static string Katla(string metin) =>
        metin.Replace('İ', 'i').Replace('I', 'ı').ToLowerInvariant();
}
