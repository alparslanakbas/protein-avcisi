using IndirimTakip.Api.Caching;
using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Api.Endpoints;

// /haftanin-avi: haftalık Instagram afişinin ürünleri, bugünkü fiyatlarıyla (bkz. HaftaninAviServisi).
internal static class HaftaninAviEndpoints
{
    // Listeyi bot değiştiriyor ve önbelleği temizleyemiyor. Genel sürede (1 saat) gönderiden sayfaya gelen ilk ziyaretçiler
    // geçen haftanın ürünlerini görürdü.
    private static readonly TimeSpan Sure = TimeSpan.FromMinutes(1);

    public static void MapHaftaninAviEndpoints(this WebApplication app) =>
        app.MapGet("/api/haftanin-avi", async (HaftaninAviServisi servis, CancellationToken ct) =>
                await servis.OkuAsync(ct) is { } hafta
                    ? Results.Ok(hafta with { Urunler = [.. hafta.Urunler.Select(u => u with { Urun = DealsEndpoints.VitrinIcin(u.Urun) })] })
                    : Results.NotFound())
            .CacheOutput(politika => GenelVeriOnbellegi.Uygula(politika, Sure));
}
