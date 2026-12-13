using IndirimTakip.Infrastructure.Telegram;

namespace IndirimTakip.Api.Endpoints;

// Telegram kanalının iki elle ucu. Günlük mesajı zamanlayıcı atıyor
// (TelegramGunlukIndirimBackgroundService) ama İLKİNİ atmıyor: kanala herkese açık yazan
// bir biçim önce gözle görülsün. Akış: önizleme → onay → elle paylaşım → sonrası günlük.
internal static class AdminTelegramEndpoints
{
    public static void MapAdminTelegramEndpoints(this WebApplication app, string? adminApiKey)
    {
        // Kanala YAZMADAN şu an gidecek mesaj; paylaşılacak yeni gerçek indirim yoksa mesaj null.
        app.MapGet("/api/dev/telegram/onizleme", async (TelegramGunlukIndirim telegram, CancellationToken ct) =>
        {
            var taslak = await telegram.HazirlaAsync(DateTimeOffset.UtcNow, ct);
            return Results.Ok(new
            {
                ayarli = telegram.AyarliMi,
                ilkPaylasimYapildi = await telegram.IlkPaylasimYapildiMiAsync(ct),
                adet = taslak?.Indirimler.Count ?? 0,
                mesaj = taslak?.Mesaj,
                whatsapp = taslak?.WhatsApp,
            });
        }).RequireAdminKey(adminApiKey);

        // Mesajı şimdi gönderir (ilk mesaj ve kaçırılan bir gün için). Takvimdeki günlük işin
        // damgasına dokunmuyor; aynı gün zamanlayıcı da çalışırsa yakında paylaşılanlar elenir.
        app.MapPost("/api/dev/telegram/paylas", async (TelegramGunlukIndirim telegram, CancellationToken ct) =>
        {
            if (!telegram.AyarliMi)
                return Results.Problem("Telegram:BotToken ya da Telegram:Kanal tanımlı değil.", statusCode: 409);
            try
            {
                return Results.Ok(new { paylasilan = await telegram.PaylasAsync(ct) });
            }
            catch (TelegramHatasi ex)
            {
                return Results.Problem(ex.Message, statusCode: 502);
            }
        }).RequireAdminKey(adminApiKey);
    }
}
