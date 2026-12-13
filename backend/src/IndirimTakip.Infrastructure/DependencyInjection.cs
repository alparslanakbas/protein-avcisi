using IndirimTakip.Core.Caching;
using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure.Articles;
using IndirimTakip.Infrastructure.Coupons;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Images;
using IndirimTakip.Infrastructure.Scraping;
using IndirimTakip.Infrastructure.Scraping.Hardline;
using IndirimTakip.Infrastructure.Security;
using IndirimTakip.Infrastructure.Scraping.Hiq;
using IndirimTakip.Infrastructure.Scraping.BigJoy;
using IndirimTakip.Infrastructure.Scraping.Biofitle;
using IndirimTakip.Infrastructure.Scraping.CommanderNutrition;
using IndirimTakip.Infrastructure.Scraping.DrSupplement;
using IndirimTakip.Infrastructure.Scraping.FitCarsi;
using IndirimTakip.Infrastructure.Scraping.Gigis;
using IndirimTakip.Infrastructure.Scraping.Gnc;
using IndirimTakip.Infrastructure.Scraping.Grizzone;
using IndirimTakip.Infrastructure.Scraping.Heyday;
using IndirimTakip.Infrastructure.Scraping.ImperiumSupplements;
using IndirimTakip.Infrastructure.Scraping.Kiperin;
using IndirimTakip.Infrastructure.Scraping.MlaProtein;
using IndirimTakip.Infrastructure.Scraping.MusclePump;
using IndirimTakip.Infrastructure.Scraping.Nois;
using IndirimTakip.Infrastructure.Scraping.NutritionLabels;
using IndirimTakip.Infrastructure.Scraping.PrimeNutrition;
using IndirimTakip.Infrastructure.Scraping.Protein34;
using IndirimTakip.Infrastructure.Scraping.Protein7;
using IndirimTakip.Infrastructure.Scraping.ProteinOcean;
using IndirimTakip.Infrastructure.Scraping.Provitamin;
using IndirimTakip.Infrastructure.Scraping.Renovafood;
using IndirimTakip.Infrastructure.Scraping.S4u;
using IndirimTakip.Infrastructure.Scraping.Ssn;
using IndirimTakip.Infrastructure.Scraping.SpaceSupplements;
using IndirimTakip.Infrastructure.Scraping.SupplementFactory;
using IndirimTakip.Infrastructure.Scraping.SupraProtein;
using IndirimTakip.Infrastructure.Scraping.Supplementler;
using IndirimTakip.Infrastructure.Scraping.ThinkNutrition;
using IndirimTakip.Infrastructure.Scraping.Torq;
using IndirimTakip.Infrastructure.Scraping.West;
using IndirimTakip.Infrastructure.Scraping.SwissNutrition;
using IndirimTakip.Infrastructure.Scraping.Vitabear;
using IndirimTakip.Infrastructure.Scraping.Yesilmarka;
using IndirimTakip.Infrastructure.Scraping.Fellas;
using IndirimTakip.Infrastructure.Scraping.Bahs;
using IndirimTakip.Infrastructure.Scraping.Proteinim;
using IndirimTakip.Infrastructure.Scraping.ProteinPazari;
using IndirimTakip.Infrastructure.Subscribers;
using IndirimTakip.Infrastructure.Telegram;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IndirimTakip.Infrastructure;

public static class DependencyInjection
{
    // Bazı siteler (Cloudflare arkasındakiler dahil) User-Agent'sız istekleri engelliyor.
    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36";

    // Shopify'a kayıtlı bot (WheyProof ile ortak); WebBotAuth:UserAgent ayarı bunu geçersiz kılar.
    // Shopify'ın incelemesi (2 Kasım) hiçbir isteğin Shopify mağazasına tarayıcı kimliğiyle gitmemesini istedi.
    private const string BotKullaniciAjani = "Mozilla/5.0 (compatible; wheyproofbot/1.0; +https://www.wheyproof.com/bot)";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        // Bütün HTTP istemcileri yalnızca genel adreslere bağlanıyor (SSRF
        // koruması, bkz. DisAgBaglantisi). Varsayılan olarak konduğu için
        // yeni bir scraper bunu unutamıyor; iç adrese bilerek giden istemci
        // kendi işleyicisini açıkça seçmek zorunda.
        services.ConfigureHttpClientDefaults(b =>
            b.ConfigurePrimaryHttpMessageHandler(DisAgBaglantisi.IsleyiciOlustur));

