using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace IndirimTakip.Infrastructure.Scraping;

/// <summary>
/// ikas altyapılı mağazaların ürün sayfasındaki veri bloğundan, GEÇERLİ
/// ÜRÜNÜN kendi özellik alanlarını okur.
/// </summary>
/// <remarks>
/// <b>NEDEN "GEÇERLİ ÜRÜNÜN" VURGULANIYOR.</b> Bu sayfalar menü ve öneri
/// listeleriyle birlikte BAŞKA ürünlerin verisini de taşıyor. Grizzone'da
/// ölçüldü: tek bir ürün sayfasında 83 ayrı besin tablosu var ve bunların
/// tamamı menü yükünden geliyor. JSON'da "Besin" geçen ilk değeri almak,
/// başka bir ürünün besin değerlerini bu ürüne yazmak olurdu — uydurma
/// veriden beter, çünkü gerçek ama YANLIŞ ürünün verisi.
///
/// Doğru düğüm <c>pageSpecificData</c>; sayfanın kendi ürünü orada
/// (bkz. <see cref="PageData"/>).
/// </remarks>
internal static partial class IkasProductAttributes
{
    internal readonly record struct Attribute(string Name, string? Type, string? Value);

    /// <summary>
    /// GEÇERLİ ÜRÜNÜN düğümü (<c>pageSpecificData</c>); sayfada yoksa ya da blok bozuksa null.
    /// </summary>
    /// <remarks>
    /// ikas'ın iki teması var. Eskisi veriyi <c>__NEXT_DATA__</c> bloğunda <c>props.pageProps</c> altında, yenisi
    /// <c>__IKAS_DATA__</c> bloğunda <c>window.__IKAS_DATA__ = {…};</c> atamasının kökünde veriyor (Swiss Nutrition,
    /// 26 Aralık 2026). Okuyucu yeni temada "tablo yok" diyordu: 20 üründen 19'unun tablosu sayfada duruyordu.
    ///
    /// <b>Blok, etiketinin kimliğiyle bulunuyor, adın sayfada geçmesiyle değil.</b> Grizzone sayfaya
    /// <c>window.__NEXT_DATA__</c>'yı okuyan kendi betiğini koyunca arama gerçek bloktan önce ona takılıyordu.
    /// </remarks>
    public static JsonElement? PageData(string html)
    {
        foreach (Match blok in VeriBloguRegex().Matches(html))
        {
            if (UrunDugumu(blok.Groups["json"].Value) is { } urun)
                return urun;
        }

        return null;
    }

