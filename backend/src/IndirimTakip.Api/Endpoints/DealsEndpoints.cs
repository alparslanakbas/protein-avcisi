using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure;
using IndirimTakip.Infrastructure.Articles;
using IndirimTakip.Infrastructure.Coupons;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Scraping;
using IndirimTakip.Infrastructure.Subscribers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IndirimTakip.Api.Endpoints;

// Katalog okuma uçları: indirim/ürün listeleri, marka ve kategori
// istatistikleri, sitemap. Hepsi genel veri önbelleğine tabi.
internal static class DealsEndpoints
{
    public static void MapDealsEndpoints(this WebApplication app, string cachePolicy)
    {
        // /api/deals, /api/products, /api/store-deals aynı sorgu parametrelerini
        // kabul edip sadece onlyDiscounted/onlyStoreDiscounted bayraklarıyla
        // ayrışıyordu — üç yerde neredeyse birebir kopya kod yerine tek bir yerden.
        void MapDealsQueryEndpoint(string route, bool onlyDiscounted, bool onlyStoreDiscounted)
        {
            app.MapGet(route, async (
                // sellers: ürünün satın alındığı yer (marka/üretici ile aynı şey değil).
                // "Markanın kendi sitesi" etiketi DealsQueryService'te NULL'a çevriliyor.
                DealsQueryService deals, string[]? brands, string[]? categories, string[]? sellers, string? search,
                decimal? minPrice, decimal? maxPrice, string? sortBy, int? page, int? pageSize,
                // Belirli bir bileşeni arayan sayfalar (ör. "Beta-Alanine Dozu"
                // hesaplayıcısı) eşanlamlı genişletmeyi KAPATABİLİR: "alanine"
                // araması, o kelime amino-asitler kategorisinin anahtar
                // kelimelerinden biri olduğu için kategorinin TAMAMINI döndürüyordu
                // (arginin ürünleri beta-alanine sayfasında listeleniyordu).
                bool? expandSynonyms,
                // Marka sayfası bunu true gönderiyor: markanın kendi mağazası varsa
                // yalnızca onu göster (bkz. DealsQueryService.GetDealsAsync).
                bool? preferBrandStore,
                CancellationToken ct) =>
            {
                // Pencere SABİT 30 gün. Site bu uçlara days göndermiyor ve 30
                // dışındaki her değer ürün başına alt sorgulu eski yola
                // düşüyordu: days=31 tek istekte 6,1 sn (normali 0,7 sn; 25 Eylül,
                // canlı). days imzadan da ÇIKARILDI (26 Eylül): önbellek anahtarı
                // imzadaki parametrelerden kuruluyor, kullanılmayan bir days
                // orada kalsaydı ?days=<rastgele> önbelleği yine atlatırdı.
                const int windowDays = 30;
                var result = await deals.GetDealsAsync(
                    windowDays, brands, categories, sellers, EndpointHelpers.NormalizeSearch(search), minPrice, maxPrice,
                    onlyDiscounted, onlyStoreDiscounted, sortBy,
                    EndpointHelpers.NormalizePage(page), EndpointHelpers.NormalizePageSize(pageSize), ct,
                    expandSearchSynonyms: expandSynonyms ?? true,
                    preferBrandStore: preferBrandStore ?? false);
                return Results.Ok(result);
            }).CacheOutput(cachePolicy);
        }

        MapDealsQueryEndpoint("/api/deals", onlyDiscounted: true, onlyStoreDiscounted: false);
        MapDealsQueryEndpoint("/api/products", onlyDiscounted: false, onlyStoreDiscounted: false);
        // Markanın kendi beyan ettiği (doğrulanmamış) kampanya/indirim fiyatına sahip ürünler.
        MapDealsQueryEndpoint("/api/store-deals", onlyDiscounted: false, onlyStoreDiscounted: true);

        // Marka karşılaştırma sayfaları için — kategori bazında ortalama fiyat.
        // brand1/brand2 nullable — ASP.NET Core minimal API'de non-nullable bir string
        // query parametresi bile eksik gönderilince null olarak bind edilebiliyor
        // (route parametrelerinin aksine query parametreleri otomatik zorunlu değil);
        // kontrol olmadan GetBrandComparisonAsync içindeki .ToLower() çağrısı
        // NullReferenceException'a düşüp 500 dönüyordu — TestSprite'ın otomatik
        // testinde yakalandı (bkz. CLAUDE.md).
        // Marka sayfasına özgün veri: 30 günlük fiyat hareketi ve toz kategorilerde kilogram
        // fiyatının sitedeki bütün markalara göre konumu (bkz. GetBrandInsightsAsync).
        app.MapGet("/api/brand-insights", async (string? brand, DealsQueryService deals, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(brand))
                return Results.BadRequest(new { message = "brand parametresi gerekli." });

            var result = await deals.GetBrandInsightsAsync(brand, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        }).CacheOutput(cachePolicy);

        app.MapGet("/api/brand-comparison", async (
            string? brand1, string? brand2, DealsQueryService deals, CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(brand1) || string.IsNullOrWhiteSpace(brand2))
                return Results.BadRequest(new { message = "brand1 ve brand2 parametreleri gerekli." });

            var result = await deals.GetBrandComparisonAsync(brand1, brand2, ct);
            if (result is null)
                return Results.NotFound();

            // Gerçek indirim sayısı ve derinliği marka sayfasıyla AYNI hesap: iki sayfa
            // aynı marka için farklı sayı göstermesin.
            return Results.Ok(result with
            {
                Brand1Stats = await katalog.GetBrandStatsAsync(result.Brand1, cancellationToken: ct),
                Brand2Stats = await katalog.GetBrandStatsAsync(result.Brand2, cancellationToken: ct),
            });
        }).CacheOutput(cachePolicy);