        // Tarama bitince genel veri önbelleğini tazeleyen bağımlılık. GERÇEK
        // uygulama Api projesinde (ASP.NET'in çıktı önbelleğine bağlı);
        // buradaki yalnızca Api olmadan çalışan ortamlar (testler, konsol
        // araçları) için boş yedek. TryAdd olduğu için Api'nin kaydını EZMEZ.
        services.TryAddScoped<IPublicCacheRefresher, NullPublicCacheRefresher>();

        // Fiyat özeti (Products üzerindeki önceden hesaplanmış alanlar) her
        // taramadan sonra tek küme sorgusuyla tazeleniyor.
        services.AddScoped<PriceSummaryRefresher>();

        // Shopify mağazalarına ev tüneli YOK (3 Kasım 2026): 429'u hemen başka bir adresten tekrarlıyordu,
        // Shopify'ın incelemesinin istediğinin (Retry-After kadar bekle, bkz. ShopifyKatalog) tam tersi.
        // Tünel yalnız protein7'de kaldı (aşağıda, kendi örneğiyle).
        // Shopify istekleri kayıtlı botun User-Agent'ıyla gidiyor ve imzalanıyor (bkz. WebBotImzasi;
        // WheyProof ile aynı kimlik). Anahtar .env'den; yoksa imzasız ama yine aynı User-Agent'la.
        var botKimligi = configuration["WebBotAuth:UserAgent"] is { Length: > 0 } ayarli ? ayarli.Trim() : BotKullaniciAjani;
        services.AddSingleton(_ => WebBotImzasi.Olustur(configuration["WebBotAuth:PrivateKey"],
            configuration["WebBotAuth:SignatureAgent"], botKimligi, TimeProvider.System,
            configuration.GetValue("WebBotAuth:SignRequests", false)));
        // Her Shopify adresinin robots.txt'si günde bir kez okunup her istekten önce bakılıyor (bkz.
        // RobotsKurallari); izin verilmeyen istek hiç gönderilmiyor, Crawl-delay'e uyuluyor.
        services.AddSingleton(new RobotsTxtOnbellegi(TimeProvider.System));