    private static JsonElement? UrunDugumu(string json)
    {
        try
        {
            // Yalnız ilk değer okunuyor: yeni temada JSON'un ardından ";" geliyor.
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            using var doc = JsonDocument.ParseValue(ref reader);

            var kok = doc.RootElement;
            if (kok.ValueKind == JsonValueKind.Object
                && kok.TryGetProperty("props", out var props)
                && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("pageProps", out var pageProps))
            {
                kok = pageProps;
            }

            return kok.ValueKind == JsonValueKind.Object
                && kok.TryGetProperty("pageSpecificData", out var urun)
                && urun.ValueKind == JsonValueKind.Object
                    ? urun.Clone()
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static IReadOnlyList<Attribute> Read(string html)
    {
        if (PageData(html) is not { } pageData
            || !pageData.TryGetProperty("attributes", out var attributes)
            || attributes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var sonuc = new List<Attribute>();
        foreach (var item in attributes.EnumerateArray())
        {
            if (!item.TryGetProperty("productAttribute", out var meta)
                || !meta.TryGetProperty("name", out var nameEl)
                || nameEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var type = meta.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
                ? typeEl.GetString()
                : null;

            // value HTML tipinde dize, TABLE tipinde dizi olabiliyor —
            // yalnızca dize olanı veriyoruz, tablo tipinin çözümü
            // kaynağa özel (bkz. ProteinOceanScraper'daki gerekçe).
            var value = item.TryGetProperty("value", out var valueEl) && valueEl.ValueKind == JsonValueKind.String
                ? valueEl.GetString()
                : null;

            sonuc.Add(new Attribute(nameEl.GetString()!, type, value));
        }

        return sonuc;
    }

    /// <summary>
    /// GEÇERLİ ÜRÜNÜN açıklama HTML'i (<c>pageSpecificData.description</c>).
    /// </summary>
    /// <remarks>
    /// Bazı ikas mağazaları besin/etken madde tablosunu özellik alanına değil
    /// ürün açıklamasının içine koyuyor (Kiperin, 15 Eylül'de ölçüldü:
    /// <c>attributes</c> dizisinde tablo yok, <c>description</c>'da var).
    /// Aynı düğümden okunuyor, yani menü/öneri yükündeki başka ürünlerin
    /// açıklamaları karışmıyor.
    ///
    /// <b><c>translations[].description</c> BİLEREK OKUNMUYOR.</b> Kiperin'in
    /// kolajen sayfasında aynı tablonun İngilizce kopyası orada duruyor;
    /// Türkçe sitede o değerlerin ve etiketlerin yayınlanması yanlış olurdu.
    /// </remarks>
    public static string? Description(string html) =>
        PageData(html) is { } pageData ? Metin(pageData, "description") : null;

    // Besin tablosunun durduğu alanlar, deneme sırasıyla.
    private static readonly string[] BesinAlanlari = ["besin", "ürün içeriği", "içindekiler"];

    /// <summary>
    /// GEÇERLİ ÜRÜNÜN besin tablosu: tablosu okunan ilk alandan, hiçbirinde yoksa ürün açıklamasından.
    /// </summary>
    /// <remarks>
    /// <b>Alanın adı mağazaya ve temaya göre değişiyor.</b> Swiss Nutrition'ın yeni temasında tablo çoğu üründe "Ürün
    /// İçeriği"nde (canlıdaki 31 sayfanın 18'inde "Besin İçeriği" hiç yok), GNC'de ve Grizzone'un PUMPSHOT'ında
    /// "İçindekiler"de. Aynı adlı alan başka üründe düz metin olabiliyor: tablosu yoksa sıradakine geçiliyor.
    ///
    /// Açıklamadaki tablo yalnız başlığı besin tablosu olduğunu söylüyorsa alınıyor (bkz.
    /// <see cref="HtmlNutritionExtractor.BesinBaslikliTablolar"/>).
    /// </remarks>
    public static (string? Json, decimal? Protein, decimal? PorsiyonGram) BesinTablosu(string html)
    {
        var attributes = Read(html);
        foreach (var alan in BesinAlanlari)
        {
            var okunan = HtmlNutritionExtractor.MultiColumnNutrition(Dugum(ValueOf(attributes, alan)));
            if (okunan.Json is not null)
                return okunan;
        }

        return HtmlNutritionExtractor.MultiColumnNutrition(
            HtmlNutritionExtractor.BesinBaslikliTablolar(Dugum(Description(html))), _ => true);
    }

    private static HtmlNode Dugum(string? html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html ?? "");
        return doc.DocumentNode;
    }

    internal readonly record struct TableCell(string Row, string Column, string Value);

    /// <summary>Bir TABLE alanı: adı ve dolu hücreleri.</summary>
    internal sealed record TableAttribute(string Name, IReadOnlyList<TableCell> Cells);

    /// <summary>
    /// GEÇERLİ ÜRÜNÜN sayfada varsayılan gösterilen TABLE alanları, hücre hücre:
    /// önce seçili varyantınkiler, sonra ürün düzeyindekiler.
    /// </summary>
    /// <remarks>
    /// <b>Değer tek başına OKUNAMAZ, şablonla birlikte okunur.</b> ikas TABLE
    /// değerini <c>{colId, rowId, value}</c> listesi olarak (üstelik JSON
    /// DİZESİ içinde) veriyor; satır ve sütun ADLARI aynı alanın
    /// <c>productAttribute.tableTemplate</c> düğümünde duruyor
    /// (ProteinOcean, 15 Eylül'de ölçüldü: "Protein" satırı, "25 g servis
    /// için" sütunu). Bu depoda bir süre "etiket eşlemesi veride yok" diye
    /// yazılıydı; eşleme vardı, yalnızca şablona bakılmamıştı.
    ///
    /// Şablonda karşılığı olmayan kimlik taşıyan hücre ATLANIYOR — adını
    /// tahmin etmek, değeri yanlış satıra yazmak demek.
    ///
    /// <b>VARYANT DÜZEYİ DE OKUNUYOR, ÖNCE O (28 Kasım).</b> ikas tabloyu ürüne de
    /// varyanta da bağlayabiliyor. ProteinOcean'da çoğu tozun tablosu yalnızca
    /// varyantlarda (Whey Protein'de her aroma × boy kendi tablosunu taşıyor) ve
    /// yalnız ürün düzeyine bakan okuma onları hiç görmüyordu. Sayfa seçili
    /// varyantınkini gösteriyor: aynı tablo iki düzeyde de doluyken (Pump: ürün
    /// düzeyinde "Turunç Ekstresi 430 mg", varyantta "340 mg") sayfanın görünen
    /// metni varyantınkiyle eşleşti. Seçili varyant <c>selectedVariantValues</c>'tan;
    /// seçim yoksa ya da eşleşmezse ilk varyant.
    ///
    /// Dolu hücresi olmayan (ya da değeri <c>null</c>) tablo listeye girmiyor: veri
    /// taşımıyor, ürün düzeyindeki aynı adlı tabloyu da gölgelemesin.
    /// </remarks>
    public static IReadOnlyList<TableAttribute> Tables(string html)
    {
        if (PageData(html) is not { } pageData)
            return [];

        var sonuc = new List<TableAttribute>();
        if (SeciliVaryant(pageData) is { } varyant && varyant.TryGetProperty("attributes", out var varyantAlanlari))
            TablolariEkle(varyantAlanlari, sonuc);
        if (pageData.TryGetProperty("attributes", out var urunAlanlari))
            TablolariEkle(urunAlanlari, sonuc);

        return sonuc;
    }

    /// <summary>Adı verilen parçayı içeren ilk tablonun hücreleri; yoksa boş.</summary>
    /// <remarks>
    /// Sıra <see cref="Tables"/>'ınki: aynı tablo iki düzeyde de varsa varyantınki gelir.
    /// </remarks>
    public static IReadOnlyList<TableCell> CellsOf(IReadOnlyList<TableAttribute> tables, string namePart)
    {
        var aranan = Katla(namePart);
        return tables.FirstOrDefault(t => Katla(t.Name).Contains(aranan, StringComparison.Ordinal))?.Cells ?? [];
    }

    private static JsonElement? SeciliVaryant(JsonElement pageData)
    {
        if (!pageData.TryGetProperty("variants", out var variants)
            || variants.ValueKind != JsonValueKind.Array
            || variants.GetArrayLength() == 0)
        {
            return null;
        }

        var secili = Kimlikler(pageData, "selectedVariantValues");
        if (secili.Count > 0)
        {
            foreach (var variant in variants.EnumerateArray())
            {
                if (secili.IsSubsetOf(Kimlikler(variant, "variantValues")))
                    return variant;
            }
        }

        return variants[0].ValueKind == JsonValueKind.Object ? variants[0] : null;
    }

    private static HashSet<string> Kimlikler(JsonElement element, string property)
    {
        var kimlikler = new HashSet<string>(StringComparer.Ordinal);
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(property, out var list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return kimlikler;
        }

        foreach (var entry in list.EnumerateArray())
        {
            if (Metin(entry, "id") is { } id)
                kimlikler.Add(id);
        }

        return kimlikler;
    }

    private static void TablolariEkle(JsonElement attributes, List<TableAttribute> sonuc)
    {
        if (attributes.ValueKind != JsonValueKind.Array)
            return;

        foreach (var item in attributes.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("productAttribute", out var meta)
                || Metin(meta, "type") != "TABLE"
                || Metin(meta, "name") is not { } ad
                || !meta.TryGetProperty("tableTemplate", out var template)
                || !item.TryGetProperty("value", out var valueEl))
            {
                continue;
            }

            var hucreler = Hucreler(template, valueEl);
            if (hucreler.Count > 0)
                sonuc.Add(new TableAttribute(ad, hucreler));
        }
    }

    private static List<TableCell> Hucreler(JsonElement template, JsonElement valueEl)
    {
        var sonuc = new List<TableCell>();
        if (valueEl.ValueKind is not (JsonValueKind.String or JsonValueKind.Array))
            return sonuc;

        var satirlar = Adlar(template, "rows");
        var sutunlar = Adlar(template, "columns");

        JsonDocument cellsDoc;
        try
        {
            cellsDoc = valueEl.ValueKind == JsonValueKind.String
                ? JsonDocument.Parse(valueEl.GetString()!)
                : JsonDocument.Parse(valueEl.GetRawText());
        }
        catch (JsonException)
        {
            // Bozuk tek bir tablo sayfanın öbür tablolarını düşürmesin.
            return sonuc;
        }

        using (cellsDoc)
        {
            if (cellsDoc.RootElement.ValueKind != JsonValueKind.Array)
                return sonuc;

            foreach (var cell in cellsDoc.RootElement.EnumerateArray())
            {
                var rowId = Metin(cell, "rowId");
                var colId = Metin(cell, "colId");
                var value = Metin(cell, "value")?.Trim();
                if (rowId is null || colId is null || string.IsNullOrEmpty(value)
                    || !satirlar.TryGetValue(rowId, out var satir)
                    || !sutunlar.TryGetValue(colId, out var sutun))
                {
                    continue;
                }

                sonuc.Add(new TableCell(satir, sutun, value));
            }
        }

        return sonuc;
    }

    private static Dictionary<string, string> Adlar(JsonElement template, string property)
    {
        var adlar = new Dictionary<string, string>(StringComparer.Ordinal);
        if (template.ValueKind != JsonValueKind.Object
            || !template.TryGetProperty(property, out var list)
            || list.ValueKind != JsonValueKind.Array)
        {
            return adlar;
        }

        foreach (var entry in list.EnumerateArray())
        {
            if (Metin(entry, "id") is { } id && Metin(entry, "name") is { } name)
                adlar.TryAdd(id, name.Trim());
        }

        return adlar;
    }

    private static string? Metin(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Adı verilen parçayı içeren ilk alanın değeri.
    /// </summary>
    /// <remarks>
    /// Karşılaştırma Türkçe'ye göre ELLE katlanıyor: kaynak adı "BESİN
    /// DEĞERLERİ" diye büyük harfle de yazabiliyor ve .NET'in invariant
    /// küçültmesi noktalı İ'yi çevirmiyor — <c>OrdinalIgnoreCase</c> ile
    /// "besin" araması o yazımı KAÇIRIRDI. (Grizzone'un kataloğu zaten
    /// tamamen büyük harf, bkz. GrizzoneScraper.)
    /// </remarks>
    public static string? ValueOf(IReadOnlyList<Attribute> attributes, string namePart)
    {
        var aranan = Katla(namePart);

        foreach (var attribute in attributes)
        {
            if (Katla(attribute.Name).Contains(aranan, StringComparison.Ordinal))
                return attribute.Value;
        }

        return null;
    }

    private static string Katla(string text) =>
        text.Replace('İ', 'i').Replace('I', 'ı').ToLowerInvariant();

    [GeneratedRegex(
        @"<script\b[^>]*\bid\s*=\s*[""']?__(?:NEXT|IKAS)_DATA__\b[^>]*>(?:\s*window\.__IKAS_DATA__\s*=)?(?<json>.*?)</script>",
        RegexOptions.Singleline)]
    private static partial Regex VeriBloguRegex();
}
