using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure;
using IndirimTakip.Infrastructure.Catalog;
using Microsoft.EntityFrameworkCore;

namespace IndirimTakip.Api.Endpoints;

// Besin botunun iki ucu: iş listesi ve sonuç. Bot kullanıcının bilgisayarında çalışıyor
// (yerel görsel model, sayfayı başsız Chrome'la açıyor) ve buraya api. alt alan adından
// X-Admin-Key ile geliyor. Kabul kararı SUNUCUDA: botun gönderdiği değerler elle girişle
// aynı kontrolden geçiyor (bkz. ManualProductDataService.BotBesinYazAsync).
//
// Önbellek bilerek tazelenmiyor: tazeleme siteye kendi kendine istek atıp listeleri yeniden
// ısıtıyor, binlerce bot kaydında binlerce ısıtma olurdu. Değişiklik çıktı önbelleğinin
// süresi (bir saat) içinde görünür.
internal static class AdminBesinBotuEndpoints
{
    public static void MapAdminBesinBotuEndpoints(this WebApplication app, string? adminApiKey)
    {
        app.MapGet("/api/dev/besin-botu/is", async (
            AppDbContext db, IEnumerable<IBrandScraper> kaziyicilar, int? adet, string? haric, bool? arastirma,
            CancellationToken ct) =>
        {
            var detayMarkalari = kaziyicilar.OfType<IProductDetailFetcher>()
                .Select(k => ((IBrandScraper)k).BrandName)
                .ToArray();
            // Botun o turda bıraktığı alan adları (bot doğrulaması gelen siteler). Yalnız alan
            // adı karakterleri kabul: değer LIKE önekine giriyor.
            var ekHaric = (haric ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(h => h.Length <= 253 && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
                .Take(50)
                .ToArray();
            var sorgu = BesinBotuIsListesi.Sorgu(db, detayMarkalari, ekHaric, arastirma == true).AsNoTracking();
            var kalan = await sorgu.CountAsync(ct);
            var satirlar = await sorgu
                .Take(Math.Clamp(adet ?? 20, 1, 100))
                .Select(p => new { p.Id, p.Name, marka = p.Brand!.Name, p.Seller, p.Url, p.Category, p.Size, p.Flavor })
                .ToListAsync(ct);
            // Shopify/Supplementler: bot sayfayı açmaz, yalnız araştırır (bkz. BesinBotuIsListesi).
            var urunler = satirlar.Select(p => new
            {
                p.Id, p.Name, p.marka, p.Seller, p.Url, p.Category, p.Size, p.Flavor,
                yalnizArastirma = BesinBotuIsListesi.YalnizArastirma(p.Url),
            });
            return Results.Ok(new { urunler, kalan });
        }).RequireAdminKey(adminApiKey);

        app.MapPost("/api/dev/besin-botu/sonuc", async (
            BesinBotuSonucu sonuc, ManualProductDataService veri, CancellationToken ct) =>
        {
            ElleDuzenlemeSonucu yanit;
            if (sonuc.Bulundu && sonuc.Besin is not null)
            {
                if (string.IsNullOrWhiteSpace(sonuc.KaynakAdresi))
                    return Results.BadRequest(new { message = "kaynak adresi yok" });
                // Araştırma (başka bir sitenin sayfası) ürünün kendi sayfasından daha zayıf kaynak:
                // panelde ayrı süzülebilsin diye türü kayıtta duruyor.
                var tur = sonuc.Kaynak is "etiket" or "ekran" or "arastirma" ? sonuc.Kaynak : "metin";
                yanit = await veri.BotBesinYazAsync(sonuc.UrunId, sonuc.Besin, $"bot:{tur} {sonuc.KaynakAdresi.Trim()}", ct);
            }
            else
            {
                var not = string.IsNullOrWhiteSpace(sonuc.Not) ? "bulunamadı" : sonuc.Not.Trim();
                yanit = await veri.BotBakildiIsaretleAsync(sonuc.UrunId, not, ct);
            }

            return yanit.Bulundu
                ? Results.Ok(new { kabul = yanit.Kabul, sebep = yanit.Sebep, kod = yanit.Kod, guncellenenSatir = yanit.GuncellenenSatir })
                : Results.NotFound($"{sonuc.UrunId} numaralı ürün bulunamadı.");
        }).RequireAdminKey(adminApiKey);
    }
}

/// <summary>
/// Botun bir ürün için gönderdiği sonuç. <paramref name="Bulundu"/> false ise yalnızca
/// "bakıldı" damgası ve <paramref name="Not"/> yazılır.
/// </summary>
/// <param name="Kaynak">"metin" (sayfanın yazısı), "etiket" (ürün görseli), "ekran" (sayfanın ekran
/// görüntüsü) ya da "arastirma" (web aramasıyla bulunan BAŞKA bir sayfa; adres o sayfanın).</param>
/// <param name="KaynakAdresi">Okunan sayfanın ya da görselin adresi; panelde gösteriliyor.</param>
internal sealed record BesinBotuSonucu(
    int UrunId,
    bool Bulundu,
    string? Kaynak,
    string? KaynakAdresi,
    ElleBesinIstegi? Besin,
    string? Not);
