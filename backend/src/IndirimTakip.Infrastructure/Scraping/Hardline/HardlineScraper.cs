using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using IndirimTakip.Core.Scraping;

namespace IndirimTakip.Infrastructure.Scraping.Hardline;

/// <summary>
/// hardlinenutrition.com — mağazanın kendi liste sayfasının okuduğu JSON ucu.
/// </summary>
/// <remarks>
/// <b>Mağaza 23-24 Aralık 2026 gecesi yeni altyapıya geçti.</b> Eski <c>/urunler</c> sayfası bütün kataloğu tek
/// HTML'de veriyordu (<c>product-thumb</c>); yeni sayfa 12'şer ürünlük ve sınıf adları değişti, okuyucu 23 Aralık
/// 20:22 UTC'den sonra her turda sıfır ürün buldu ve sağlık ucu 26 saatte kırmızıya düştü.
///
/// <b>ÖLÇÜM (24 Aralık):</b> <c>fetch_limit=100</c> ile 201 kart üç istekte geliyor. Eski 168 ürünün 158'i aynı
/// adreste, "ad + gramaj" 157'sinde eski adla birebir aynı, 150'sinin fiyatı da aynı. Kalan 10'unda kart artık
/// ürünün başka bir aromasına bağlanıyor (aşağıdaki kimlik notu).
///
/// <b>Kart = aynı ürünün aynı gramajı</b>, aromaları <c>variant_attributes</c>'ta. Hangi aromanın adresinin öne
/// çıkacağını mağaza seçiyor ve değiştirebiliyor; adresle eşleştirmek o gün kopya ürün açardı. Kimlik bu yüzden
/// gruptaki en küçük ürün kimliği (201 kartta tekrar yok); <c>grpcode</c> kullanılamadı, 79 kartta boş, ikisinde
/// tekrarlı.
/// </remarks>
public sealed partial class HardlineScraper(HttpClient httpClient) : IBrandScraper, IProductDetailFetcher
{
    private const int SayfaBoyu = 100;

    // Katalog üç sayfa; uç "devamı var" demekte takılırsa sonsuz döngüye girilmesin.
    private const int EnFazlaSayfa = 20;

    // Mağazanın kendi kategorileri: 151 AKSESUAR (giyim dahil), 1029 EĞİTİM & KİTAP. Eski sitede kategori
    // yoktu, süzme yalnız ada bakıyordu ("Atlet", "Buff", kitap addan anlaşılmıyor).
    private static readonly int[] TakviyeOlmayanKategoriler = [151, 1029];

    // Besin tablosunun satır türü. Öbür türler tabloya girmez: AAP amino asit dağılımı PORSİYON değil 100 g
    // protein içindir (30 g'lık porsiyonda "Lösin 10.720 mg"), ETM besin satırlarının tekrarı, ICR/HDF/KZM
    // değeri "x" olan işaretler.
    private const string BesinSatiri = "BDG";

    private static readonly JsonSerializerOptions JsonAyarlari = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public string BrandName => "Hardline";
    public string BaseUrl => "https://www.hardlinenutrition.com";

    public async Task<IReadOnlyList<ScrapedProduct>> ScrapeAsync(CancellationToken cancellationToken = default)
    {
        var urunler = new List<ScrapedProduct>();

        for (var sayfa = 1; sayfa <= EnFazlaSayfa; sayfa++)
        {
            // 1 = "TÜM ÜRÜNLER".
            var liste = await httpClient.GetFromJsonAsync<HardlineListe>(
                $"/api/categories/1/full?page={sayfa}&fetch_limit={SayfaBoyu}", JsonAyarlari, cancellationToken);
            if (liste?.Products is not { Count: > 0 } kartlar)
                break;

            urunler.AddRange(kartlar.Select(Urun).OfType<ScrapedProduct>());

            if (!liste.HasMore)
                break;
        }

        // Eski okuyucu site değişince 24 saat boyunca hata vermeden sıfır ürün döndürdü; boş katalog artık hata.
        if (urunler.Count == 0)
            throw new InvalidOperationException("Hardline kataloğu boş döndü; mağazanın liste ucu değişmiş olabilir.");

        return urunler;
    }

    /// <summary>Liste kartından ürün; aksesuar, kitap ya da fiyatsız kart ise null.</summary>
    private ScrapedProduct? Urun(HardlineKart kart)
    {
        var adres = kart.CanonicalPath?.Trim();
        // Gramaj adın içinde olmalı: aynı adın üç gramajı ayrı ürün ("Whey 3Matrix" 454/908/2300 Gr).
        var ad = TekSatir($"{kart.Name} {kart.SubgroupValue}");
        if (string.IsNullOrEmpty(adres) || ad.Length == 0)
            return null;

        if (kart.CategoryIds?.Intersect(TakviyeOlmayanKategoriler).Any() == true
            || NonSupplementProductFilter.IsAccessoryOrApparel(ad))
            return null;

        var fiyat = kart.SpecialWithTax ?? kart.PriceWithTax;
        if (fiyat is not > 0)
            return null;

        var kimlik = (kart.VariantAttributes ?? []).Select(aroma => aroma.ProductId).Append(kart.ProductId).Min();

        return new ScrapedProduct(
            Name: ad,
            Url: $"{BaseUrl}/{adres}",
            ImageUrl: string.IsNullOrEmpty(kart.Image) ? null : new Uri(new Uri(BaseUrl), kart.Image).AbsoluteUri,
            Category: null,
            Price: fiyat.Value,
            StoreOldPrice: kart.PriceWithTax > fiyat ? kart.PriceWithTax : null,
            InStock: kart.IsInStock,
            ExternalId: $"hardline:{kimlik}");
    }

