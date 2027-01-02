using IndirimTakip.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace IndirimTakip.Infrastructure.Deals;

/// <remarks>
/// Ürün sayfasının canonical'ı (DealsQueryService) ve sitemap
/// (CatalogStatsQueryService) AYNI haritayı kullanmak zorunda: ikisi ayrışırsa
/// sitemap'te olmayan bir sayfa kendini asıl gösterir ya da tersi. Bu yüzden
/// iki servis arasında paylaşılan tek kopya burada.
/// </remarks>
internal static class KopyaUrunHaritasi
{
    private sealed record Kayit(int Id, int MarkaId, string Ad, DateTimeOffset? SonOkuma);

    /// <summary>
    /// AYNI MARKA + AYNI İSİMLİ ürün gruplarında hangisinin "asıl" sayfa
    /// olduğunu belirler ve <c>ikincil ürün Id -> asıl ürün Id</c> haritasını
    /// döndürür. Asıl olan ve gruba girmeyen ürünler haritada YER ALMAZ.
    ///
    /// NEDEN GEREKLİ: markaların kendi siteleri aynı ürünü birden çok adreste
    /// yayınlıyor — eski adres, "copy-of-..." taslağı, sonuna "-1" eklenmiş
    /// tekrar. Her adres bizde ayrı bir ürün satırı oluyor ve sayfaları
    /// birbirinin aynısı çıkıyor. Google bunu KOPYA sayıp kendi standart
    /// sayfasını seçiyor: 1 Eylül'de GSC'de "Kopya, Google kullanıcıdan farklı
    /// bir standart sayfa seçti" doğrulaması 21 sayfada BAŞARISIZ oldu.
    /// Canlıda ölçüldü: 67 grup, 140 ürün, 73 fazladan adres.
    ///
    /// Satırlar SİLİNMİYOR — fiyat geçmişleri duruyor ve bir sonraki taramada
    /// zaten yeniden oluşurlardı (kaynak adresleri hâlâ markanın sitemap'inde).
    /// Yapılan tek şey Google'a hangisinin asıl sayfa olduğunu söylemek:
    /// ikincil olanlar sitemap'e girmiyor ve canonical'ları asıl sayfayı
    /// gösteriyor.
    ///
    /// ASIL SEÇİMİ: önce hâlâ okunan kayıt, sonra fiyat geçmişi en zengin olan
    /// (yani en uzun süredir takip ettiğimiz); eşitlikte en küçük Id — seçim her
    /// çağrıda AYNI sonucu vermek zorunda, yoksa canonical sayfalar arasında salınır.
    ///
    /// İlk koşul 2 Ocak 2027'den. Onsuz, mağaza ürünün adresini değiştirince asıl sayfa
    /// donmuş eski kayıt kalıyordu: yeni sayfa eskisini gösteriyor, eskisi ya yenisine
    /// yönleniyor ya 404 veriyor, ikisi de sitemap'e girmiyordu (43 güncel ürün).
    /// </summary>
    public static async Task<Dictionary<int, int>> OlusturAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        // Ürün sayısı birkaç bin; satırları belleğe alıp gruplamak, EF'e
        // çevrilmesi zor bir gruplu alt sorgu yazmaktan hem basit hem güvenli.
        var gruplar = (await KayitlarAsync(db.Products, cancellationToken))
            .GroupBy(x => (x.MarkaId, x.Ad))
            .Where(g => g.Count() > 1)
            .ToList();

        if (gruplar.Count == 0)
            return [];

        var gecmisSayilari = await GecmisSayilariAsync(db, gruplar.SelectMany(g => g), cancellationToken);
        var bayatSiniri = BayatSiniri();
        var harita = new Dictionary<int, int>();
        foreach (var grup in gruplar)
        {
            var asil = AsilKayit(grup, gecmisSayilari, bayatSiniri);
            foreach (var uye in grup.Where(x => x.Id != asil.Id))
                harita[uye.Id] = asil.Id;
        }

        return harita;
    }

    /// <summary>
    /// Tek bir ürün için <see cref="OlusturAsync"/>'in vereceği cevap: ürün aynı marka + adlı bir
    /// grubun ikincil kaydıysa asıl kaydın kimliği ve hâlâ okunup okunmadığı, değilse null. Seçim
    /// kuralı aynı; yalnızca o ürünün grubu okunuyor.
    /// </summary>
    /// <remarks>
    /// Ürün sayfası ucu (<c>GetProductByIdAsync</c>) eskiden her istekte bütün haritayı kuruyordu:
    /// bütün ürünler + kopya gruplarındaki ~470 ürünün bütün geçmiş satırlarının sayımı (6 Ekim,
    /// canlıda ~45 ms). Google her ürün sayfasını önbelleksiz istediği için bu her taramada ödeniyordu.
    /// </remarks>
    public static async Task<(int Id, bool Guncel)?> AsilAsync(
        AppDbContext db, int urunId, int markaId, string ad, CancellationToken cancellationToken)
    {
        var grup = await KayitlarAsync(
            db.Products.Where(p => p.BrandId == markaId && p.Name == ad), cancellationToken);
        if (grup.Count < 2)
            return null;

        var bayatSiniri = BayatSiniri();
        var asil = AsilKayit(grup, await GecmisSayilariAsync(db, grup, cancellationToken), bayatSiniri);
        return asil.Id == urunId ? null : (asil.Id, asil.SonOkuma >= bayatSiniri);
    }

    private static Kayit AsilKayit(
        IEnumerable<Kayit> grup, IReadOnlyDictionary<int, int> gecmisSayilari, DateTimeOffset bayatSiniri) =>
        grup
            .OrderByDescending(x => x.SonOkuma >= bayatSiniri)
            .ThenByDescending(x => gecmisSayilari.GetValueOrDefault(x.Id))
            .ThenBy(x => x.Id)
            .First();

    private static DateTimeOffset BayatSiniri() => DateTimeOffset.UtcNow.Subtract(DealsQueryService.StaleThreshold);

    private static Task<List<Kayit>> KayitlarAsync(IQueryable<Product> urunler, CancellationToken cancellationToken) =>
        urunler
            .AsNoTracking()
            .Select(p => new Kayit(p.Id, p.BrandId, p.Name, p.LatestScrapedAt))
            .ToListAsync(cancellationToken);

    private static async Task<Dictionary<int, int>> GecmisSayilariAsync(
        AppDbContext db, IEnumerable<Kayit> kayitlar, CancellationToken cancellationToken)
    {
        var idler = kayitlar.Select(x => x.Id).ToList();
        return await db.PriceHistories
            .AsNoTracking()
            .Where(h => idler.Contains(h.ProductId))
            .GroupBy(h => h.ProductId)
            .Select(g => new { ProductId = g.Key, Adet = g.Count() })
            .ToDictionaryAsync(x => x.ProductId, x => x.Adet, cancellationToken);
    }
}
