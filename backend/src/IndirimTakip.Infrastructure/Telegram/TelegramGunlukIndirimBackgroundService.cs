using IndirimTakip.Core.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Telegram;

/// <summary>
/// Telegram kanalına her gün bir mesaj (varsayılan 07:00 UTC = 10:00 TSİ, <c>Telegram:SaatUtc</c>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Anahtar ya da kanal tanımlı değilse iş hiç başlamıyor.</item>
/// <item><b>İlk mesajı zamanlayıcı atmıyor:</b> kanalda hiç paylaşım yoksa tur atlanıyor. İlk mesaj
/// önizlemeye bakıldıktan sonra elle gönderiliyor (<c>POST /api/dev/telegram/paylas</c>); kanala
/// görülmemiş bir biçimle herkese açık yazılmasın.</item>
/// <item>Takvim <see cref="PersistedSchedule.RunDailyAsync"/>: deploy'un kestiği gün açılışta telafi ediliyor.
/// Ama planlı saatten 6 saatten fazla geçtiyse (sunucu bütün gün kapalıydı) o gün atlanıyor: gece
/// yarısı "günün indirimleri" mesajı gitmesin.</item>
/// <item>Telegram'ın reddi ya da ağ hatası o günü atlatıyor, dakikada bir yeniden denemiyor: yanlış bir
/// anahtar her dakika istek ve hata satırı üretirdi. Hata günlükte, ertesi gün yeniden deneniyor.</item>
/// </list>
/// </remarks>
public sealed class TelegramGunlukIndirimBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<TelegramGunlukIndirimBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan EnFazlaGecikme = TimeSpan.FromHours(6);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(configuration["Telegram:BotToken"])
            || string.IsNullOrWhiteSpace(configuration["Telegram:Kanal"]))
        {
            logger.LogInformation("Telegram günlük paylaşımı kapalı: Telegram:BotToken ya da Telegram:Kanal tanımlı değil.");
            return Task.CompletedTask;
        }

        var saat = Math.Clamp(configuration.GetValue("Telegram:SaatUtc", 7), 0, 23);
        return PersistedSchedule.RunDailyAsync(
            scopeFactory, BackgroundJobNames.TelegramGunluk, saat, logger,
            (sp, ct) => TurAsync(sp, saat, ct), stoppingToken);
    }

    private async Task TurAsync(IServiceProvider sp, int saat, CancellationToken cancellationToken)
    {
        var simdi = DateTimeOffset.UtcNow;
        var planli = new DateTimeOffset(simdi.UtcDateTime.Date.AddHours(saat), TimeSpan.Zero);
        if (simdi < planli)
            planli = planli.AddDays(-1);
        if (simdi - planli > EnFazlaGecikme)
        {
            logger.LogInformation("Telegram: planlı saatten {Gecikme:hh\\:mm} geç, bugünkü mesaj atlandı.", simdi - planli);
            return;
        }

        var telegram = sp.GetRequiredService<TelegramGunlukIndirim>();
        if (!await telegram.IlkPaylasimYapildiMiAsync(cancellationToken))
        {
            logger.LogInformation("Telegram: kanalda henüz paylaşım yok; ilk mesaj önizlemeden sonra elle gönderilecek, tur atlandı.");
            return;
        }

        try
        {
            var adet = await telegram.PaylasAsync(cancellationToken);
            logger.LogInformation("Telegram günlük mesajı: {Adet} gerçek indirim paylaşıldı.", adet);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // TelegramHatasi mesajı Telegram'ın açıklaması; adres (ve içindeki anahtar) yok.
            logger.LogError(ex, "Telegram günlük mesajı gönderilemedi; ertesi gün yeniden denenecek.");
        }
    }
}
