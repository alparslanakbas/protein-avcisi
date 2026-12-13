using System.Globalization;
using System.Text;
using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Telegram;

/// <summary>
/// Telegram kanalının günlük mesajı: hangi indirimlerin girdiği ve metnin kendisi.
/// Ağ ve veritabanı yok; ikisi de doğrudan sınanıyor.
/// </summary>
public static class TelegramMesaji
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    // Kanaldan gelen ziyaret Cloudflare analitiğinde ayrı görünsün. /urun/{id} kanonik
    // adrese 301 veriyor ve sorgu dizesini koruyor (13 Aralık'ta ölçüldü).
    // TEK parametre, "&" yok: Telegram href içindeki &amp;'yi ÇÖZMÜYOR. İlk mesajda (13 Aralık)
    // bağlantılar "?utm_source=telegram&amp;utm_medium=…" olarak gitti (t.me/s sayfasının ham
    // HTML'inde &amp;amp; görüldü); kaynak sağlam kaldı, diğer iki parametre bozuldu.
    private const string Utm = "utm_source=telegram";

    /// <summary>
    /// Bugünkü fiyatın son 30 günde en fazla bu kadar günde görülmüş olması gerekiyor (tazelik).
    /// </summary>
    /// <remarks>
    /// Sitenin "olağan fiyat"ı son 30 günde en az 7 günde görülen en yüksek fiyat; geçici bir zamda
    /// (ya da mağazanın varsayılan paketini değiştirdiği günlerde) bu fiyat yükseliyor ve eski fiyata
    /// dönüş "gerçek indirim" sayılıyor. 13 Aralık'ta ilk önizlemenin birinci satırı buydu: ProteinOcean
    /// HIGH+ 29 Ekim-1 Aralık 1.499 TL, 1-10 Aralık 4.399 TL, sonra yine 1.499 TL → "%66 düşük".
    /// Yönetmeliğin ölçütüyle (indirimden önceki 30 günün en düşüğü) indirim değil. Günlük kanal için
    /// fiyatın YENİ olması isteniyor: bu hem o kalıbı eliyor, hem haftalardır süren indirimi "günün
    /// indirimi" diye yeniden sunmuyor.
    /// </remarks>
    public const int EnFazlaGorulduguGun = 6;

    /// <summary>
    /// Sitenin gerçek indirim sırasından (bülteninkiyle aynı sorgu) mesaja girecekler.
    /// </summary>
    /// <param name="sonPaylasilan">Tekrar penceresinde paylaşılan ürünler ve paylaşıldıkları en düşük fiyat.</param>
    /// <param name="bugunkuFiyatGunu">Ürünün (satırın) bugünkü fiyatının ya da daha düşüğünün son 30 günde görüldüğü gün sayısı.</param>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Bayat ya da stokta olmadığı bilinen ürün girmiyor: kanaldaki bağlantı alınamayan bir ürüne gitmesin.</item>
    /// <item>Bugünkü fiyatı son 30 günde <see cref="EnFazlaGorulduguGun"/> günden fazla görülen girmiyor (bkz. o sabit).</item>
    /// <item>Aynı ürün bir kez: bayi kopyası kanonik kimlikle, aynı adla iki satır (iki bayi) adla eleniyor.
    /// Aynı markada aynı fiyat ve aynı olağan fiyat tat kopyası sayılıyor (Multipower Protein Layer'ın iki tadı
    /// ilk önizlemede iki satır kaplıyordu).</item>
    /// <item>Pencere içinde aynı ya da daha düşük fiyata paylaşılmış ürün yeniden girmiyor; daha da ucuzladıysa giriyor.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<DealDto> Sec(
        IEnumerable<DealDto> adaylar, IReadOnlyDictionary<int, decimal> sonPaylasilan,
        IReadOnlyDictionary<int, int> bugunkuFiyatGunu, int adet)
    {
        var secilen = new List<DealDto>();
        var gorulenKimlik = new HashSet<int>();
        var gorulenAd = new HashSet<string>(StringComparer.Ordinal);
        var gorulenTat = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in adaylar)
        {
            if (d.IsStale || d.InStock == false || d.DiscountPercent <= 0)
                continue;
            if (bugunkuFiyatGunu.TryGetValue(d.ProductId, out var gun) && gun > EnFazlaGorulduguGun)
                continue;

            var kimlik = Kimlik(d);
            var marka = d.BrandName.Trim().ToLower(Tr);
            var ad = $"{marka}|{d.ProductName.Trim().ToLower(Tr)}";
            var tat = $"{marka}|{d.CurrentPrice}|{d.ReferencePrice}";
            if (!gorulenKimlik.Add(kimlik) | !gorulenAd.Add(ad) | !gorulenTat.Add(tat))
                continue;
            if (sonPaylasilan.TryGetValue(kimlik, out var eskiFiyat) && d.CurrentPrice >= eskiFiyat)
                continue;

            secilen.Add(d);
            if (secilen.Count >= adet)
                break;
        }

        return secilen;
    }

    /// <summary>Paylaşım kaydında ve tekrar denetiminde kullanılan ürün kimliği.</summary>
    public static int Kimlik(DealDto d) => d.CanonicalProductId ?? d.ProductId;

    /// <summary>Telegram'ın HTML biçiminde mesaj (ayrıştırma modu "HTML").</summary>
    public static string Olustur(IReadOnlyList<DealDto> indirimler, DateOnly gun, string siteAdresi)
    {
        var site = siteAdresi.TrimEnd('/');
        var metin = new StringBuilder();
        metin.Append("<b>Günün gerçek indirimleri</b> · ").Append(gun.ToString("d MMMM", Tr)).Append('\n');
        metin.Append("Fiyat geçmişine göre gerçekten düşenler: bugünkü fiyat, son 30 günün olağan fiyatının altında.\n");

        for (var i = 0; i < indirimler.Count; i++)
        {
            var d = indirimler[i];
            var adres = $"{site}/urun/{d.ProductId}?{Utm}";
            metin.Append('\n').Append(i + 1).Append(". <a href=\"").Append(Kodla(adres)).Append("\">")
                .Append(Kodla(UrunAdi(d))).Append("</a>\n");
            metin.Append("<b>").Append(Fiyat(d.CurrentPrice)).Append("</b> · olağan ").Append(Fiyat(d.ReferencePrice))
                .Append(" · %").Append(Yuzde(d)).Append(" düşük");
            // Bayi satırı: mağaza markanın kendisi değil, okuyucu nereden alacağını bilsin.
            if (!string.IsNullOrWhiteSpace(d.Seller))
                metin.Append(" · ").Append(Kodla(d.Seller.Trim()));
            metin.Append('\n');
        }

        metin.Append("\nFiyatlar paylaşıldığı andaki fiyatlar; mağazada değişebilir.\n");
        metin.Append("Bütün gerçek indirimler: <a href=\"").Append(Kodla($"{site}/?{Utm}")).Append("\">")
            .Append(Kodla(new Uri(site).Host.Replace("www.", string.Empty, StringComparison.OrdinalIgnoreCase)))
            .Append("</a>");
        return metin.ToString();
    }

    /// <summary>
    /// Aynı mesajın WhatsApp kanalına ELLE yapıştırılacak hali (13 Aralık, kullanıcı kararı: WhatsApp'ta
    /// resmî kanal API'si yok, resmî olmayan otomasyon numarayı riske atıyor). Düz metin: kalın yazı
    /// WhatsApp'ın *…* biçiminde, bağlantılar açık adres. Kaynak utm_source=whatsapp: iki kanal ayrı sayılsın.
    /// </summary>
    public static string WhatsApp(IReadOnlyList<DealDto> indirimler, DateOnly gun, string siteAdresi)
    {
        var site = siteAdresi.TrimEnd('/');
        var metin = new StringBuilder();
        metin.Append("*Günün gerçek indirimleri* · ").Append(gun.ToString("d MMMM", Tr)).Append('\n');
        metin.Append("Fiyat geçmişine göre gerçekten düşenler: bugünkü fiyat, son 30 günün olağan fiyatının altında.\n");

        for (var i = 0; i < indirimler.Count; i++)
        {
            var d = indirimler[i];
            metin.Append('\n').Append(i + 1).Append(". ").Append(Sade(UrunAdi(d))).Append('\n');
            metin.Append('*').Append(Fiyat(d.CurrentPrice)).Append("* · olağan ").Append(Fiyat(d.ReferencePrice))
                .Append(" · %").Append(Yuzde(d)).Append(" düşük");
            if (!string.IsNullOrWhiteSpace(d.Seller))
                metin.Append(" · ").Append(Sade(d.Seller.Trim()));
            metin.Append('\n').Append(site).Append("/urun/").Append(d.ProductId).Append("?utm_source=whatsapp\n");
        }

        metin.Append("\nFiyatlar paylaşıldığı andaki fiyatlar; mağazada değişebilir.\n");
        metin.Append("Bütün gerçek indirimler: ").Append(site).Append("/?utm_source=whatsapp");
        return metin.ToString();
    }

    private static string Yuzde(DealDto d) =>
        Math.Round(d.DiscountPercent, MidpointRounding.AwayFromZero).ToString("0", Tr);

    // WhatsApp'ın biçim işaretleri (*kalın*, _italik_, ~üstü çizili~) ürün adında kendiliğinden biçim açmasın.
    private static string Sade(string s) => s.Replace("*", string.Empty).Replace("_", " ").Replace("~", string.Empty);

    /// <summary>Ürün adı markayla başlamıyorsa başına marka eklenir ("ProteinOcean Whey…").</summary>
    internal static string UrunAdi(DealDto d)
    {
        var ad = d.ProductName.Trim();
        var marka = d.BrandName.Trim();
        return Tr.CompareInfo.IsPrefix(ad, marka, CompareOptions.IgnoreCase) ? ad : $"{marka} {ad}";
    }

    /// <summary>"1.499 TL", "1.039,20 TL": kuruş yoksa yazılmıyor.</summary>
    internal static string Fiyat(decimal tl) =>
        (tl == decimal.Truncate(tl) ? tl.ToString("N0", Tr) : tl.ToString("N2", Tr)) + " TL";

    // Telegram HTML'inde kaçırılması gereken yalnız & < > ve öznitelikte ". WebUtility.HtmlEncode
    // Latin-1 harflerini de sayısal varlığa çeviriyordu ("Pirinç" → "Pirin&#231;"): Telegram doğru
    // gösteriyor ama metin şişiyor ve okunmuyordu.
    private static string Kodla(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
