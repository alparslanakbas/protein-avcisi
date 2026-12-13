using System.Globalization;
using System.Net;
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
    private const string Utm = "utm_source=telegram&utm_medium=social&utm_campaign=gunluk-indirim";

    /// <summary>
    /// Sitenin gerçek indirim sırasından (bülteninkiyle aynı sorgu) mesaja girecekler.
    /// </summary>
    /// <param name="sonPaylasilan">Tekrar penceresinde paylaşılan ürünler ve paylaşıldıkları en düşük fiyat.</param>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Bayat ya da stokta olmadığı bilinen ürün girmiyor: kanaldaki bağlantı alınamayan bir ürüne gitmesin.</item>
    /// <item>Aynı ürün bir kez: bayi kopyası kanonik kimlikle, aynı adla iki satır (iki bayi) adla eleniyor.</item>
    /// <item>Pencere içinde aynı ya da daha düşük fiyata paylaşılmış ürün yeniden girmiyor; daha da ucuzladıysa giriyor.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<DealDto> Sec(
        IEnumerable<DealDto> adaylar, IReadOnlyDictionary<int, decimal> sonPaylasilan, int adet)
    {
        var secilen = new List<DealDto>();
        var gorulenKimlik = new HashSet<int>();
        var gorulenAd = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in adaylar)
        {
            if (d.IsStale || d.InStock == false || d.DiscountPercent <= 0)
                continue;

            var kimlik = Kimlik(d);
            var ad = $"{d.BrandName.Trim()}|{d.ProductName.Trim()}".ToLower(Tr);
            if (!gorulenKimlik.Add(kimlik) | !gorulenAd.Add(ad))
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
                .Append(" · %").Append(Math.Round(d.DiscountPercent, MidpointRounding.AwayFromZero).ToString("0", Tr))
                .Append(" düşük");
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

    // Telegram HTML'i yalnız &lt; &gt; &amp; &quot; ve sayısal varlıkları tanıyor; HtmlEncode bunları üretiyor.
    private static string Kodla(string s) => WebUtility.HtmlEncode(s);
}
