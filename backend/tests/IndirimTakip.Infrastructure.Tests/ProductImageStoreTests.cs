using IndirimTakip.Infrastructure.Images;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Dosya adı üretimi ve adres çözümü. İkisi de saf; asıl indirme/küçültme
/// ağ ve disk gerektirdiği için canlıya karşı ölçüldü.
/// </summary>
public class ProductImageStoreTests
{
    /// <summary>
    /// Ad kaynak adresin özeti olduğu için AYNI adres her zaman aynı adı
    /// vermeli — "indirilmiş mi" sorusunun cevabı buna dayanıyor.
    /// </summary>
    [Fact]
    public void Ayni_adres_ayni_dosya_adini_veriyor()
    {
        var a = ProductImageStore.DosyaAdi("https://proteinim.com/wp-content/uploads/2026/06/L-Glutamine-Powder.jpg");
        var b = ProductImageStore.DosyaAdi("https://proteinim.com/wp-content/uploads/2026/06/L-Glutamine-Powder.jpg");

        Assert.Equal(a, b);
        Assert.EndsWith(".webp", a);
    }

    [Fact]
    public void Farkli_adres_farkli_dosya_adi()
    {
        var a = ProductImageStore.DosyaAdi("https://ornek.com/a.jpg");
        var b = ProductImageStore.DosyaAdi("https://ornek.com/b.jpg");

        Assert.NotEqual(a, b);
    }

    /// <summary>
    /// Ad kolonun sınırına (64) rahatça sığmalı; sığmazsa kayıt kesilir ve
    /// dosya bir daha bulunamaz.
    /// </summary>
    [Fact]
    public void Dosya_adi_kolon_sinirina_siğiyor()
    {
        var ad = ProductImageStore.DosyaAdi("https://ornek.com/" + new string('u', 2000) + ".jpg");

        Assert.True(ad.Length <= 64, $"dosya adı {ad.Length} karakter");
    }

    [Theory]
    [InlineData("https://api.proteinavcisi.com.tr/api/gorsel")]
    // Sondaki eğik çizgi çift eğik çizgi üretmemeli.
    [InlineData("https://api.proteinavcisi.com.tr/api/gorsel/")]
    public void Genel_adres_dogru_birlestiriliyor(string taban)
    {
        var adres = ProductImageStore.GenelAdres("abc123.webp", taban);

        Assert.Equal("https://api.proteinavcisi.com.tr/api/gorsel/abc123.webp", adres);
    }

    /// <summary>
    /// Yerel kopya yokken null dönmeli: çağıran taraf bu durumda KAYNAK
    /// adrese düşüyor, yani indirme tamamlanana kadar site eskisi gibi
    /// çalışıyor.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Yerel_kopya_yoksa_null(string? yerel)
    {
        Assert.Null(ProductImageStore.GenelAdres(yerel, "https://ornek.com/gorsel"));
    }
    /// <summary>
    /// ASIL İŞ BU: 1200 px bir görsel 400 px'e inmeli ve WebP olarak
    /// yazılmalı. Kütüphane yolu (kod çözme, yeniden boyutlandırma, WebP
    /// kodlama) deploy'dan önce en az bir kez GERÇEKTEN çalışmalı.
    /// </summary>
    [Fact]
    public async Task Buyuk_gorsel_400_pikselde_webp_oluyor()
    {
        using var girdi = SahteGorsel(1200, 900);

        var webp = await ProductImageStore.KucultAsync(girdi, 78, ProductImageStore.EnFazlaKenar, CancellationToken.None);

        Assert.NotEmpty(webp);
        // WebP kabı: "RIFF" + boyut + "WEBP".
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(webp, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(webp, 8, 4));

        using var sonuc = SixLabors.ImageSharp.Image.Load(webp);
        Assert.Equal(ProductImageStore.EnFazlaKenar, sonuc.Width);
        Assert.Equal(300, sonuc.Height); // 1200x900 -> 400x300, en-boy korunuyor
    }

    /// <summary>
    /// Sınırın altındaki görsel BÜYÜTÜLMEMELİ — büyütmek bayt ekler,
    /// görüntü eklemez.
    /// </summary>
    [Fact]
    public async Task Kucuk_gorsel_buyutulmuyor()
    {
        using var girdi = SahteGorsel(150, 150);

        var webp = await ProductImageStore.KucultAsync(girdi, 78, ProductImageStore.EnFazlaKenar, CancellationToken.None);

        using var sonuc = SixLabors.ImageSharp.Image.Load(webp);
        Assert.Equal(150, sonuc.Width);
        Assert.Equal(150, sonuc.Height);
    }

