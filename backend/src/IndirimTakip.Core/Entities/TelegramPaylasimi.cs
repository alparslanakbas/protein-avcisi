namespace IndirimTakip.Core.Entities;

/// <summary>
/// Telegram kanalında paylaşılan bir gerçek indirim.
/// </summary>
/// <remarks>
/// Günlük mesaj aynı ürünü, fiyatı paylaşıldığı günden daha da düşmedikçe tekrar
/// paylaşmıyor: kanal her sabah aynı listeyi görmesin. Kayıt bunun için tutuluyor.
/// Ürüne yabancı anahtar bilerek yok: kayıt yalnız "ne zaman, kaça paylaşıldı"
/// sorusunu cevaplıyor, ürün birleştirilse ya da silinse de anlamını yitirmiyor.
/// </remarks>
public class TelegramPaylasimi
{
    public int Id { get; set; }

    /// <summary>Paylaşılan ürün; bayi kopyası varsa kanonik ürünün kimliği.</summary>
    public int ProductId { get; set; }

    /// <summary>Paylaşıldığı andaki fiyat (TL).</summary>
    public decimal Fiyat { get; set; }

    public DateTimeOffset PaylasildiAt { get; set; }
}
