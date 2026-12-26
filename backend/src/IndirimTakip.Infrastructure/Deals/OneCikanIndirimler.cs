using System.Globalization;

namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// Kısa listelere (Telegram kanalının günlük mesajı, haftalık bülten) sitenin gerçek indirim
/// sırasından girecek ürünler. Ağ ve veritabanı yok; doğrudan sınanıyor.
/// </summary>
public static class OneCikanIndirimler
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Bugünkü fiyatın son 30 günde en fazla bu kadar günde görülmüş olması gerekiyor (tazelik, yalnız kanalda).
    /// </summary>
    /// <remarks>
    /// Günlük kanal için fiyatın YENİ olması isteniyor: haftalardır süren indirim "günün indirimi" diye
    /// yeniden sunulmasın. 13 Aralık'ta zamdan eski fiyatına dönen ürünleri (ProteinOcean HIGH+, "%66
    /// düşük") elemek için de konmuştu; onu 24 Aralık'tan beri olağan fiyat kuralının kendisi eliyor
    /// (bkz. PriceSummaryRefresher).
    /// </remarks>
    public const int EnFazlaGorulduguGun = 6;

    /// <summary>Bir markadan en fazla bu kadar ürün (başka marka kalmadıysa sınır uygulanmıyor).</summary>
    /// <remarks>
    /// Mağaza çapında kampanya yapan marka sıranın başını tek başına kaplıyor: 26 Aralık'ta kanalın beş,
    /// bültenin altı ürünü de Torq Nutrition'dı (hepsi %50; sıranın ilk 15'i), oysa 21 markada 335 gerçek indirim vardı.
    /// </remarks>
    public const int MarkaBasinaEnFazla = 2;

    /// <param name="sirali">Sitenin gerçek indirim sırası (en büyük düşüş önce).</param>
    /// <param name="sonPaylasilan">Tekrar penceresinde paylaşılan ürünler ve paylaşıldıkları en düşük fiyat.</param>
    /// <param name="bugunkuFiyatGunu">Ürünün (satırın) bugünkü fiyatının ya da daha düşüğünün son 30 günde görüldüğü gün sayısı.</param>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Bayat ya da stokta olmadığı bilinen ürün girmiyor: bağlantı alınamayan bir ürüne gitmesin.</item>
    /// <item>Bugünkü fiyatı son 30 günde <see cref="EnFazlaGorulduguGun"/> günden fazla görülen girmiyor (bkz. o sabit).</item>
    /// <item>Aynı ürün bir kez: bayi kopyası kanonik kimlikle, aynı adla iki satır (iki bayi) adla eleniyor.
    /// Aynı markada aynı fiyat ve aynı olağan fiyat tat kopyası sayılıyor (Multipower Protein Layer'ın iki tadı
    /// ilk önizlemede iki satır kaplıyordu).</item>
    /// <item>Pencere içinde aynı ya da daha düşük fiyata paylaşılmış ürün yeniden girmiyor; daha da ucuzladıysa giriyor.</item>
    /// <item>Bir markadan en fazla <see cref="MarkaBasinaEnFazla"/> ürün; liste dolmuyorsa boş kalan yerlere
    /// sınıra takılanlar sırayla giriyor.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<DealDto> Sec(
        IEnumerable<DealDto> sirali, int adet,
        IReadOnlyDictionary<int, decimal>? sonPaylasilan = null, IReadOnlyDictionary<int, int>? bugunkuFiyatGunu = null)
    {
        var secilen = new List<DealDto>();
        var sinirUstu = new List<DealDto>();
        var markaSayisi = new Dictionary<string, int>(StringComparer.Ordinal);
        var gorulenKimlik = new HashSet<int>();
        var gorulenAd = new HashSet<string>(StringComparer.Ordinal);
        var gorulenTat = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in sirali)
        {
            if (d.IsStale || d.InStock == false || d.DiscountPercent <= 0)
                continue;
            if (bugunkuFiyatGunu is not null && bugunkuFiyatGunu.TryGetValue(d.ProductId, out var gun) && gun > EnFazlaGorulduguGun)
                continue;

            var kimlik = Kimlik(d);
            var marka = d.BrandName.Trim().ToLower(Tr);
            var ad = $"{marka}|{d.ProductName.Trim().ToLower(Tr)}";
            var tat = $"{marka}|{d.CurrentPrice}|{d.ReferencePrice}";
            if (!gorulenKimlik.Add(kimlik) | !gorulenAd.Add(ad) | !gorulenTat.Add(tat))
                continue;
            if (sonPaylasilan is not null && sonPaylasilan.TryGetValue(kimlik, out var eskiFiyat) && d.CurrentPrice >= eskiFiyat)
                continue;

            var markadan = markaSayisi.GetValueOrDefault(marka);
            if (markadan >= MarkaBasinaEnFazla)
            {
                sinirUstu.Add(d);
                continue;
            }

            markaSayisi[marka] = markadan + 1;
            secilen.Add(d);
            if (secilen.Count >= adet)
                break;
        }

        secilen.AddRange(sinirUstu.Take(adet - secilen.Count));
        return secilen;
    }

    /// <summary>Paylaşım kaydında ve tekrar denetiminde kullanılan ürün kimliği.</summary>
    public static int Kimlik(DealDto d) => d.CanonicalProductId ?? d.ProductId;
}
