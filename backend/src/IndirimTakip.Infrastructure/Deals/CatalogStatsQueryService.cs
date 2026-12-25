using IndirimTakip.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// Liste sorgusunun süzgeç/sıralama/sayfalama hattını KULLANMAYAN katalog
/// sorguları: sitemap, ana sayfa ve marka istatistikleri, kategori fiyat
/// özeti, süzgeç seçenekleri.
/// </summary>
/// <remarks>
/// <b>NEDEN AYRI (güvenlik/mimari incelemesi, 26 Eylül).</b> DealsQueryService
/// 1.132 satıra ve 13 genel metoda çıkmıştı; bu depoda iki kez canlıyı
/// düşürmüş bir dosyada, liste hattına hiç girmeyen metotlar yalnızca gürültü.
/// Buradakiler oradan yalnızca bayatlık eşiğini ve satıcı etiketlerini
/// paylaşıyor. TAŞIMA SAF: gövdeler birebir aynı; uçların JSON çıktıları ve
/// rota meta verileri taşıma öncesi ve sonrası karşılaştırıldı.
/// </remarks>
public sealed class CatalogStatsQueryService(AppDbContext db)
{
    // sitemap.xml üretimi için hafif bir liste — DealDto'daki fiyat
    // hesaplarına gerek yok, sadece URL kurmak için Id ve son tarama
    // zamanı (lastmod) yeterli. Donmuş/hayalet ürünler burada da hariç
    // tutuluyor (bkz. StaleThreshold) — aksi halde sitemap, artık site
    // içinde hiçbir yerden linklenmeyen (kategori/marka listelerinde
    // görünmeyen) URL'leri Google'a "tara" diye bildirmeye devam ederdi.
    public async Task<IReadOnlyList<SitemapEntryDto>> GetSitemapEntriesAsync(CancellationToken cancellationToken = default)
    {
        var staleSince = DateTimeOffset.UtcNow.Subtract(DealsQueryService.StaleThreshold);

        // Aynı ürünün ikincil kopyaları sitemap'e GİRMİYOR — Google'a
        // indekslemesi için kopya sayfa bildirmenin anlamı yok (bkz.
        // KopyaUrunHaritasi).
        var kopyalar = await KopyaUrunHaritasi.OlusturAsync(db, cancellationToken);
        var ikincilIdler = kopyalar.Keys.ToList();

        return await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive
                && !ikincilIdler.Contains(p.Id)
                && p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.ScrapedAt).FirstOrDefault() >= staleSince
            select new SitemapEntryDto(
                p.Id,
                p.Name,
                // <lastmod> için son TARAMA değil, içeriğin son gerçekten
                // değiştiği an. Tarama 6 saatte bir tüm katalogu ölçtüğü için
                // eskiden bütün adresler aynı damgayı taşıyordu ve Google
                // sinyali yok sayıyordu (bkz. Product.ContentUpdatedAt).
                p.ContentUpdatedAt
                    ?? p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.ScrapedAt).FirstOrDefault(),
                p.Description != null || p.NutritionJson != null))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Listelerin gösterdiği ürünler: markası aktif ve hâlâ taranıyor (donmuş/hayalet kayıtlar gizli, bkz.
    /// StaleThreshold). Fiyatları her taramadan sonra yazılan özet kolonlarında (<see cref="PriceSummaryRefresher"/>).
    /// </summary>
    private IQueryable<Product> GuncelUrunler()
    {
        var staleSince = DateTimeOffset.UtcNow.Subtract(DealsQueryService.StaleThreshold);
        return db.Products.AsNoTracking().Where(p => p.Brand!.IsActive && p.LatestScrapedAt >= staleSince);
    }

    // Listelerin indirim süzgeci ve "son 30 günün en düşüğü" rozetiyle aynı koşullar.
    private static IQueryable<Product> Indirimliler(IQueryable<Product> urunler) =>
        urunler.Where(p => p.LatestPrice < p.ReferencePrice30);

    private static IQueryable<Product> OtuzGununDibindekiler(IQueryable<Product> urunler) =>
        urunler.Where(p => p.LatestPrice <= p.LowestPrice30 && p.LowestPrice30 < p.ReferencePrice30);

    // Ana sayfadaki "canlı tarama şeridi" için özet sayılar. Sayımı veritabanı yapıyor, ağdan yalnız sayılar geçiyor.
    //
    // Son fiyat ile pencerenin en yükseği ve en düşüğü her ürün için PriceHistories'ten aranıyordu: canlıda 4,2 sn
    // (25 Aralık, 2,1 milyon satır). Önbellek bir saatte doluyor, taramalar altı saatte bir; arada önbelleğe düşen
    // ziyaretçi bunu bekliyordu. Özet kolonlarından ~10 ms, üstelik listelerle ayrışamıyor.
    public async Task<HomepageStatsDto> GetHomepageStatsAsync(CancellationToken cancellationToken = default)
    {
        var urunler = GuncelUrunler();

        return new HomepageStatsDto(
            await urunler.CountAsync(cancellationToken),
            await Indirimliler(urunler).CountAsync(cancellationToken),
            await OtuzGununDibindekiler(urunler).CountAsync(cancellationToken),
            await db.Products.MaxAsync(p => p.LatestScrapedAt, cancellationToken));
    }

    // Marka sayfasına özgün, kendi verimize dayanan istatistik bölümü için —
    // GetHomepageStatsAsync'in marka filtreli hali. Rakip analizinde marka
    // sayfalarının (bizde ve rakipte) en zayıf halka olduğu görüldü — marka
    // hakkında kopyalanmış bir tarihçe/vizyon metni yerine, sadece bizde olan
    // gerçek veriyi (indirim sıklığı/derinliği) göstermek tercih edildi.
    // category verilirse istatistikler markanın YALNIZCA o kategorideki
    // ürünleriyle hesaplanır — marka × kategori sayfaları bu şekilde kendi
    // verisine kavuşuyor.
    public async Task<BrandStatsDto> GetBrandStatsAsync(
        string brandName, string? category = null, CancellationToken cancellationToken = default)
    {
        var urunler = GuncelUrunler()
            .Where(p => p.Brand!.Name == brandName && (category == null || p.Category == category));

        var totalProducts = await urunler.CountAsync(cancellationToken);
        var discountCount = await Indirimliler(urunler).CountAsync(cancellationToken);
        var averageDiscountPercent = discountCount > 0
            ? Math.Round(
                await Indirimliler(urunler).AverageAsync(
                    p => (double)((p.ReferencePrice30!.Value - p.LatestPrice!.Value) / p.ReferencePrice30.Value * 100), cancellationToken),
                1)
            : (double?)null;
        var thirtyDayLowCount = await OtuzGununDibindekiler(urunler).CountAsync(cancellationToken);

        var lastScanAt = totalProducts > 0
            ? await db.Products.Where(p => p.Brand!.Name == brandName).MaxAsync(p => p.LatestScrapedAt, cancellationToken)
            : null;
        var averagePrice = await urunler.AverageAsync(p => p.LatestPrice, cancellationToken);

        return new BrandStatsDto(
            totalProducts, discountCount, thirtyDayLowCount, averageDiscountPercent, lastScanAt,
            averagePrice is null ? null : Math.Round(averagePrice.Value, 2));
    }

    // Ürün incelemesi sayfası için — aynı kategorideki aktif ürünlerin güncel
    // fiyat ortalaması/aralığı. Sadece skaler agregasyon (AverageAsync/Min/Max),
    // ürün satırları hiç .NET tarafına çekilmiyor (GetHomepageStatsAsync'teki
    // aynı "CountAsync, hiç satır yok" desende).
    public async Task<CategoryPriceStatsDto?> GetCategoryPriceStatsAsync(string category, CancellationToken cancellationToken = default)
    {
        var staleSince = DateTimeOffset.UtcNow.Subtract(DealsQueryService.StaleThreshold);

        var latestPrices = (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive && p.Category == category
            let latest = p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).FirstOrDefault()
            where latest != null && latest.ScrapedAt >= staleSince
            select latest.Price);

        var count = await latestPrices.CountAsync(cancellationToken);
        if (count == 0) return null;

        var avg = await latestPrices.AverageAsync(cancellationToken);
        var min = await latestPrices.MinAsync(cancellationToken);
        var max = await latestPrices.MaxAsync(cancellationToken);

        return new CategoryPriceStatsDto(count, Math.Round(avg, 2), min, max);
    }

    public async Task<FilterOptionsDto> GetFilterOptionsAsync(CancellationToken cancellationToken = default)
    {
        // Distinct: aynı ada sahip iki marka kaydı oluşabiliyor. Bu, iki
        // taramanın aynı anda çalışıp ikisinin de "marka yok, oluştur"
        // demesinden kaynaklanıyor (kalıcı çözüm ada benzersiz indeks olurdu).
        // Kullanıcı arayüzünde aynı marka iki çip olarak görünmemeli.
        //
        // Ürünü kalmayan marka (ürünleri başka bir kayda taşınınca) listeye girmiyor: marka dizini, site haritası ve
        // karşılaştırma sayfaları bu listeden kuruluyor, boş sayfa üretirlerdi.
        var brands = await db.Brands
            .AsNoTracking()
            .Where(b => b.IsActive && b.Products.Any())
            .Select(b => b.Name)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(cancellationToken);

        var categories = await db.Products
            .AsNoTracking()
            .Where(p => p.Category != null)
            .Select(p => p.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync(cancellationToken);

        // Yalnızca gerçekten bayi ürünü varsa satıcı filtresi anlamlı; hepsi
        // markanın kendi sitesindense filtre gösterilmemeli (arayüz boş
        // listede kutuyu gizliyor). Bayi ADLARI listelenmiyor — filtre iki
        // seçenekli, gerekçe için bkz. DealerSellerLabel.
        var bayiUrunuVar = await db.Products
            .AsNoTracking()
            .AnyAsync(p => p.Seller != null, cancellationToken);

        List<string> sellers = bayiUrunuVar
            ? [DealsQueryService.BrandDirectSellerLabel, DealsQueryService.DealerSellerLabel]
            : [];

        return new FilterOptionsDto(brands, categories, sellers);
    }
}
