using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;

namespace IndirimTakip.Infrastructure.Telegram;

public interface ITelegramGonderici
{
    /// <summary>
    /// Kanala ya da sohbete mesaj gönderir: <paramref name="html"/> ise Telegram'ın HTML biçimiyle, değilse
    /// düz metin (WhatsApp'a yapıştırılacak metnin yıldızları biçime dönüşmesin). Telegram reddederse
    /// <see cref="TelegramHatasi"/> fırlatır.
    /// </summary>
    Task GonderAsync(string sohbet, string metin, bool html, CancellationToken cancellationToken);
}

/// <summary>Telegram'ın reddettiği gönderim (yanlış anahtar, bot kanalda yönetici değil…).</summary>
public sealed class TelegramHatasi(int durum, string aciklama) : Exception($"Telegram {durum}: {aciklama}")
{
    public int Durum { get; } = durum;
}

/// <summary>
/// Telegram Bot API istemcisi. Bot anahtarı ADRESİN İÇİNDE gidiyor (api.telegram.org/bot&lt;anahtar&gt;/…):
/// bu istemcinin HttpClient günlüğü kayıtta kapatıldı (RemoveAllLoggers), yoksa her istek anahtarı
/// adresiyle birlikte günlüğe yazardı. Hata mesajına da adres değil, Telegram'ın kendi açıklaması giriyor.
/// </summary>
public sealed class TelegramGonderici(HttpClient http, IConfiguration configuration) : ITelegramGonderici
{
    public async Task GonderAsync(string sohbet, string metin, bool html, CancellationToken cancellationToken)
    {
        var anahtar = configuration["Telegram:BotToken"]?.Trim();
        if (string.IsNullOrEmpty(anahtar))
            throw new InvalidOperationException("Telegram:BotToken tanımlı değil.");

        // Beş bağlantılı mesajda ilk bağlantının önizlemesi listeyi ezip geçiyor: iki biçimde de kapalı.
        object govde = html
            ? new { chat_id = sohbet, text = metin, parse_mode = "HTML", link_preview_options = new { is_disabled = true } }
            : new { chat_id = sohbet, text = metin, link_preview_options = new { is_disabled = true } };
        // "./" ŞART: anahtar "123456789:AAH…" biçiminde ve göreli adresin ilk bölümünde iki nokta olunca
        // "bot123456789:" şema sayılıp adres mutlak okunuyor (istek hiç gitmez). Test bunu sabitliyor.
        using var yanit = await http.PostAsJsonAsync($"./bot{anahtar}/sendMessage", govde, cancellationToken);
        if (yanit.IsSuccessStatusCode)
            return;

        // Telegram'ın hata gövdesi {"ok":false,"error_code":403,"description":"…"}: anahtar içermiyor.
        var aciklama = await yanit.Content.ReadAsStringAsync(cancellationToken);
        throw new TelegramHatasi((int)yanit.StatusCode, aciklama.Length > 300 ? aciklama[..300] : aciklama);
    }
}
