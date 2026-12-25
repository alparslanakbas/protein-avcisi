using System.Globalization;
using System.Text.RegularExpressions;
using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Images;
using Microsoft.EntityFrameworkCore;

namespace IndirimTakip.Infrastructure.Deals;

/// <summary>Birim fiyatı hesaplamak için bir üründen gereken kadarı.</summary>
internal sealed record DegerAdayi(
    int Id,
    string Marka,
    string Ad,
    string? Kategori,
    string? Boy,
    decimal? PorsiyonGrami,
    int? PaketServisi,
    decimal? PorsiyonProteini,
    decimal Fiyat,
    bool? Stokta);

// Birim fiyata göre sıralanan listeler: servis başı (protein hesaplayıcı, inceleme sayfası) ve gram başı (takviye
// dozu sayfaları).
//
// 25 Aralık 2026'ya kadar ikisi de kategorinin yalnız bir dilimini diziyordu: hesaplayıcı indirim oranına göre gelen
// ilk 500 ürünü, doz sayfası ilk 100'ü. "En uygun" diye gösterilen liste protein tozunda servisi bilinen 531 ürünün
// 285'ini, kreatinde ağırlığı bilinen 290 ürünün 82'sini görüyordu ve hangilerini gördüğü o günkü indirimlere bağlıydı.
// Artık kategorinin tamamı sıralanıyor. Tablonun anlattığı şey olmayanlar (protein tozları arasındaki kolajen ve
// atıştırmalık, kreatin karışımları), setler ve porsiyon bilgisi kendi içinde çelişen ürünler listeye girmiyor;
// girdiklerinde ilk sıraları onlar alıyordu.
//
// Hesap bellekte: paket ağırlığı Size metninden okunuyor, SQL'e çevrilemiyor. Kategori başına en çok ~1.200 küçük satır.
public partial class DealsQueryService
{
    internal const string ServisBasinaSirala = "per_serving";