        services.AddHttpClient<HiqScraper>(client =>
        {
            client.BaseAddress = new Uri("https://takehiq.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<HiqScraper>());

        // Commander Nutrition — HIQ ile aynı Shopify products.json deseni.
        // VM'den erişim test edildi (200), Cloudflare engeli yok.
        services.AddHttpClient<CommanderNutritionScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.commandernutrition.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<CommanderNutritionScraper>());

        // Supra Protein — Commander/HIQ ile aynı Shopify products.json deseni.
        services.AddHttpClient<SupraProteinScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.supraprotein.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<SupraProteinScraper>());

        // Supplement Factory — Supra/Commander ile aynı Shopify deseni.
        services.AddHttpClient<SupplementFactoryScraper>(client =>
        {
            client.BaseAddress = new Uri("https://supplementfactory.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<SupplementFactoryScraper>());

        // Space Supplements — custom Laravel mağaza; sitemap + ürün
        // sayfasındaki schema.org Product verisi, toplam yedi adres.
        services.AddHttpClient<SpaceSupplementsScraper>(client =>
        {
            client.BaseAddress = new Uri("https://spacegymsupplements.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<SpaceSupplementsScraper>());

        // protein7 — BAYİ (çok markalı) kaynak. Ürün başına bir istek attığı
        // için DailyOnly: 6 saatlik genel tura değil, günde bir kez çalışan
        // tura giriyor (bkz. DailyScrapingBackgroundService).
        services.AddHttpClient<Protein7Scraper>(client =>
        {
            client.BaseAddress = new Uri("https://protein7.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            // ~900 ürün sayfası tek tek geziliyor; tek sayfa için varsayılan
            // timeout yeterli ama yavaş yanıtlarda takılıp kalmasın.
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(sp => new ShopifyTunelIsleyicisi(
            sp.GetRequiredKeyedService<ShopifyTuneli>(nameof(Protein7Scraper)),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<ShopifyTunelIsleyicisi>>(),
            System.Net.HttpStatusCode.Forbidden));
        // 26 Ekim'den beri sunucunun IP'sine 403 (bkz. ShopifyTunelIsleyicisi): doğrudan 403'te ev
        // tünelinden. Kendi tünel örneği var: Shopify'ın "engel görüldü" durumu buna, bununki Shopify'a geçmesin.
        services.AddKeyedSingleton(nameof(Protein7Scraper),
            (_, _) => ShopifyTuneli.Olustur(configuration["Shopify:Tunel"], TimeProvider.System));
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<Protein7Scraper>());

        // Provitamin — Wix tabanlı çok markalı bayi. Ürün detayları sitemap
        // adreslerinden tek tek okunduğu için günde bir çalışan kaynak.
        services.AddHttpClient<ProvitaminScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.provitamin.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ProvitaminScraper>());

        // Fit Çarşı — ÜÇÜNCÜ BAYİ, özel ASP.NET mağazası. Ürün başına istek
        // ATMIYOR (25 marka sayfası yetiyor), o yüzden DailyOnly değil.
        services.AddHttpClient<FitCarsiScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.fitcarsi.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<FitCarsiScraper>());

        services.AddHttpClient<SsnScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.ssnsports.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<SsnScraper>());

        // S4U — OpenCart, ürün sayfasındaki schema.org bloğu. Marka katalogda
        // ZATEN var (protein7 üzerinden); ad birebir aynı olduğu için aynı
        // Brand kaydına düşüyor, Seller null kaldığından bayi kayıtlarından
        // ayrılıyor.
        services.AddHttpClient<S4uScraper>(client =>
        {
            client.BaseAddress = new Uri("https://s4u.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<S4uScraper>());

        // Vitabear — Laravel; katalogun tamamı TEK istekle JSON olarak
        // geliyor (`/products/get?cat=all`). Çerez/CSRF gerekmiyor.
        // Marka katalogda YOKTU (3 Eylül'de canlı marka listesiyle
        // doğrulandı), yani kopya Brand riski yok.
        services.AddHttpClient<VitabearScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.vitabear.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<VitabearScraper>());

        // Gigi's — 1 Ekim 2026'dan beri Shopify (products.json, Bahs deseni);
        // öncesinde ikas'tı (bkz. GigisScraper).
        services.AddHttpClient<GigisScraper>(client =>
        {
            client.BaseAddress = new Uri("https://gigis.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<GigisScraper>());

        // MLA Protein — Gigi's ile aynı desen, farkı ÇOK MARKALI olması:
        // marka ürün sayfasından okunuyor (Nutraxin, Dr. Pan, FitNut,
        // Seedn Grains de satıyor).
        services.AddHttpClient<MlaProteinScraper>(client =>
        {
            client.BaseAddress = new Uri("https://mlaprotein.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<MlaProteinScraper>());

        // protein34 — DÖRDÜNCÜ BAYİ, IdeaSoft. Marka ürün sayfasından
        // okunuyor; taşıdığı 14 markanın hepsi katalogda zaten var, yeni
        // üretici getirmiyor. Değeri aynı ürün için ek bir fiyat noktası.
        services.AddHttpClient<Protein34Scraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.protein34.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<Protein34Scraper>());

        // Grizzone / Kiperin / Renovafood — üçü de "sitemap + ürün sayfasındaki
        // schema.org" deseni. İlk ikisi ikas, Renovafood Ticimax; desen
        // platformdan bağımsız çalıştığı için aynı taban sınıfı paylaşıyorlar.
        services.AddHttpClient<GrizzoneScraper>(client =>
        {
            client.BaseAddress = new Uri("https://grizzone.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<GrizzoneScraper>());

        // Kiperin 5 Kasım 2026'da ikas'tan Shopify'a geçti (kiperin.com): öbür Shopify mağazaları gibi
        // bot kimliği, robots.txt ve imza.
        services.AddHttpClient<KiperinScraper>(client =>
        {
            client.BaseAddress = new Uri("https://kiperin.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<KiperinScraper>());

        services.AddHttpClient<FellasScraper>(client =>
        {
            client.BaseAddress = new Uri("https://fellasfoods.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<FellasScraper>());

        services.AddHttpClient<BahsScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.bahsbar.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(botKimligi);
            client.Timeout = TimeSpan.FromSeconds(30);
        }).AddHttpMessageHandler(RobotsIsleyicisi).AddHttpMessageHandler(ImzaIsleyicisi);
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<BahsScraper>());

        services.AddHttpClient<ProteinimScraper>(client =>
        {
            client.BaseAddress = new Uri("https://proteinim.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ProteinimScraper>());

        // proteinpazari 49 kategori sayfası geziyor; her sayfa 650 kB'a kadar
        // çıkabiliyor, o yüzden zaman aşımı diğerlerinden uzun.
        services.AddHttpClient<ProteinPazariScraper>(client =>
        {
            client.BaseAddress = new Uri("https://proteinpazari.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ProteinPazariScraper>());

        // RENOVAFOOD — SUNUCUDA TARANMIYOR, DIŞARIDAN GÖNDERİLİYOR.
        //
        // Site sunucumuzun datacenter aralığını engelliyor: ürün sayfaları
        // VM'den 403 (User-Agent'lı da, UA'sız da), ev bağlantısından 200.
        // Supplementler'le aynı sebep, tek farkı oradaki engelin Cloudflare
        // managed challenge, buradakinin düz 403 olması — çözüm aynı tünel.
        // 4 Eylül'de ölçüldü: normal çıkıştan 403, tünelden 200 (750 kB).
        //
        // KAYIT BİLEREK YARIM: Supplementler'deki gerekçenin aynısı —
        // IBrandScraper olarak kaydedilirse 6 saatlik tur bu kaynağı da
        // denemeye kalkar ve her turda 403'e takılıp hata üretir.
        services.AddHttpClient<RenovafoodScraper>(client =>
        {
            client.BaseAddress = new Uri("https://renovafood.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddHttpClient<TorqScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.torqnutrition.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<TorqScraper>());

        services.AddHttpClient<WestNutritionScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.westnutrition.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<WestNutritionScraper>());

        services.AddHttpClient<HardlineScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.hardlinenutrition.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<HardlineScraper>());

        services.AddHttpClient<ProteinOceanScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ProteinOceanScraper>());

        // Nois Nutrition — İkas public storefront GraphQL kataloğu. Besin
        // değeri etiket görselinden OCR ile (bkz. NoisScraper.FetchDetailsAsync).
        services.AddSingleton<INutritionLabelOcr, TesseractLabelOcr>();
        services.AddHttpClient<NoisScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<NoisScraper>());

        // Dr Supplement — İkas public storefront GraphQL kataloğu.
        services.AddHttpClient<DrSupplementScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<DrSupplementScraper>());

        // Biofitle — İkas public storefront GraphQL kataloğu; yalnız açıkça
        // yüksek proteinli kahvaltılık gevrekler kapsamda.
        services.AddHttpClient<BiofitleScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<BiofitleScraper>());

        // Muscle Pump — AKINSOFT public ürün sitemap'i ve ürün HTML'i.
        // Fitness aksesuarları ve kombinasyon altındaki standlar sitemap
        // aşamasında elenir.
        services.AddHttpClient<MusclePumpScraper>(client =>
        {
            client.BaseAddress = new Uri("https://musclepump.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<MusclePumpScraper>());

        // GNC Türkiye — ProteinOcean/Yeşilmarka ile aynı ikas storefront API'si.
        services.AddHttpClient<GncScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<GncScraper>());

        // Heyday — GNC ile aynı ikas storefront API'si, farkı yalnızca kimlikler.
        services.AddHttpClient<HeydayScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<HeydayScraper>());

        // Think Nutrition — GNC/Heyday ile aynı ikas storefront API'si.
        services.AddHttpClient<ThinkNutritionScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ThinkNutritionScraper>());

        // Imperium Supplements — GNC/Heyday ile aynı ikas storefront API'si.
        services.AddHttpClient<ImperiumSupplementsScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<ImperiumSupplementsScraper>());

        // Prime Nutrition — 27 Eylül'den beri BigJoy ile aynı altyapı: katalog
        // sitenin /api/products ucundan tek istekte (bkz. scraper yorumu).
        services.AddHttpClient<PrimeNutritionScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.primenutrition.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<PrimeNutritionScraper>());

        services.AddHttpClient<YesilmarkaScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<YesilmarkaScraper>());

        services.AddHttpClient<SwissNutritionScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.myikas.com/");
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<SwissNutritionScraper>());

        services.AddHttpClient<BigJoyScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.bigjoy.com.tr/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        });
        services.AddScoped<IBrandScraper>(sp => sp.GetRequiredService<BigJoyScraper>());

        // Supplementler DEVRE DIŞI — kod hazır ve doğrulandı (545 ürün, 29
        // marka) ama sunucudan siteye erişilemiyor: site Cloudflare bot
        // koruması arkasında ve veri merkezi IP'lerini 403 ile engelliyor
        // (ana sayfa dahil her istek). Geliştirme makinesinden çalışıyor,
        // üretimden çalışmıyor. Bot korumasını aşmak seçenek değil; doğru
        // yol siteden izin/veri akışı istemek. İzin gelirse aşağıdaki iki
        // satırı geri açmak yeterli.
        //
        // SUPPLEMENTLER — SUNUCUDA TARANMIYOR, DIŞARIDAN GÖNDERİLİYOR.
        //
        // Site sunucumuzun datacenter aralığını Cloudflare managed challenge
        // ile karşılıyor (403 gövdesi "Just a moment..." sayfası); ev
        // bağlantısından 200 dönüyor. Bu yüzden toplama geliştirme
        // makinesinde çalışıyor (IndirimTakip.Toplayici) ve sonucu
        // POST /api/ingest/supplementler ucuna gönderiyor.
        //
        // KAYIT BİLEREK YARIM: yalnızca somut tip kaydediliyor, IBrandScraper
        // OLARAK KAYDEDİLMİYOR. İkincisi eklenirse 6 saatlik tarama turu bu
        // kaynağı da denemeye kalkar ve her turda challenge'a takılıp hata
        // üretir. Uç, markanın adını/adresini okumak için somut tipi
        // çözümlüyor; ScrapeAsync sunucuda hiç çağrılmıyor.
        services.AddHttpClient<SupplementlerScraper>(client =>
        {
            client.BaseAddress = new Uri("https://www.supplementler.com/");
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // Arama motorlarına sayfa değişikliği bildirimi (Bing/Yandex/Seznam).
        services.AddHttpClient<IndexNowClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
        });

        // Puan tazeleme, markaya özel bir scraper'a bağlı değil: tüm markalar
        // puanı ürün sayfasında aynı schema.org alanlarıyla verdiği için tek
        // bir genel istemci yetiyor (bkz. ProductRatingRefreshService).
        services.AddHttpClient(ProductRatingRefreshService.RatingHttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
        }).AddHttpMessageHandler(sp => new RobotsTxtIsleyicisi(sp.GetRequiredService<RobotsTxtOnbellegi>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RobotsTxtIsleyicisi>>(), RobotsTxtIsleyicisi.ShopifyAdresleri))
            .AddHttpMessageHandler(sp => new WebBotImzaIsleyicisi(sp.GetRequiredService<WebBotImzasi>(), RobotsTxtIsleyicisi.ShopifyAdresleri));
        services.AddScoped<ProductRatingRefreshService>();

        services.AddScoped<ScrapeIngestionService>();
        services.AddScoped<ProductDetailBackfillService>();
        services.AddScoped<DealsQueryService>();
        services.AddScoped<KampanyaIndirimServisi>();
        services.AddScoped<FiyatEndeksiServisi>();
        services.AddScoped<CatalogStatsQueryService>();
        services.AddScoped<ValuePicksQueryService>();
        services.AddScoped<PriceHistoryQueryService>();
        services.AddScoped<CouponService>();
        services.AddScoped<IndirimTakip.Infrastructure.Catalog.ManualProductDataService>();
        services.AddScoped<ArticleService>();
        services.AddHostedService<ScrapingBackgroundService>();
        // Günde bir kez, 00:00 Türkiye saatinde çalışan kaynaklar (bkz. IBrandScraper.DailyOnly).
        services.AddHostedService<DailyScrapingBackgroundService>();
        services.AddHostedService<DescriptionBackfillBackgroundService>();
        services.AddHostedService<RatingRefreshBackgroundService>();

        // Guvenlik olayi kaydi. Sayac bellekte tutuldugu icin MemoryCache sart;
        // TTL sayesinde sozluk kendi kendini temizliyor (bkz. SecurityEventRecorder).
        services.AddMemoryCache();
        // Kendi kapsamini actigi icin singleton; bkz. SecurityEventRecorder.
        services.AddSingleton<SecurityEventRecorder>();

        services.AddSingleton<AdminFailureRecorder>();

        // ÜRÜN GÖRSELLERİ. Ayarlar POCO olarak kaydediliyor (IOptions değil),
        // çünkü DealsQueryService istek başına yaratılıyor ve yalnızca taban
        // adresi okuyor — araya bir IOptions katmanı koymanın karşılığı yok.
        var gorselAyarlari = new ProductImageOptions();
        configuration.GetSection("ProductImages").Bind(gorselAyarlari);
        if (string.IsNullOrWhiteSpace(gorselAyarlari.TabanAdres))
            gorselAyarlari.TabanAdres = (configuration["PublicBaseUrl"] ?? string.Empty).TrimEnd('/') + "/api/gorsel";
        services.AddSingleton(gorselAyarlari);
        services.AddSingleton<ProductImageStore>();
        services.AddHostedService<ProductImageBackgroundService>();

        // Kaynakların CDN'lerinden indiriyor. Bir kimlik veriliyor: bazı kaynaklar UA'sız isteklere
        // görsel vermiyor (Supplementler ve Renovafood'da ölçülmüş bir davranış). Shopify'ınkiler
        // (mağaza adresleri ve cdn.shopify.com) kayıtlı botun kimliğiyle ve imzalı gidiyor.
        services.AddHttpClient(ProductImageStore.HttpClientAdi, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (compatible; ProteinAvcisiBot/1.0; +https://www.proteinavcisi.com.tr)");
        }).AddHttpMessageHandler(sp => new WebBotImzaIsleyicisi(sp.GetRequiredService<WebBotImzasi>(), ShopifyGorselAdresleri));
        services.AddHostedService<SecurityEventRetentionService>();

        services.AddHttpClient<IEmailSender, BrevoEmailSender>(client =>
        {
            client.BaseAddress = new Uri("https://api.brevo.com/");
        });
        services.AddScoped<EmailAddressValidator>();
        services.AddScoped<SubscriberService>();
        services.AddScoped<DigestService>();
        services.AddScoped<ProductWatchService>();
        services.AddScoped<ProductWatchNotifier>();
        services.AddScoped<FavoriteService>();
        services.AddHostedService<DigestBackgroundService>();

        // Telegram kanalına günlük gerçek indirim mesajı. Bot anahtarı adresin içinde gidiyor:
        // bu istemcinin HttpClient günlüğü kapalı, yoksa her istek anahtarı günlüğe yazardı.
        services.AddHttpClient<ITelegramGonderici, TelegramGonderici>(client =>
        {
            client.BaseAddress = new Uri("https://api.telegram.org/");
            client.Timeout = TimeSpan.FromSeconds(20);
        }).RemoveAllLoggers();
        services.AddScoped<TelegramGunlukIndirim>();
        services.AddHostedService<TelegramGunlukIndirimBackgroundService>();

        return services;
    }

    private static RobotsTxtIsleyicisi RobotsIsleyicisi(IServiceProvider sp) =>
        new(sp.GetRequiredService<RobotsTxtOnbellegi>(), sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RobotsTxtIsleyicisi>>());

    // Robots'tan sonra: izin verilmeyen istek imzalanmıyor.
    private static WebBotImzaIsleyicisi ImzaIsleyicisi(IServiceProvider sp) =>
        new(sp.GetRequiredService<WebBotImzasi>());

    // Shopify görselleri: mağazaların kendi adresleri ve Shopify'ın CDN'i.
    private static readonly IReadOnlySet<string> ShopifyGorselAdresleri =
        new HashSet<string>(RobotsTxtIsleyicisi.ShopifyAdresleri.Append("cdn.shopify.com"), StringComparer.OrdinalIgnoreCase);
}
