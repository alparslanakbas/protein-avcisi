using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Telegram;

/// <param name="Mesaj">Telegram kanalı için HTML.</param>
/// <param name="WhatsApp">Aynı içeriğin WhatsApp kanalına elle yapıştırılacak düz metni.</param>
public sealed record TelegramTaslak(string Mesaj, string WhatsApp, IReadOnlyList<DealDto> Indirimler);

/// <summary>
/// Telegram kanalının günlük gerçek indirim mesajı: seçim, gönderim ve paylaşım kaydı.
/// </summary>
/// <remarks>
/// Seçim bültenle aynı sorgudan (<see cref="DealsQueryService.GetDealsAsync"/>, yalnız gerçek
/// indirimler): kanal sitenin vaadinden başka bir şey söylemesin. Ayarlar: <c>Telegram:BotToken</c>,
/// <c>Telegram:Kanal</c> ve <c>Telegram:YoneticiSohbet</c> (.env), <c>Telegram:Adet</c> (5),
/// <c>Telegram:TekrarGun</c> (7). Yönetici sohbeti tanımlıysa kanal mesajından sonra aynı içeriğin
/// WhatsApp metni oraya gider: WhatsApp kanalına elle yapıştırılıyor (resmî kanal API'si yok).
/// </remarks>
public sealed class TelegramGunlukIndirim(
    AppDbContext db, DealsQueryService dealsQuery, ITelegramGonderici gonderici, IConfiguration configuration,
    ILogger<TelegramGunlukIndirim> logger)
{
    // Türkiye 2016'dan beri yaz saati uygulamıyor: sabit +3. Konteynerde saat dilimi veritabanına
    // (tzdata) güvenmek yerine sabit fark.
    private static readonly TimeSpan TurkiyeSaati = TimeSpan.FromHours(3);

    public bool AyarliMi =>
        !string.IsNullOrWhiteSpace(configuration["Telegram:BotToken"])
        && !string.IsNullOrWhiteSpace(configuration["Telegram:Kanal"]);

    /// <summary>Şu an paylaşılacak mesaj; paylaşılacak yeni gerçek indirim yoksa null.</summary>
    public async Task<TelegramTaslak?> HazirlaAsync(DateTimeOffset simdi, CancellationToken cancellationToken)
    {
        var adet = Math.Clamp(configuration.GetValue("Telegram:Adet", 5), 1, 10);
        var tekrarGun = Math.Clamp(configuration.GetValue("Telegram:TekrarGun", 7), 1, 60);

        // BÜTÜN gerçek indirimler (13 Aralık'ta 474): tazelik süzgeci en büyük eleyici ve yeni bir düşüş
        // sitenin sırasında 100'ün altında kalabiliyor. İlk paylaşımdan sonra ilk 100'de yeni düşüş
        // kalmamıştı. Sıra yine sitenin sırası (en büyük düşüş önce).
        var adaylar = await dealsQuery.GetDealsAsync(
            referenceWindowDays: 30, brands: null, categories: null, sellers: null, search: null,
            minPrice: null, maxPrice: null, onlyDiscounted: true, onlyStoreDiscounted: false,
            sortBy: null, page: 1, pageSize: 1000, cancellationToken);
        var sonPaylasilan = await SonPaylasilanlarAsync(db, simdi.AddDays(-tekrarGun), cancellationToken);
        var bugunkuFiyatGunu = await BugunkuFiyatGunleriAsync(db, adaylar.Items, simdi.AddDays(-30), cancellationToken);

        var secilen = OneCikanIndirimler.Sec(adaylar.Items, adet, sonPaylasilan, bugunkuFiyatGunu);
        if (secilen.Count == 0)
            return null;

        var site = configuration["FrontendBaseUrl"] ?? "https://www.proteinavcisi.com.tr";
        var gun = DateOnly.FromDateTime(simdi.ToOffset(TurkiyeSaati).DateTime);
        return new TelegramTaslak(
            TelegramMesaji.Olustur(secilen, gun, site), TelegramMesaji.WhatsApp(secilen, gun, site), secilen);
    }

    /// <summary>Mesajı kanala gönderir ve paylaşılanları kaydeder; paylaşılan indirim sayısını döner.</summary>
    public async Task<int> PaylasAsync(CancellationToken cancellationToken)
    {
        var kanal = configuration["Telegram:Kanal"]?.Trim();
        if (string.IsNullOrEmpty(kanal))
            throw new InvalidOperationException("Telegram:Kanal tanımlı değil.");

        var simdi = DateTimeOffset.UtcNow;
        var taslak = await HazirlaAsync(simdi, cancellationToken);
        if (taslak is null)
            return 0;

        await gonderici.GonderAsync(kanal, taslak.Mesaj, html: true, cancellationToken);

        // Kayıt gönderimden SONRA: gönderilemeyen mesajın ürünleri yarın yeniden denenebilsin.
        foreach (var d in taslak.Indirimler)
            db.TelegramPaylasimlari.Add(new TelegramPaylasimi
            {
                ProductId = OneCikanIndirimler.Kimlik(d),
                Fiyat = d.CurrentPrice,
                PaylasildiAt = simdi,
            });
        await db.SaveChangesAsync(cancellationToken);

        await WhatsAppMetniniGonderAsync(taslak.WhatsApp, cancellationToken);
        return taslak.Indirimler.Count;
    }

    /// <summary>
    /// WhatsApp metnini yönetici sohbetine düz metin olarak gönderir (tanımlı değilse hiçbir şey yapmaz).
    /// Başarısızlık kanal mesajını geri almıyor: yalnız günlüğe yazılıyor, metin önizlemeden de alınabilir.
    /// </summary>
    public async Task<bool> WhatsAppMetniniGonderAsync(string metin, CancellationToken cancellationToken)
    {
        var sohbet = configuration["Telegram:YoneticiSohbet"]?.Trim();
        if (string.IsNullOrEmpty(sohbet))
            return false;
        try
        {
            await gonderici.GonderAsync(sohbet, metin, html: false, cancellationToken);
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Telegram: WhatsApp metni yönetici sohbetine gönderilemedi.");
            return false;
        }
    }

    /// <summary>Kanala şimdiye kadar hiç paylaşım yapıldı mı (ilki elle, önizlemeden sonra yapılıyor).</summary>
    public Task<bool> IlkPaylasimYapildiMiAsync(CancellationToken cancellationToken) =>
        db.TelegramPaylasimlari.AnyAsync(cancellationToken);

    /// <summary>
    /// Her adayın (satırın) bugünkü fiyatının ya da daha düşüğünün sınırdan bu yana görüldüğü gün sayısı
    /// (UTC günü). Tazelik süzgeci için: bkz. <see cref="OneCikanIndirimler.EnFazlaGorulduguGun"/>.
    /// </summary>
    /// <remarks>
    /// Satırlar belleğe alınıp sayılıyor: ~500 aday × günde ~4 okuma × 30 gün ≈ 60 bin küçük satır, günde
    /// bir kez; tarih kesmesini SQL'e çevirmekle uğraşmaya değmez.
    /// </remarks>
    internal static async Task<Dictionary<int, int>> BugunkuFiyatGunleriAsync(
        AppDbContext db, IReadOnlyList<DealDto> adaylar, DateTimeOffset sinir, CancellationToken cancellationToken)
    {
        var bugunku = new Dictionary<int, decimal>();
        foreach (var d in adaylar)
            bugunku.TryAdd(d.ProductId, d.CurrentPrice);
        var kimlikler = bugunku.Keys.ToArray();

        var okumalar = await db.PriceHistories.AsNoTracking()
            .Where(h => kimlikler.Contains(h.ProductId) && h.ScrapedAt >= sinir)
            .Select(h => new { h.ProductId, h.Price, h.ScrapedAt })
            .ToListAsync(cancellationToken);

        return okumalar
            .Where(o => o.Price <= bugunku[o.ProductId])
            .GroupBy(o => o.ProductId)
            .ToDictionary(g => g.Key, g => g.Select(o => o.ScrapedAt.UtcDateTime.Date).Distinct().Count());
    }

    /// <summary>Sınırdan bu yana paylaşılan ürünler ve paylaşıldıkları en düşük fiyat.</summary>
    internal static Task<Dictionary<int, decimal>> SonPaylasilanlarAsync(
        AppDbContext db, DateTimeOffset sinir, CancellationToken cancellationToken) =>
        db.TelegramPaylasimlari
            .Where(p => p.PaylasildiAt >= sinir)
            .GroupBy(p => p.ProductId)
            .Select(g => new { Urun = g.Key, Fiyat = g.Min(p => p.Fiyat) })
            .ToDictionaryAsync(x => x.Urun, x => x.Fiyat, cancellationToken);
}
