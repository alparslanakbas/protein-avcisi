using Microsoft.EntityFrameworkCore;

namespace IndirimTakip.Infrastructure.Deals;

public partial class DealsQueryService
{
    // İnceleme sayfası ikisini kart olarak, servis verisi yoksa üçünü fiyat tablosunda gösteriyor.
    private const int AlternatifSayisi = 3;

    /// <summary>
    /// Fiyatça en yakın alternatifler: aynı kategoride, başka markalardan, güncel fiyatı en yakın ürünler; marka
    /// başına bir tane.
    /// </summary>
    /// <remarks>
    /// Sayfa bunları kategorinin ilk birkaç ürünü arasından seçiyordu ve liste indirim oranına göre geliyor: "en yakın"
    /// diye gösterilenin fiyatı ortancada %41, on üründen birinde %82 farklıydı (25 Aralık 2026, canlı veri; bu seçimle
    /// %0,5 ve %5,2). Setler ve kategoride duran başka ürünler (bkz. <see cref="ValuePickRanker"/>) yalnız kendileri
    /// gibi bir üründe aday: protein tozuna fiyatı yakın diye kolajen önerilmesin.
    /// </remarks>
    public async Task<IReadOnlyList<DealDto>> GetAlternativesAsync(
        int productId, CancellationToken cancellationToken = default)
    {
        var urun = await db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new { p.BrandId, Marka = p.Brand!.Name, p.Category, p.Name, p.LatestPrice })
            .FirstOrDefaultAsync(cancellationToken);
        if (urun is not { Category: { } kategori, LatestPrice: { } fiyat })
            return [];

        var adaylar = await GuncelUrunler()
            .Where(p => p.Category == kategori && p.BrandId != urun.BrandId && p.InStock != false)
            .Select(p => new { p.Id, p.BrandId, Marka = p.Brand!.Name, p.Name, Fiyat = p.LatestPrice!.Value })
            .ToListAsync(cancellationToken);

        bool Olagan(string ad, string marka) =>
            !ValuePickRanker.IsOtherProduct(kategori, ad, marka) && !ValuePickRanker.IsBundle(ad);
        var yalnizOlagan = Olagan(urun.Name, urun.Marka);

        var enYakinlar = adaylar
            .Where(a => !yalnizOlagan || Olagan(a.Name, a.Marka))
            .OrderBy(a => Math.Abs(a.Fiyat - fiyat))
            .ThenBy(a => a.Id)
            .DistinctBy(a => a.BrandId)
            .Take(AlternatifSayisi)
            .Select(a => a.Id)
            .ToList();

        var urunler = (await GetDealsByIdsAsync(enYakinlar, cancellationToken: cancellationToken)).ToDictionary(d => d.ProductId);
        return enYakinlar.Where(urunler.ContainsKey).Select(id => urunler[id]).ToList();
    }
}
