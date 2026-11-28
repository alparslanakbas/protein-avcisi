using IndirimTakip.Core.Entities;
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
/// bu mağazalara hiç gitmiyor; görselleri için ayrı bir yol gerekecek.</item>
/// <item>Supplementler: Cloudflare doğrulaması ev IP'sine geliyor ve aynı ev hattı bu
/// kaynağın günlük toplayıcısını taşıyor. Ev IP'si işaretlenirse toplayıcı da durur.</item>
/// </list>
/// </remarks>
public static class BesinBotuIsListesi
{
    /// <summary>Botun gitmediği alan adları (Shopify mağazalarına ek olarak).</summary>
    public static readonly IReadOnlyList<string> HaricAdresler = ["www.supplementler.com", "supplementler.com"];

    /// <param name="ekHaric">
    /// Botun o turda bıraktığı alan adları: bot doğrulaması gelen siteye aynı turda yeniden
    /// gidilmiyor ve ürünleri damgalanmıyor (sonra denenebilsin), ama listenin başını da
    /// tıkamasınlar.
    /// </param>
    public static IQueryable<Product> Sorgu(AppDbContext db, string[] detayMarkalari, IEnumerable<string>? ekHaric = null)
    {
        var sorgu = db.Products.Where(p => p.NutritionJson == null
            && !p.NutritionIsManual
            && p.NutritionBotCheckedAt == null
            && !(p.Seller == null && p.NutritionCheckedAt == null && detayMarkalari.Contains(p.Brand!.Name)));

        foreach (var adres in RobotsTxtIsleyicisi.ShopifyAdresleri.Concat(HaricAdresler).Concat(ekHaric ?? []))
        {
            var https = $"https://{adres}/";
            var http = $"http://{adres}/";
            sorgu = sorgu.Where(p => !p.Url.StartsWith(https) && !p.Url.StartsWith(http));
        }

        return sorgu.OrderByDescending(p => p.ClickCount).ThenBy(p => p.Id);
    }
}
