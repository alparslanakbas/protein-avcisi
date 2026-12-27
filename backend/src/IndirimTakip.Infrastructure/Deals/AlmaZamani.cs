namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// "Alma zamanı" işareti: bu fiyat beklemeye değmeyecek kadar iyi mi?
/// </summary>
/// <remarks>
/// <b>Kural:</b> gerçek indirim en az %7 (<see cref="EnFazlaPay"/>), fiyat son <see cref="PencereGun"/> günün en
/// düşüğünde ve ürün o kadar süredir takipte.
///
/// <b>Geçmişte ne oldu (27 Aralık 2026).</b> Günlük en düşük fiyatlarla geriye doğru denendi; her ürün, işareti ilk
/// aldığı günden sayıldı, "pahalandı" ve "ucuzladı" sonraki 30 günde en az %7 demek:
///  - 1-26 Kasım: işaretli 647 ürünün 572'si (%88) pahalandı, 22'si (%3) daha da ucuzladı. İşaretsiz 1.793 üründe
///    pahalanan %11, ucuzlayan %11.
///  - 10-31 Ekim: işaretli 122 ürünün 74'ü (%61) pahalandı, 5'i (%4) ucuzladı. İşaretsiz 564 üründe %7 ve %19. Takip
///    ağustosta başladığı için o gün 60 günlük geçmişi olan yalnız üç marka vardı.
/// İki dönem de kasım indirimlerine değiyor; sayfadaki oranlar ocak verisiyle yenilenmeli.
///
/// <b>Neden "gerçek indirim" yetmiyor.</b> Ekimde gerçek indirimde olup 60 günün dibinde OLMAYAN ürünlere bakılan
/// günlerin %57'sinde fiyat bir ay içinde daha da düştü, dipte olanlarda %13'ünde (kasımda %6 ve %2). Fiyatın son 60
/// günün ortancasının altında olması da denendi: bu iki koşulun yanında ekimde de kasımda da hiçbir şeyi değiştirmedi.
///
/// <b>Neden "bekle" işareti yok.</b> Tersi de denendi (sık indirime giren ve bugün pahalı ürün): kasımda %46'sı
/// ucuzladı, %33'ü pahalandı. Yazı tura kadar güvenilir bir öğüt verilmez.
/// </remarks>
public static class AlmaZamani
{
    /// <summary>En düşük fiyatın arandığı dönem ve gereken en kısa takip süresi.</summary>
    public const int PencereGun = 60;

    /// <summary>Fiyat, olağan fiyatın en fazla bu katı olabilir (en az %7 gerçek indirim).</summary>
    public const decimal EnFazlaPay = 0.93m;

    /// <remarks>
    /// Olağan fiyat hep 30 günlük özetten (<see cref="PriceSummaryRefresher"/>) gelmeli; zam yapıp geri çekilen ürünü
    /// orası eliyor. Tükenmiş üründe işaret yok; stoğu bilinmeyen satılıyor sayılıyor.
    /// </remarks>
    public static bool Gecerli(
        decimal guncelFiyat,
        decimal? olaganFiyat,
        decimal? altmisGununDibi,
        DateTimeOffset? takipBaslangici,
        bool? stokta,
        DateTimeOffset simdi) =>
        stokta != false
        && guncelFiyat > 0
        && olaganFiyat is { } olagan && guncelFiyat <= olagan * EnFazlaPay
        && altmisGununDibi is { } dip && guncelFiyat <= dip
        && takipBaslangici is { } baslangic && baslangic <= simdi.AddDays(-PencereGun);
}
