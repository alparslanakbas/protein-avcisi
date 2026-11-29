using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Scraping;

namespace IndirimTakip.Infrastructure.Catalog;

/// <summary>
/// Besin botunun (kullanıcının bilgisayarında çalışan, sayfayı ve etiket görselini yerel
/// bir görsel modele okutan betik) bakacağı ürünler.
/// </summary>
/// <remarks>
/// <b>Kimler giriyor:</b> besin tablosu boş, kimsenin "tablo yok" demediği ve botun daha
/// önce hiç bakmadığı ürünler. Bakılan ürün bir daha listeye girmiyor: sayfa aynı kaldıkça
/// sonuç da aynı kalır, her turda yeniden açmak yalnızca kaynağı yorar.
///
/// <b>Kimler girmiyor:</b>
/// <list type="bullet">
/// <item>Detay tamamlamanın hâlâ dolduracağı satırlar ("elle girilmeli" süzgeciyle aynı kural).</item>
/// <item>Shopify mağazaları: kayıtlı botumuzun sözü her isteğin imzalı ve bot kimliğiyle
/// gitmesi (Shopify incelemesi, 2 Kasım). Bot kullanıcının tarayıcısıyla çalışıyor, o yüzden
/// bu mağazaların sayfasını hiç açmıyor.</item>
/// <item>Supplementler: Cloudflare doğrulaması ev IP'sine geliyor ve aynı ev hattı bu
/// kaynağın günlük toplayıcısını taşıyor. Ev IP'si işaretlenirse toplayıcı da durur.</item>
/// <item>Bayat ürünler (sitenin eşiğiyle 48 saattir taranmayan): sitede listelenmiyorlar, sayfaları
/// çoğu zaman yok. 29 Kasım'da kuyruğun ~%22'siydi (1.098 / 4.983) ve süzgeçten kaçmış eski
/// aksesuarların hepsi bunlardandı (huniye whey tablosu yazılmıştı). Yeniden taranan ürün listeye
/// kendiliğinden döner.</item>
/// </list>
/// Shopify ve Supplementler <c>arastirmaDahil</c> ile listeye "yalnız araştırma" olarak giriyor (29 Kasım):
/// bot sayfayı açmadan web aramasıyla başka sayfalarda arıyor, sayfaları arama motoru
/// getiriyor, bu mağazalara bizden istek gitmiyor. Parametreyi göndermeyen eski bot sürümü
/// onları hiç görmez, yani yanlışlıkla sayfalarını açamaz.
/// </remarks>
public static class BesinBotuIsListesi
{
    /// <summary>
    /// "ertelendi" notuyla damgalanan ürün (web araması yapılamadı: ücretsiz arama ucunun hız sınırı)
    /// bu kadar sonra listeye geri döner. Damgasız bırakmak listenin başını tıkıyordu: bot her turda
    /// aynı ürünleri yeniden alıyor, 80 ertelemede duruyordu (29 Kasım).
    /// </summary>
    public static readonly TimeSpan ErtelemeSuresi = TimeSpan.FromHours(20);

    /// <summary>Botun gitmediği alan adları (Shopify mağazalarına ek olarak).</summary>
    public static readonly IReadOnlyList<string> HaricAdresler = ["www.supplementler.com", "supplementler.com"];

    private static IEnumerable<string> SayfasiAcilmayanlar => RobotsTxtIsleyicisi.ShopifyAdresleri.Concat(HaricAdresler);

    /// <summary>Bot bu ürünün sayfasını açmamalı, yalnız araştırma yapabilir.</summary>
    public static bool YalnizArastirma(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && SayfasiAcilmayanlar.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);

    /// <param name="ekHaric">
    /// Botun o turda bıraktığı alan adları: bot doğrulaması gelen siteye aynı turda yeniden
    /// gidilmiyor ve ürünleri damgalanmıyor (sonra denenebilsin), ama listenin başını da
    /// tıkamasınlar.
    /// </param>
    /// <param name="arastirmaDahil">Shopify ve Supplementler ürünleri de gelsin (yalnız araştırma için).</param>
    public static IQueryable<Product> Sorgu(AppDbContext db, string[] detayMarkalari, IEnumerable<string>? ekHaric = null,
        bool arastirmaDahil = false)
    {
        var bayatlikSiniri = DateTimeOffset.UtcNow.Subtract(DealsQueryService.StaleThreshold);
        var ertelemeSiniri = DateTimeOffset.UtcNow.Subtract(ErtelemeSuresi);
        var sorgu = db.Products.Where(p => p.NutritionJson == null
            && !p.NutritionIsManual
            && (p.NutritionBotCheckedAt == null
                || (p.NutritionBotNote != null && p.NutritionBotNote.StartsWith("ertelendi")
                    && p.NutritionBotCheckedAt < ertelemeSiniri))
            && p.LatestScrapedAt != null && p.LatestScrapedAt >= bayatlikSiniri
            && !(p.Seller == null && p.NutritionCheckedAt == null && detayMarkalari.Contains(p.Brand!.Name)));

        foreach (var adres in (arastirmaDahil ? Enumerable.Empty<string>() : SayfasiAcilmayanlar).Concat(ekHaric ?? []))
        {
            var https = $"https://{adres}/";
            var http = $"http://{adres}/";
            sorgu = sorgu.Where(p => !p.Url.StartsWith(https) && !p.Url.StartsWith(http));
        }

        return sorgu.OrderByDescending(p => p.ClickCount).ThenBy(p => p.Id);
    }
}
