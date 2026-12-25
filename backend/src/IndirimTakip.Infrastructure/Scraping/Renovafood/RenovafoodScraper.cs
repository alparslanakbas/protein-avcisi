using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Scraping.Renovafood;

/// <summary>
/// renovafood.com.tr — otuz ikinci kaynak. Altyapı TICIMAX, yani ikas değil —
/// ama sitemap + schema.org deseni birebir aynı çalıştığı için aynı taban
/// sınıf kullanılıyor. Desen platformdan bağımsız: "ürün adreslerini bir
/// sitemap'ten al, veriyi sayfadaki schema.org bloğundan oku".
///
/// <b>ÖLÇÜM (3 Eylül):</b> 38 adresin 38'i de veri verdi, hata yok, süzgeç
/// hiçbir ürünü elemiyor, hepsi stokta. Katalog kolajen, bitkisel çay ve
/// "challenge/detox" paketlerinden oluşuyor — wellness ağırlıklı bir marka.
///
/// Sitemap adresi ikas'takinden farklı: <c>/sitemap/products/0.xml</c>.
///
/// <b>Site sunucumuzun aralığına ürün sayfalarında 403 veriyor, doğrulanmış
/// bota açık.</b> 4 Eylül'den 25 Aralık 2026'ya kadar ev tünelinden okundu.
/// Botumuz 12 Aralık'ta Cloudflare'de doğrulandı; 25 Aralık'ta aynı sayfa aynı
/// sunucudan imzasız 403, imzalı 200 döndü. Artık normal turda, imzalı okunuyor.
/// </summary>
public sealed class RenovafoodScraper(HttpClient httpClient, ILogger<RenovafoodScraper> logger)
    : SitemapSchemaOrgScraper(httpClient, logger)
{
    public override string BrandName => "Renovafood";
    public override string BaseUrl => "https://renovafood.com.tr";
    protected override string SitemapUrl => "https://renovafood.com.tr/sitemap/products/0.xml";

    // Kayıtlı botun beyanı: mağaza başına dakikada en çok ~20 istek.
    protected override TimeSpan DelayBetweenRequests => TimeSpan.FromSeconds(3);
}