    /// <summary>
    /// Birkaç düzine baytlık bir dosya başlığında 30000x30000 yazıyor. Kod
    /// çözücüye verilseydi ~3,6 GB piksel belleği isterdi; sınır başlıkta
    /// yakalanmalı. Mesaj bizim kontrolümüze ait, yani kütüphanenin başka
    /// bir hatası testi geçiremez.
    /// </summary>
    [Fact]
    public async Task Basligi_dev_boyut_soyleyen_gorsel_acilmiyor()
    {
        using var girdi = new MemoryStream(BmpBasligi(30_000, 30_000));

        var hata = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ProductImageStore.KucultAsync(girdi, 78, ProductImageStore.EnFazlaKenar, CancellationToken.None));

        Assert.Contains("piksel sınırını aştı", hata.Message);
        Assert.Contains("30000x30000", hata.Message);
    }

    /// <summary>
    /// Afiş botunun aldığı kopya: mağazanın görseli 1200 piksele iniyor, diske yazılmıyor; mağaza
    /// görseli vermiyorsa null (bot o zaman 400 piksellik kopyayla çiziyor).
    /// </summary>
    [Theory]
    [InlineData(System.Net.HttpStatusCode.OK, 1200)]
    [InlineData(System.Net.HttpStatusCode.NotFound, null)]
    public async Task Buyuk_kopya_1200_piksel_ve_diske_yazilmiyor(System.Net.HttpStatusCode kod, int? genislik)
    {
        using var girdi = SahteGorsel(3000, 1500);
        var dizin = Path.Combine(Path.GetTempPath(), "buyuk-kopya-" + Guid.NewGuid().ToString("N"));
        var depo = new ProductImageStore(
            new SabitYanit(kod, girdi.ToArray()), new ProductImageOptions { Dizin = dizin }, NullLogger<ProductImageStore>.Instance);

        var webp = await depo.BuyukKopyaAsync("https://ornek.com/a.png", 1200, CancellationToken.None);

        Assert.False(Directory.Exists(dizin));
        Assert.Equal(genislik, webp is null ? null : SixLabors.ImageSharp.Image.Identify(webp).Width);
    }

    private sealed class SabitYanit(System.Net.HttpStatusCode kod, byte[] govde) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(kod) { Content = new ByteArrayContent(govde) });
    }

    // Sıkıştırmasız 24 bit BMP'nin yalnızca başlığı (14 + 40 bayt), piksel yok.
    private static byte[] BmpBasligi(int genislik, int yukseklik)
    {
        var b = new byte[54];
        b[0] = (byte)'B';
        b[1] = (byte)'M';
        BitConverter.GetBytes(54).CopyTo(b, 2);      // dosya boyutu
        BitConverter.GetBytes(54).CopyTo(b, 10);     // piksel verisinin yeri
        BitConverter.GetBytes(40).CopyTo(b, 14);     // bilgi başlığı boyutu
        BitConverter.GetBytes(genislik).CopyTo(b, 18);
        BitConverter.GetBytes(yukseklik).CopyTo(b, 22);
        BitConverter.GetBytes((short)1).CopyTo(b, 26);   // düzlem
        BitConverter.GetBytes((short)24).CopyTo(b, 28);  // bit/piksel
        return b;
    }

    private static MemoryStream SahteGorsel(int genislik, int yukseklik)
    {
        using var gorsel = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(genislik, yukseklik);
        gorsel.Mutate(x => x.BackgroundColor(SixLabors.ImageSharp.Color.CornflowerBlue));

        var akis = new MemoryStream();
        gorsel.Save(akis, new PngEncoder());
        akis.Position = 0;
        return akis;
    }

    /// <summary>
    /// Zaman aşımı "bu görsel indirilemedi" demek, "uygulama kapanıyor" değil.
    /// HttpClient onu TaskCanceledException olarak atıyor; filtre türüne bakarken
    /// istisna dışarı kaçıyor ve arka plan servisi döngüden çıkıyordu (18 Eylül).
    /// </summary>
    [Fact]
    public async Task Zaman_asimi_null_doner_servisi_durdurmaz()
    {
        var dizin = Path.Combine(Path.GetTempPath(), "gorsel-test-" + Guid.NewGuid().ToString("N"));
        var store = new ProductImageStore(
            new ZamanAsimiFabrikasi(),
            new ProductImageOptions { Dizin = dizin },
            NullLogger<ProductImageStore>.Instance);

        var sonuc = await store.IndirAsync("https://ornek.com/yavas.jpg", CancellationToken.None);

        Assert.Null(sonuc);
    }

    /// <summary>Gerçek iptal (jeton tetiklenmiş) yine yukarı çıkmalı.</summary>
    [Fact]
    public async Task Gercek_iptal_yukari_cikar()
    {
        var store = new ProductImageStore(
            new ZamanAsimiFabrikasi(),
            new ProductImageOptions { Dizin = Path.GetTempPath() },
            NullLogger<ProductImageStore>.Instance);
        using var iptal = new CancellationTokenSource();
        iptal.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.IndirAsync("https://ornek.com/iptal.jpg", iptal.Token));
    }

    private sealed class ZamanAsimiFabrikasi : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new ZamanAsimiHandler());
    }

    private sealed class ZamanAsimiHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");
        }
    }
}
