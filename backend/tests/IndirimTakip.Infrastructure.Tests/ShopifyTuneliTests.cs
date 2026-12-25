using System.Net;
using IndirimTakip.Core.Scraping;
using IndirimTakip.Infrastructure.Scraping;
using IndirimTakip.Infrastructure.Scraping.Renovafood;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Shopify 429 verince isteğin ev tünelinden tekrarlanması (bkz. ShopifyTuneli). En önemli
/// güvence: tünel kapalıyken ya da çalışmazken çekici tünelden önceki davranışı görüyor.
/// </summary>
public class ShopifyTuneliTests
{
    private const string Adres = "https://takehiq.com/products.json?limit=250&page=1";

    private sealed class SahteSaat(DateTimeOffset simdi) : TimeProvider
    {
        public DateTimeOffset Simdi { get; set; } = simdi;
        public override DateTimeOffset GetUtcNow() => Simdi;
    }

    /// <summary>Gelen istekleri sayan ve sırayla verilen yanıtları dönen sahte işleyici.</summary>
    private sealed class SahteIsleyici(Func<HttpRequestMessage, HttpResponseMessage> yanit) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Istekler { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Istekler.Add(request);
            return Task.FromResult(yanit(request));
        }
    }

    private static HttpResponseMessage Yanit(HttpStatusCode kod) => new(kod);

    private static (HttpMessageInvoker Istemci, SahteIsleyici Dogrudan, SahteIsleyici? Tunel, SahteSaat Saat, ShopifyTuneli Durum)
        Kur(HttpStatusCode dogrudanKod, Func<HttpRequestMessage, HttpResponseMessage>? tunelYaniti, bool tunelVar = true,
            HttpStatusCode? engelKodu = null)
    {
        var saat = new SahteSaat(new DateTimeOffset(2026, 10, 5, 20, 0, 0, TimeSpan.Zero));
        var dogrudan = new SahteIsleyici(_ => Yanit(dogrudanKod));
        var tunel = tunelVar ? new SahteIsleyici(tunelYaniti ?? (_ => Yanit(HttpStatusCode.OK))) : null;
        var durum = new ShopifyTuneli(tunel, saat);
        var isleyici = engelKodu is { } kod
            ? new ShopifyTunelIsleyicisi(durum, NullLogger<ShopifyTunelIsleyicisi>.Instance, kod) { InnerHandler = dogrudan }
            : new ShopifyTunelIsleyicisi(durum, NullLogger<ShopifyTunelIsleyicisi>.Instance) { InnerHandler = dogrudan };
        return (new HttpMessageInvoker(isleyici), dogrudan, tunel, saat, durum);
    }

    private static Task<HttpResponseMessage> Gonder(HttpMessageInvoker istemci, string adres = Adres)
    {
        var istek = new HttpRequestMessage(HttpMethod.Get, adres);
        istek.Headers.UserAgent.ParseAdd("Deneme/1.0");
        return istemci.SendAsync(istek, CancellationToken.None);
    }

    [Fact]
    public async Task Tunel_kapaliyken_429_cekiciye_aynen_gidiyor()
    {
        var (istemci, dogrudan, _, _, durum) = Kur(HttpStatusCode.TooManyRequests, null, tunelVar: false);

        var yanit = await Gonder(istemci);

        Assert.False(durum.Etkin);
        Assert.Equal(HttpStatusCode.TooManyRequests, yanit.StatusCode);
        Assert.Single(dogrudan.Istekler);
    }

    [Fact]
    public async Task Dogrudan_istek_basariliysa_tunel_kullanilmiyor()
    {
        var (istemci, dogrudan, tunel, _, durum) = Kur(HttpStatusCode.OK, null);

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Single(dogrudan.Istekler);
        Assert.Empty(tunel!.Istekler);
        Assert.False(durum.TuneldenGitmeli);
    }

    [Fact]
    public async Task Dogrudan_429_ayni_istekle_tunelden_tekrarlaniyor()
    {
        var (istemci, dogrudan, tunel, _, _) = Kur(HttpStatusCode.TooManyRequests, null);

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Single(dogrudan.Istekler);
        var tuneldeki = Assert.Single(tunel!.Istekler);
        Assert.Equal(Adres, tuneldeki.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, tuneldeki.Method);
        // Başlıklar kopyalanmalı: User-Agent'sız istekleri reddeden mağazalar var.
        Assert.Equal("Deneme/1.0", tuneldeki.Headers.UserAgent.ToString());
        // Aynı istek nesnesi iki kez gönderilemez; tünele kopyası gitmeli.
        Assert.NotSame(dogrudan.Istekler[0], tuneldeki);
    }

    // Varsayılan (Shopify) yalnız 429'da tünele geçiyor; protein7'nin örneği yalnız 403'te.
    [Theory]
    [InlineData(null, HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, false)]
    public async Task Tunele_yalniz_engel_kodunda_geciliyor(HttpStatusCode? engelKodu, HttpStatusCode dogrudanKod, bool tuneldenMi)
    {
        var (istemci, dogrudan, tunel, _, durum) = Kur(dogrudanKod, null, engelKodu: engelKodu);

        var yanit = await Gonder(istemci, "https://protein7.com/xml/sitemap/product.xml");

        Assert.Single(dogrudan.Istekler);
        Assert.Equal(tuneldenMi ? 1 : 0, tunel!.Istekler.Count);
        Assert.Equal(tuneldenMi ? HttpStatusCode.OK : dogrudanKod, yanit.StatusCode);
        Assert.Equal(tuneldenMi, durum.TuneldenGitmeli);
    }

    [Fact]
    public async Task Engelden_sonra_yapiskan_sure_boyunca_dogrudan_denenmiyor_sonra_yine_deneniyor()
    {
        var (istemci, dogrudan, tunel, saat, _) = Kur(HttpStatusCode.TooManyRequests, null);

        await Gonder(istemci);                        // doğrudan 429 -> tünel
        saat.Simdi += TimeSpan.FromMinutes(29);
        await Gonder(istemci);                        // yapışkan: yalnız tünel

        Assert.Single(dogrudan.Istekler);
        Assert.Equal(2, tunel!.Istekler.Count);

        saat.Simdi += TimeSpan.FromMinutes(2);        // 31. dakika: süre doldu
        await Gonder(istemci);                        // önce doğrudan (429), sonra tünel

        Assert.Equal(2, dogrudan.Istekler.Count);
        Assert.Equal(3, tunel.Istekler.Count);
    }

    [Fact]
    public async Task Tunel_calismazsa_dogrudan_429_donuyor_ve_sonraki_istek_yine_dogrudan_deneniyor()
    {
        var (istemci, dogrudan, tunel, _, durum) = Kur(HttpStatusCode.TooManyRequests,
            _ => throw new HttpRequestException("Connection refused"));

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.TooManyRequests, yanit.StatusCode);
        Assert.False(durum.TuneldenGitmeli);

        await Gonder(istemci);
        Assert.Equal(2, dogrudan.Istekler.Count);
        Assert.Equal(2, tunel!.Istekler.Count);
    }

    [Fact]
    public async Task Yapiskan_surede_tunel_duserse_istek_dogrudan_gidiyor()
    {
        var (istemci, dogrudan, _, _, durum) = Kur(HttpStatusCode.OK,
            _ => throw new HttpRequestException("Connection refused"));
        durum.EngelGoruldu();

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Single(dogrudan.Istekler);
    }

    // 5 Ekim 18:34 (UK turu): tünelden 10 mağazanın 10'u 403 aldı ve yapışkan mod bütün istekleri
    // ev IP'sine yolladı. Artık ev IP'si de reddederse çekici tünelden önceki 429'u görüyor.
    [Fact]
    public async Task Tunel_de_reddederse_dogrudan_429_donuyor_ve_yapiskan_mod_kapaniyor()
    {
        var (istemci, _, tunel, _, durum) = Kur(HttpStatusCode.TooManyRequests, _ => Yanit(HttpStatusCode.Forbidden));

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.TooManyRequests, yanit.StatusCode);
        Assert.Single(tunel!.Istekler);
        Assert.False(durum.TuneldenGitmeli);
        Assert.True(durum.Kullanilabilir); // tek ret tüneli kapatmaz
    }

    [Fact]
    public async Task Uc_farkli_magaza_reddedince_tunel_iki_saat_kullanilmiyor()
    {
        var (istemci, _, tunel, saat, durum) = Kur(HttpStatusCode.TooManyRequests, _ => Yanit(HttpStatusCode.Forbidden));

        foreach (var magaza in new[] { "a.com", "b.com", "c.com" })
            await Gonder(istemci, $"https://{magaza}/products.json");
        Assert.False(durum.Kullanilabilir);

        await Gonder(istemci, "https://d.com/products.json");
        Assert.Equal(3, tunel!.Istekler.Count); // kapalıyken ev IP'sine istek gitmiyor

        saat.Simdi += ShopifyTuneli.KapaliSure + TimeSpan.FromMinutes(1);
        await Gonder(istemci, "https://d.com/products.json");
        Assert.Equal(4, tunel.Istekler.Count); // süre dolunca yeniden deneniyor
    }

    [Fact]
    public async Task Ayni_magazanin_tekrar_reddi_bir_kez_sayiliyor()
    {
        var (istemci, _, _, _, durum) = Kur(HttpStatusCode.TooManyRequests, _ => Yanit(HttpStatusCode.Forbidden));

        await Gonder(istemci, "https://a.com/products.json");
        await Gonder(istemci, "https://a.com/products.json");
        await Gonder(istemci, "https://b.com/products.json");

        Assert.True(durum.Kullanilabilir);
    }

    // Türkiye'yi engelleyen tek bir mağaza tüneli herkese kapatmasın: arada başarı varsa sayaç baştan.
    [Fact]
    public async Task Tunelden_basarili_yanit_ret_sayacini_sifirliyor()
    {
        var (istemci, _, _, _, durum) = Kur(HttpStatusCode.TooManyRequests,
            istek => Yanit(istek.RequestUri!.Host == "ok.com" ? HttpStatusCode.OK : HttpStatusCode.Forbidden));

        foreach (var magaza in new[] { "a.com", "b.com", "ok.com", "c.com", "d.com" })
            await Gonder(istemci, $"https://{magaza}/products.json");

        Assert.True(durum.Kullanilabilir);
    }

    [Fact]
    public async Task Yapiskan_modda_tunel_reddederse_istek_dogrudan_gidiyor()
    {
        var (istemci, dogrudan, _, _, durum) = Kur(HttpStatusCode.OK, _ => Yanit(HttpStatusCode.Forbidden));
        durum.EngelGoruldu();

        var yanit = await Gonder(istemci);

        Assert.Equal(HttpStatusCode.OK, yanit.StatusCode);
        Assert.Single(dogrudan.Istekler);
        Assert.False(durum.TuneldenGitmeli);
    }

    [Fact]
    public async Task Tunelde_zaman_asimi_tunel_hatasi_ama_cagiranin_iptali_hata_olarak_yukari_cikiyor()
    {
        // Bağlantı zaman aşımı (iptal istenmeden gelen TaskCanceledException) = tünel çalışmadı.
        var (istemci, _, _, _, _) = Kur(HttpStatusCode.TooManyRequests, _ => throw new TaskCanceledException());
        var yanit = await Gonder(istemci);
        Assert.Equal(HttpStatusCode.TooManyRequests, yanit.StatusCode);

        // Tur iptal edildiyse (deploy, kapanış) yutulmamalı.
        using var iptal = new CancellationTokenSource();
        await iptal.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            istemci.SendAsync(new HttpRequestMessage(HttpMethod.Get, Adres), iptal.Token));
    }

    [Theory]
    [InlineData("http://172.17.0.1:8888")]
    [InlineData(" http://172.17.0.1:8888/ ")]
    public void Gecerli_vekil_adresi_kabul_ediliyor(string adres)
    {
        var uri = ShopifyTuneli.VekilAdresiniOku(adres);
        Assert.Equal("172.17.0.1", uri.Host);
        Assert.Equal(8888, uri.Port);
    }

    [Theory]
    [InlineData("172.17.0.1:8888")]               // şema yok
    [InlineData("https://172.17.0.1:8888")]       // vekile TLS'siz bağlanılıyor
    [InlineData("http://172.17.0.1:8888/yol")]
    [InlineData("http://172.17.0.1:8888/?a=1")]
    [InlineData("vekil")]
    public void Bozuk_vekil_adresi_sessizce_kapali_sayilmiyor(string adres)
    {
        Assert.Throws<InvalidOperationException>(() => ShopifyTuneli.VekilAdresiniOku(adres));
    }

    [Fact]
    public void Bos_ayar_tuneli_kapatiyor()
    {
        Assert.False(ShopifyTuneli.Olustur(null, TimeProvider.System).Etkin);
        Assert.False(ShopifyTuneli.Olustur(" ", TimeProvider.System).Etkin);
    }

    [Fact]
    public async Task Tunel_istemcisi_vekilden_baska_yere_baglanmiyor()
    {
        var vekil = new Uri("http://172.17.0.1:8888");

        Assert.True(ShopifyTuneli.VekilMi(new DnsEndPoint("172.17.0.1", 8888), vekil));
        Assert.False(ShopifyTuneli.VekilMi(new DnsEndPoint("172.17.0.1", 8080), vekil));
        Assert.False(ShopifyTuneli.VekilMi(new DnsEndPoint("localhost", 8888), vekil));
        Assert.False(ShopifyTuneli.VekilMi(new DnsEndPoint("takehiq.com", 443), vekil));

        // Ağa çıkmadan reddediliyor (WebProxy localhost'u vekilsiz gönderir; o yol bu kapıdan geçiyor).
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            ShopifyTuneli.VekileBaglanAsync(new DnsEndPoint("localhost", 80), vekil, CancellationToken.None).AsTask());

        using var isleyici = ShopifyTuneli.IsleyiciOlustur(vekil);
        Assert.True(isleyici.UseProxy);
        Assert.NotNull(isleyici.ConnectCallback);
        // Ev tünelinde Accept-Encoding, Cloudflare'in 403 doğrulamasını tetikledi (13 Ekim).
        Assert.Equal(DecompressionMethods.None, isleyici.AutomaticDecompression);
    }

    // Üretim ayarındaki adres geçerli olmalı; bozuksa Shopify çekicileri her turda hata verirdi.
    [Fact]
    public void Uretim_ayarindaki_tunel_adresi_gecerli()
    {
        var ayarlar = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Production.json")
            .Build();

        using var tunel = ShopifyTuneli.Olustur(ayarlar["Shopify:Tunel"], TimeProvider.System);

        Assert.True(tunel.Etkin);
    }

    // Tünel yalnızca protein7'de (yalnız 403'te, kendi örneğiyle) olmalı. Shopify çekicilerinden 3 Kasım'da
    // kalktı: 429'u hemen başka adresten tekrarlamak, Shopify'ın incelemesinin istediği "Retry-After kadar
    // bekle"nin tersi. Başka bir kaynağın 429'unu da ev bağlantısından aşmak istemiyoruz.
    [Fact]
    public void Tunel_isleyicisi_yalniz_protein7_istemcisinde()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();
        var fabrika = sp.GetRequiredService<IHttpMessageHandlerFactory>();

        var adlar = sp.GetServices<IConfigureOptions<HttpClientFactoryOptions>>()
            .OfType<ConfigureNamedOptions<HttpClientFactoryOptions>>()
            .Select(o => o.Name)
            .Where(ad => !string.IsNullOrEmpty(ad))
            .Distinct();

        var tunelli = new List<string>();
        foreach (var ad in adlar)
        {
            for (var isleyici = fabrika.CreateHandler(ad!); isleyici is DelegatingHandler sarici; isleyici = sarici.InnerHandler!)
            {
                if (sarici is ShopifyTunelIsleyicisi)
                {
                    tunelli.Add(ad!);
                    break;
                }
            }
        }

        Assert.Equal(new[] { "Protein7Scraper" }, tunelli.ToArray());
    }

    // Shopify'ın incelemesi (2 Kasım): mağazalara tarayıcı kimliğiyle istek gitmesin.
    [Fact]
    public void Shopify_cekicileri_bot_kimligiyle_gidiyor()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();
        var fabrika = sp.GetRequiredService<IHttpClientFactory>();

        foreach (var ad in new[] { "BahsScraper", "CommanderNutritionScraper", "FellasScraper", "GigisScraper", "HiqScraper",
                     "KiperinScraper", "SupplementFactoryScraper", "SupraProteinScraper" })
        {
            var ua = fabrika.CreateClient(ad).DefaultRequestHeaders.UserAgent.ToString();
            Assert.Contains("wheyproofbot/1.0", ua);
            Assert.DoesNotContain("Chrome", ua);
        }
    }

    // Renovafood imzasız isteğe 403 veriyor (25 Aralık 2026): kimlik ya da imza düşerse kaynak sessizce bayatlar.
    [Fact]
    public void Renovafood_normal_turda_bot_kimligiyle_ve_imzali()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        using var sp = services.BuildServiceProvider();
        using var kapsam = sp.CreateScope();

        Assert.Contains(kapsam.ServiceProvider.GetServices<IBrandScraper>(), s => s is RenovafoodScraper);
        Assert.Contains("wheyproofbot/1.0",
            sp.GetRequiredService<IHttpClientFactory>().CreateClient("RenovafoodScraper").DefaultRequestHeaders.UserAgent.ToString());

        var zincir = new List<Type>();
        for (var isleyici = sp.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("RenovafoodScraper");
             isleyici is DelegatingHandler sarici; isleyici = sarici.InnerHandler!)
            zincir.Add(sarici.GetType());
        // Önce robots.txt: izin verilmeyen istek imzalanmıyor.
        Assert.Equal([typeof(RobotsTxtIsleyicisi), typeof(WebBotImzaIsleyicisi)],
            zincir.Where(t => t == typeof(RobotsTxtIsleyicisi) || t == typeof(WebBotImzaIsleyicisi)));
    }

    [Fact]
    public void Uretimde_shopify_istekleri_imzalaniyor()
    {
        var ayarlar = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Production.json")
            .Build();

        Assert.True(ayarlar.GetValue<bool>("WebBotAuth:SignRequests"));
    }
}