    /// <summary>
    /// Açıklama, besin tablosu ve porsiyon yalnız ürünün kendi ucunda; uç kimlik istiyor, elimizde adres var.
    /// Kimlik sayfanın gömülü verisinde yazıyor. Bulunamazsa istisna: null dönmek ürünü "bakıldı" diye damgalatır,
    /// bir daha denenmezdi.
    /// </summary>
    public async Task<ProductDetails> FetchDetailsAsync(string productUrl, CancellationToken cancellationToken = default)
    {
        var html = await httpClient.GetStringAsync(productUrl, cancellationToken);
        var eslesme = SayfadakiKimlik().Match(html);
        if (!eslesme.Success)
            throw new InvalidOperationException($"Hardline ürün sayfasında ürün kimliği yok: {productUrl}");

        var ayrinti = await httpClient.GetFromJsonAsync<HardlineAyrinti>(
                $"/api/products/{eslesme.Groups[1].Value}", JsonAyarlari, cancellationToken)
            ?? throw new InvalidOperationException($"Hardline ürün ayrıntısı boş döndü: {productUrl}");

        var besinJson = NutritionParser.BuildNutritionJson((ayrinti.NutritionalValues ?? [])
            .Where(satir => satir.Tur == BesinSatiri)
            .Select(satir => (WebUtility.HtmlDecode(satir.Baslik ?? ""), WebUtility.HtmlDecode(satir.Deger ?? ""))));

        return new ProductDetails(
            Aciklama(ayrinti.Description, ayrinti.UsageInstructions),
            besinJson,
            NutritionParser.ExtractProteinGrams(besinJson),
            NutritionServingParser.Grams(ayrinti.ServingSize));
    }

    /// <summary>
    /// Açıklamayı boş satırla ayrılmış düz paragraflara çevirir (ürün sayfası böyle bölüyor). Paketlerde her
    /// ürünün adı başlık olarak geliyor; "ZMA: her porsiyonda…" biçiminde kendi paragrafının başına yazılıyor.
    /// </summary>
    private static string? Aciklama(string? html, string? kullanim)
    {
        var metin = BaslikEtiketi().Replace(html ?? "", "\n$1: ");
        metin = EtiketDeseni().Replace(BlokSonu().Replace(metin, "\n"), "");

        var paragraflar = WebUtility.HtmlDecode(metin)
            .Split('\n')
            .Select(TekSatir)
            .Where(paragraf => paragraf.Length > 0)
            .ToList();

        if (TekSatir(kullanim ?? "") is { Length: > 0 } nasil)
            paragraflar.Add($"Nasıl kullanılır: {nasil}");

        return paragraflar.Count == 0 ? null : string.Join("\n\n", paragraflar);
    }

    private static string TekSatir(string metin) => Bosluklar().Replace(metin, " ").Trim();

    [GeneratedRegex(@"""product_(\d+)_g\d+""")]
    private static partial Regex SayfadakiKimlik();

    [GeneratedRegex(@"<h[1-6][^>]*>(.*?)</h[1-6]>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex BaslikEtiketi();

    [GeneratedRegex(@"</p>|</div>|</li>|</tr>|<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BlokSonu();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex EtiketDeseni();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Bosluklar();

    private sealed record HardlineListe(
        [property: JsonPropertyName("products")] List<HardlineKart>? Products,
        [property: JsonPropertyName("hasMore")] bool HasMore);

    private sealed record HardlineKart(
        [property: JsonPropertyName("product_id")] long ProductId,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("subgroup_value")] string? SubgroupValue,
        [property: JsonPropertyName("canonical_path")] string? CanonicalPath,
        [property: JsonPropertyName("image")] string? Image,
        [property: JsonPropertyName("price_with_tax")] decimal? PriceWithTax,
        [property: JsonPropertyName("special_with_tax")] decimal? SpecialWithTax,
        [property: JsonPropertyName("is_in_stock")] bool? IsInStock,
        [property: JsonPropertyName("category_ids")] List<int>? CategoryIds,
        [property: JsonPropertyName("variant_attributes")] List<HardlineAroma>? VariantAttributes);

    private sealed record HardlineAroma([property: JsonPropertyName("product_id")] long ProductId);

    private sealed record HardlineAyrinti(
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("usage_instructions")] string? UsageInstructions,
        [property: JsonPropertyName("serving_size")] string? ServingSize,
        [property: JsonPropertyName("nutritional_values")] List<HardlineBesinSatiri>? NutritionalValues);

    private sealed record HardlineBesinSatiri(
        [property: JsonPropertyName("tur")] string? Tur,
        [property: JsonPropertyName("baslik")] string? Baslik,
        [property: JsonPropertyName("deger")] string? Deger);
}