    public Task<PagedResult<DealDto>> GetBestValuePerServingAsync(
        string category,
        string[]? brands,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        GetDealsAsync(
            referenceWindowDays: PriceSummaryRefresher.WindowDays,
            brands: brands,
            categories: [category],
            sellers: null,
            search: search,
            minPrice: null,
            maxPrice: null,
            onlyDiscounted: false,
            onlyStoreDiscounted: false,
            sortBy: ServisBasinaSirala,
            page: page,
            pageSize: pageSize,
            cancellationToken,
            // Kategori zaten sabit; eşanlamlı genişletme burada aramayı
            // işlevsiz kılıyordu (bkz. parametrenin kendi açıklaması).
            expandSearchSynonyms: false);

    // Hesaplayıcı sayfasındaki marka süzgeci için: tabloda GERÇEKTEN ürünü
    // olan markalar. Genel /api/filters listesini kullanmak yanıltıcı olurdu:
    // bir markanın o kategoride ürünü olsa bile porsiyon verisi yoksa marka
    // seçildiğinde tablo boş gelirdi.
    public async Task<IReadOnlyList<string>> GetBestValueBrandsAsync(
        string category,
        CancellationToken cancellationToken = default)
    {
        var adaylar = await GuncelUrunler()
            .Where(p => p.Category == category)
            .Select(p => new DegerAdayi(
                p.Id, p.Brand!.Name, p.Name, p.Category, p.Size, p.ServingSizeGrams, p.ServingsPerPackage,
                p.ProteinPerServingGrams, p.LatestPrice!.Value, p.InStock))
            .ToListAsync(cancellationToken);

        return ServisFiyatinaGoreSirala(adaylar).Select(a => a.Marka).Distinct().Order().ToList();
    }

    /// <summary>Gram fiyatına göre bir takviyenin bütün ürünleri; ağırlığı bilinmeyen listede yok.</summary>
    /// <param name="category">Boş olabilir: bazı takviyelerin (betain) kategorisi yok, yalnız ada bakılıyor.</param>
    /// <param name="terms">Ürün adında en az biri geçmeli; boşsa kategorinin tamamı.</param>
    public async Task<IReadOnlyList<PricePerGramDto>> GetPricePerGramAsync(
        string? category, IReadOnlyCollection<string> terms, CancellationToken cancellationToken = default)
    {
        var sorgu = GuncelUrunler();
        if (category is not null)
            sorgu = sorgu.Where(p => p.Category == category);

        var terimler = terms.Select(NormalizeSearchText).Where(t => t.Length > 0).ToArray();
        if (terimler.Length > 0)
            sorgu = sorgu.Where(p => terimler.Any(t => p.Name.ToLower().Replace("ı", "i").Contains(t)));

        var satirlar = await sorgu
            .Select(p => new
            {
                Aday = new DegerAdayi(
                    p.Id, p.Brand!.Name, p.Name, p.Category, p.Size, p.ServingSizeGrams, p.ServingsPerPackage,
                    p.ProteinPerServingGrams, p.LatestPrice!.Value, p.InStock),
                p.ImageUrl,
                p.LocalImagePath,
            })
            .ToListAsync(cancellationToken);

        return satirlar
            .Where(s => TabloyaGirer(s.Aday))
            .Select(s => (Satir: s, Gram: PaketGrami(s.Aday)))
            .Where(x => x.Gram is > 0)
            // En ucuz diye gösterilen satın alınabilir olmalı: satışta olmayanlar sonda (listelerdeki kural).
            .OrderBy(x => x.Satir.Aday.Stokta == false)
            .ThenBy(x => x.Satir.Aday.Fiyat / x.Gram!.Value)
            .ThenBy(x => x.Satir.Aday.Id)
            .Select(x => new PricePerGramDto(
                x.Satir.Aday.Id,
                x.Satir.Aday.Ad,
                x.Satir.Aday.Marka,
                ProductImageStore.GenelAdres(x.Satir.LocalImagePath, gorselTabanAdresi) ?? x.Satir.ImageUrl,
                x.Gram!.Value,
                x.Satir.Aday.Fiyat,
                x.Satir.Aday.Stokta))
            .ToList();
    }

    // Liste sorgularıyla aynı taban: aktif marka, gizlenmemiş ürün (global sorgu filtresi), 48 saat içinde taranmış.
    private IQueryable<Product> GuncelUrunler()
    {
        var bayatlikSiniri = DateTimeOffset.UtcNow.Subtract(StaleThreshold);
        return db.Products.AsNoTracking().Where(p =>
            p.Brand!.IsActive
            && p.LatestPrice != null && p.LatestPrice > 0
            && p.LatestScrapedAt != null && p.LatestScrapedAt >= bayatlikSiniri);
    }

    internal static List<DegerAdayi> ServisFiyatinaGoreSirala(IEnumerable<DegerAdayi> adaylar) =>
        adaylar
            .Where(a => a.Fiyat > 0 && TabloyaGirer(a))
            .Select(a => (Aday: a, Servis: PaketServisi(a)))
            // Tek servislik saşe bir paket değil; birden az çıkıyorsa veri zaten tutarsız.
            .Where(x => x.Servis is >= 2)
            .OrderBy(x => x.Aday.Stokta == false)
            .ThenBy(x => x.Aday.Fiyat / x.Servis!.Value)
            // Eşitlik bozucu: sıra istekten isteğe değişirse sayfalamada ürün iki kez görünür ya da hiç görünmez.
            .ThenBy(x => x.Aday.Id)
            // Aynı ürünün aromaları ve bayileri tek satır: dokuz aroması olan bir ürün ilk sayfayı tek başına
            // dolduruyordu. Stokta olan aroma öne geçiyor.
            .DistinctBy(x => (x.Aday.Marka, x.Aday.Fiyat, x.Servis))
            .Select(x => x.Aday)
            .ToList();

    private static bool TabloyaGirer(DegerAdayi aday) =>
        !ValuePickRanker.IsBundle(aday.Ad) && !ValuePickRanker.IsOtherProduct(aday.Kategori, aday.Ad, aday.Marka);

    // Bir paketten kaç servis çıktığı. İki kaynak var, öncelik sırasıyla:
    // (1) markanın DOĞRUDAN beyan ettiği servis sayısı (ProteinOcean'ın
    // variant "Servis" özelliği): türetilmiş değil, en güvenilir kaynak;
    // (2) paket gramajı ÷ porsiyon büyüklüğü. İkisi de yoksa ürün listeye hiç
    // girmiyor: "30 gr = 1 servis" gibi bir varsayım bu projede hiç yapılmadı.
    //
    // İki kaynak da varsa birbirini tutmalı: 990 g'lık paket, 33 g porsiyon ve "60 servis" aynı anda doğru olamaz,
    // hangisinin yanlış olduğunu da bilmiyoruz. Böyle ürünler olduğundan ucuz görünüp listenin başına çıkıyordu.
    internal static decimal? PaketServisi(DegerAdayi aday)
    {
        var hesaplanan = PorsiyonInandirici(aday) && BoydanGram(aday) is { } gram ? gram / aday.PorsiyonGrami!.Value : (decimal?)null;
        if (aday.PaketServisi is not > 0)
            return hesaplanan;

        var beyan = (decimal)aday.PaketServisi.Value;
        return hesaplanan is null || (hesaplanan >= beyan * 0.75m && hesaplanan <= beyan * 1.33m) ? beyan : null;
    }

    // Porsiyonun neredeyse tamamı protein olamaz: açıklamadaki "servisinde 24 gram protein" porsiyon sanılmış. Amino
    // asitlerde olur, orada porsiyonun kendisi protein sayılıyor.
    private static bool PorsiyonInandirici(DegerAdayi aday) =>
        aday.PorsiyonGrami is > 0
        && (aday.Kategori == "amino-asitler" || aday.PorsiyonProteini is not { } protein || protein < aday.PorsiyonGrami * 0.92m);

    // Paketteki toplam gram: önce boy, yoksa servis sayısı × porsiyon. ProteinOcean'da boy hiç gelmiyor ama ikisi de
    // markanın kendi verisi, çarpım tahmin değil.
    internal static decimal? PaketGrami(DegerAdayi aday) =>
        BoydanGram(aday)
        ?? (aday.PaketServisi is > 0 && aday.PorsiyonGrami is > 0 ? aday.PaketServisi.Value * aday.PorsiyonGrami.Value : null);

    // Birim hatası ("3000 Kg") ürünü listenin başına koyardı; üst sınırı aşan ağırlık bilinmiyor sayılıyor.
    private static decimal? BoydanGram(DegerAdayi aday) =>
        ParsePackageGrams(aday.Boy) is { } gram && gram <= ValuePickRanker.MaxGrams(aday.Kategori) ? gram : null;

    // "900 Gr" / "2 Kg" gibi metinleri grama çevirir. Kapsül/adet/ml gibi
    // birimlerde servis başı gram hesabı anlamsız olurdu — null dönüp o
    // ürünler listeye hiç girmiyor. ValuePickRanker de kullanıyor (aynı kural).
    internal static decimal? ParsePackageGrams(string? size)
    {
        if (string.IsNullOrWhiteSpace(size))
            return null;

        var match = PackageSizeRegex().Match(size.Trim());
        if (!match.Success)
            return null;

        if (!decimal.TryParse(
                match.Groups["value"].Value.Replace(',', '.'),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out var value) || value <= 0)
        {
            return null;
        }

        return match.Groups["unit"].Value.Equals("kg", StringComparison.OrdinalIgnoreCase)
            ? value * 1000
            : value;
    }

    [GeneratedRegex(@"^(?<value>\d+(?:[.,]\d+)?)\s*(?<unit>gr|kg)$", RegexOptions.IgnoreCase)]
    private static partial Regex PackageSizeRegex();
}