        // Protein ihtiyacı hesaplayıcısının "servis başı en uygun ürünler" tablosu —
        // hesap Size metnini ayrıştırmayı gerektirdiği için SQL'e çevrilemiyor,
        // serviste bellek içinde yapılıyor; buradan yalnızca ilk N ürün dönüyor
        // (sayfanın tüm kategoriyi çekmesi SSR çıktısını 451 KB'a çıkarıyordu).
        app.MapGet("/api/best-value-per-serving", async (
            string? category,
            string[]? brands,
            string? search,
            int? page,
            int? pageSize,
            DealsQueryService deals,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(category))
                return Results.BadRequest(new { message = "category parametresi gerekli." });

            var result = await deals.GetBestValuePerServingAsync(
                category,
                brands is { Length: > 0 } ? brands : null,
                string.IsNullOrWhiteSpace(search) ? null : EndpointHelpers.NormalizeSearch(search),
                EndpointHelpers.NormalizePage(page),
                EndpointHelpers.NormalizePageSize(pageSize),
                ct);

            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // "Hangi takviye?" sayfalarının ürün listesi: kategoride kilogram
        // fiyatına göre, her markadan bir ürün (bkz. ValuePickRanker).
        // Kategori ve tür kapalı listeden: serbest metin kabul edilseydi her
        // uydurma değer önbellekte ayrı bir girdi açardı.
        app.MapGet("/api/value-picks", async (
            string? category, string? type, int? count, ValuePicksQueryService picks, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(category) || !ProductAttributeParser.CategorySlugs.Contains(category))
                return Results.BadRequest(new { message = "Geçerli bir category parametresi gerekli." });
            if (type is not null && !ValuePickRanker.IsValidType(category, type))
                return Results.BadRequest(new { message = "Bu kategoride böyle bir type yok." });

            var result = await picks.GetAsync(
                category, type, Math.Clamp(count ?? ValuePickRanker.DefaultCount, 1, ValuePickRanker.MaxCount), ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Marka × kategori kesişim sayfaları (/marka/:brand/:category) — sitemap ve
        // iç linkler yalnızca gerçekten ürünü olan çiftleri kullanıyor.
        app.MapGet("/api/brand-category-pairs", async (DealsQueryService deals, CancellationToken ct) =>
        {
            var result = await deals.GetBrandCategoryPairsAsync(ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Markalar dizini (/markalar) — marka başına ürün sayısı, tek istekte.
        // Dizin bu sayıyı brand-category-pairs'ı toplayarak hesaplıyordu ve
        // kategorisiz ürünleri kaçırıyordu; artık marka sayfasıyla aynı tanım.
        app.MapGet("/api/brand-product-counts", async (DealsQueryService deals, CancellationToken ct) =>
        {
            var result = await deals.GetBrandProductCountsAsync(ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Kategoriler sayfasının ürün sayıları TEK istekte. Sayfa eskiden her
        // kategori için ayrı /api/products?pageSize=1 atıyordu (9 istek);
        // telefondan gezinen gerçek bir ziyaretçi 10 sn'de 42 API isteğine
        // çıkıyordu ve API'yi Cloudflare hız sınırına (10 sn'de 30) almanın
        // önündeki tek engel buydu (26 Eylül, Caddy logu).
        // Sayım AYNI liste sorgusuyla, /api/products'ın argümanlarıyla yapılıyor;
        // ayrı bir COUNT yazılmadı: kartta görünen sayı, kategoriye tıklayınca
        // gelen listenin toplamıyla birebir aynı kalmalı. Sunucudaki iş eskisiyle
        // aynı (kategori başına bir sorgu), yalnızca tek yanıtta ve önbellekte.
        app.MapGet("/api/category-product-counts", async (
            DealsQueryService deals, CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            var sayilar = new Dictionary<string, int>();
            foreach (var kategori in (await katalog.GetFilterOptionsAsync(ct)).Categories)
            {
                var sonuc = await deals.GetDealsAsync(
                    30, null, [kategori], null, null, null, null,
                    onlyDiscounted: false, onlyStoreDiscounted: false, sortBy: null,
                    page: 1, pageSize: 1, ct);
                sayilar[kategori] = sonuc.TotalCount;
            }
            return Results.Ok(sayilar);
        }).CacheOutput(cachePolicy);

        // Takviye dozu sayfalarının tablosu: bir takviyenin bütün ürünleri gram fiyatına göre. Dozu, aramayı ve marka
        // süzgecini sayfa uyguluyor; bu yüzden liste sayfalanmadan, küçük satırlarla dönüyor.
        app.MapGet("/api/price-per-gram", async (
            string? category, string[]? search, DealsQueryService deals, CancellationToken ct) =>
        {
            var terimler = EndpointHelpers.NormalizeSearchTerms(search);
            // Kategori kapalı listeden (uydurma değer önbellekte ayrı girdi açmasın); ikisi de yoksa katalogun tamamı dönerdi.
            if (category is null ? terimler.Length == 0 : !ProductAttributeParser.CategorySlugs.Contains(category))
                return Results.BadRequest(new { message = "Geçerli bir category ya da search parametresi gerekli." });

            return Results.Ok(await deals.GetPricePerGramAsync(category, terimler, ct));
        }).CacheOutput(cachePolicy);

        // Hesaplayıcı tablosundaki marka süzgeci — yalnızca o kategoride servis
        // başı fiyatı hesaplanabilen ürünü olan markalar.
        app.MapGet("/api/best-value-brands", async (string? category, DealsQueryService deals, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(category))
                return Results.BadRequest(new { message = "category parametresi gerekli." });

            var result = await deals.GetBestValueBrandsAsync(category, ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        app.MapGet("/api/filters", async (CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            var result = await katalog.GetFilterOptionsAsync(ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Ana sayfadaki "canlı tarama şeridi" için özet sayılar.
        app.MapGet("/api/stats", async (CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            var result = await katalog.GetHomepageStatsAsync(cancellationToken: ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Ana sayfadaki "Kullanıcıların tercih ettikleri" bandı — sıralama gerçek
        // favori ve tıklama sayaçlarından geliyor (bkz. GetPreferredProductsAsync).
        app.MapGet("/api/preferred-products", async (DealsQueryService deals, int? count, CancellationToken ct) =>
        {
            // Band kategori sekmeleriyle daraltılabildiği için istemci geniş bir
            // havuz istiyor; üst sınır kötüye kullanıma karşı sabit.
            var take = Math.Clamp(count ?? 60, 1, 100);
            var result = await deals.GetPreferredProductsAsync(take, cancellationToken: ct);
            return Results.Ok(result.Select(VitrinIcin).ToList());
        }).CacheOutput(cachePolicy);

        // Marka sayfasındaki "bu markaya genel bakış" bölümü için — kendi verimize
        // dayanan, kopyalanmamış özgün içerik (bkz. CatalogStatsQueryService.GetBrandStatsAsync).
        // category verilirse istatistikler markanın yalnızca o kategorideki
        // ürünlerinden hesaplanır (marka × kategori sayfaları için).
        app.MapGet("/api/brand-stats", async (string? brand, string? category, CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(brand))
                return Results.BadRequest(new { message = "brand parametresi gerekli." });

            var result = await katalog.GetBrandStatsAsync(
                brand, category: string.IsNullOrWhiteSpace(category) ? null : category, cancellationToken: ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // Ürün incelemesi sayfasındaki "bu ürün kategorisinde nasıl konumlanıyor"
        // bölümü için — bkz. CatalogStatsQueryService.GetCategoryPriceStatsAsync.
        app.MapGet("/api/category-price-stats", async (string? category, CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(category))
                return Results.BadRequest(new { message = "category parametresi gerekli." });

            var result = await katalog.GetCategoryPriceStatsAsync(category, ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        }).CacheOutput(cachePolicy);

        app.MapGet("/api/products/{id:int}", async (int id, DealsQueryService deals, CancellationToken ct) =>
        {
            var result = await deals.GetProductByIdAsync(id, cancellationToken: ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        }).CacheOutput(cachePolicy);

        // İnceleme sayfasının "Fiyatça En Yakın Alternatifler" bölümü.
        app.MapGet("/api/products/{id:int}/alternatives", async (int id, DealsQueryService deals, CancellationToken ct) =>
        {
            var result = await deals.GetAlternativesAsync(id, ct);
            return Results.Ok(result.Select(VitrinIcin).ToList());
        }).CacheOutput(cachePolicy);

        // sitemap.xml üretimi için — asıl XML frontend'in SSR sunucusunda kuruluyor
        // (kendi domain'ini biliyor), burası sadece ham veriyi veriyor.
        app.MapGet("/api/products/sitemap", async (CatalogStatsQueryService katalog, CancellationToken ct) =>
        {
            var result = await katalog.GetSitemapEntriesAsync(ct);
            return Results.Ok(result);
        }).CacheOutput(cachePolicy);
    }

    /// <summary>
    /// Vitrin kartının okumadığı iki ağır alanı boşaltır: üretici açıklaması
    /// ve besin tablosu.
    /// </summary>
    /// <remarks>
    /// Vitrin her ürün sayfasında da render ediliyor (ürün sayfası ana listenin
    /// üstünde pencere olarak açılıyor), yani yanıt sayfaya gömülen aktarım
    /// verisine biniyor. 6 Ekim ölçümü: 60 ürünlük yanıt 196 KB'tı ve bunun
    /// yaklaşık üçte ikisi açıklamaydı (tek bir ürününki 26 KB). Kart yalnızca
    /// ad, marka, görsel, kategori, fiyat ve puanı gösteriyor; tıklanınca ürün
    /// adresine gidiyor, pencere ürünü kendi isteğiyle yüklüyor. Sorgu
    /// (<c>DealsQueryService</c>) bilerek değiştirilmedi.
    /// </remarks>
    internal static DealDto VitrinIcin(DealDto deal) =>
        deal with { Description = null, NutritionJson = null };
}
