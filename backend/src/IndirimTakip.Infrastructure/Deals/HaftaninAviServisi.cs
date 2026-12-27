using System.Text.Json;
using IndirimTakip.Infrastructure.Images;
using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Deals;

/// <summary>Haftalık afişin ürünleri: afişteki sıra, bugünkü fiyatlar.</summary>
/// <param name="Gun">Afişin tarihi.</param>
/// <param name="Afis">Afiş görselinin adresi (paylaşım kartı için).</param>
public record HaftaninAviDto(DateOnly Gun, string? Afis, IReadOnlyList<HaftaninAviUrunu> Urunler);

/// <param name="Ad">Afişte yazan kısa ad (marka dahil).</param>
/// <param name="AfisFiyati">Afişte yazan fiyat; mağaza sonradan değiştirmiş olabilir.</param>
/// <param name="Gorsel">Zemini kırpılmış ürün görseli; yoksa ürünün kendi görseli kullanılır.</param>
/// <param name="RafGunu"><paramref name="Raf"/> kaç günü kapsıyor (geçmişi kısa üründe 60'tan az).</param>
public record HaftaninAviUrunu(
    DealDto Urun, string Ad, decimal AfisFiyati, string? Gorsel, int RafGunu, IReadOnlyList<RafAdimi> Raf);

/// <summary>Fiyat çizgisinin bir basamağı.</summary>
/// <param name="Basla">Fiyatın pencerenin neresinde başladığı: 0 en eski gün, 1 bugünün sonu.</param>
public record RafAdimi(decimal Basla, decimal Fiyat);

/// <summary>
/// /haftanin-avi sayfası: Instagram'daki haftalık afişin canlı hâli.
/// </summary>
/// <remarks>
/// Ürünleri afiş botu seçiyor ve listeyi görsel dizinine bırakıyor (<c>afis/bot.py</c>, <c>haftayi_yaz</c>). Tablo
/// açılmadı: tek ve haftada bir değişen bir kayıt, bot da veritabanını görmüyor. Dosyanın adı noktayla başlıyor;
/// görselleri sunan statik dosya katmanı öyle adları vermiyor.
/// </remarks>
public sealed class HaftaninAviServisi(
    DealsQueryService urunler,
    PriceHistoryQueryService gecmis,
    ProductImageOptions gorselAyarlari,
    ILogger<HaftaninAviServisi> logger)
{
    internal const string DosyaYolu = "afis/.hafta.json";
    internal const int RafGunu = 60;

    private static readonly TimeSpan TurkiyeSaati = TimeSpan.FromHours(3);
    private static readonly JsonSerializerOptions Bicim = new(JsonSerializerDefaults.Web);

    internal sealed record Kayit(DateOnly Gun, string? Afis, IReadOnlyList<KayitUrunu>? Urunler);

    internal sealed record KayitUrunu(int Id, string Ad, decimal Fiyat, string? Gorsel);

    /// <summary>Haftanın listesi; bot henüz liste bırakmadıysa null.</summary>
    public async Task<HaftaninAviDto?> OkuAsync(CancellationToken cancellationToken = default)
    {
        var kayit = await KaydiOkuAsync(cancellationToken);
        if (kayit is null)
            return null;

        var kimlikler = kayit.Urunler!.Select(u => u.Id).ToList();
        var bugunku = (await urunler.GetDealsByIdsAsync(kimlikler, cancellationToken: cancellationToken)).ToDictionary(d => d.ProductId);
        // Pencerenin ilk gününde geçerli olan fiyat ondan önce yazılmış olabilir; bir ay geriden okunuyor.
        var noktalar = (await gecmis.GetSparklinesAsync(kimlikler, RafGunu + 30, cancellationToken)).ToDictionary(s => s.ProductId, s => s.Points);
        var bayat = DateTimeOffset.UtcNow - DealsQueryService.StaleThreshold;

        var liste = new List<HaftaninAviUrunu>();
        foreach (var u in kayit.Urunler!)
        {
            if (!bugunku.TryGetValue(u.Id, out var urun))
                continue;
            var (gun, raf) = Raf(noktalar.GetValueOrDefault(u.Id, []));
            liste.Add(new HaftaninAviUrunu(urun with { IsStale = urun.ScrapedAt < bayat }, u.Ad, u.Fiyat, u.Gorsel, gun, raf));
        }
        return new HaftaninAviDto(kayit.Gun, kayit.Afis, liste);
    }

    internal async Task<Kayit?> KaydiOkuAsync(CancellationToken cancellationToken)
    {
        var yol = Path.Combine(gorselAyarlari.Dizin, DosyaYolu);
        if (!File.Exists(yol))
            return null;
        try
        {
            await using var dosya = File.OpenRead(yol);
            var kayit = await JsonSerializer.DeserializeAsync<Kayit>(dosya, Bicim, cancellationToken);
            return kayit?.Urunler is { Count: > 0 } ? kayit : null;
        }
        catch (Exception hata) when (hata is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(hata, "Haftanın avı listesi okunamadı");
            return null;
        }
    }

    /// <summary>
    /// Günün en düşük fiyatından basamaklar, afişteki çizgiyle aynı kural (<c>afis.py</c>, <c>gunluk</c>): fiyat okunmamış
    /// güne önceki günün fiyatı. Pencere son okunan günde bitiyor.
    /// </summary>
    internal static (int Gun, IReadOnlyList<RafAdimi> Raf) Raf(IReadOnlyList<PricePointDto> noktalar)
    {
        if (noktalar.Count == 0)
            return (0, []);

        var gunluk = new SortedDictionary<DateOnly, decimal>();
        foreach (var n in noktalar)
        {
            var gun = DateOnly.FromDateTime(n.ScrapedAt.ToOffset(TurkiyeSaati).DateTime);
            gunluk[gun] = gunluk.TryGetValue(gun, out var onceki) ? Math.Min(onceki, n.Price) : n.Price;
        }

        var son = gunluk.Keys.Last();
        var pencereBasi = son.AddDays(1 - RafGunu);
        var bas = gunluk.Keys.First() > pencereBasi ? gunluk.Keys.First() : pencereBasi;
        var toplam = son.DayNumber - bas.DayNumber + 1;

        var raf = new List<RafAdimi>();
        foreach (var (gun, fiyat) in gunluk)
        {
            var sira = Math.Max(0, gun.DayNumber - bas.DayNumber);
            if (raf.Count > 0 && sira == 0)
                raf.Clear(); // pencereden önceki günler: yalnız sonuncusunun fiyatı geçerli
            if (raf.Count == 0 || raf[^1].Fiyat != fiyat)
                raf.Add(new RafAdimi(Math.Round((decimal)sira / toplam, 4), fiyat));
        }
        return (toplam, raf);
    }
}
