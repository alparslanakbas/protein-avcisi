using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Images;
using Microsoft.Extensions.Logging.Abstractions;

namespace IndirimTakip.Infrastructure.Tests;

// /haftanin-avi: afiş botunun bıraktığı liste ve ürünün altındaki fiyat çizgisi.
public class HaftaninAviTests
{
    private static readonly DateTimeOffset Bugun = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private static PricePointDto Nokta(int gunOnce, decimal fiyat, int saat = 0) => new(fiyat, Bugun.AddDays(-gunOnce).AddHours(saat));

    [Fact]
    public void Cizgi_yalnizca_fiyatin_degistigi_yerde_basamak_yapar()
    {
        var (gun, raf) = HaftaninAviServisi.Raf([Nokta(70, 749m), Nokta(15, 749m), Nokta(14, 374.5m), Nokta(0, 374.5m)]);

        Assert.Equal(60, gun);
        Assert.Equal([new RafAdimi(0m, 749m), new RafAdimi(0.75m, 374.5m)], raf); // 60 günün 45'i eski fiyatla
    }

    [Fact]
    public void Pencereden_once_degisen_fiyat_cizginin_basina_yazilir()
    {
        // Pencere 59 gün önce başlıyor; o gün okuma yok, geçerli fiyat 65 gün öncekidir (80 gün önceki değil).
        var (_, raf) = HaftaninAviServisi.Raf([Nokta(80, 500m), Nokta(65, 900m), Nokta(2, 800m), Nokta(0, 800m)]);

        Assert.Equal([900m, 800m], raf.Select(r => r.Fiyat));
        Assert.Equal(0m, raf[0].Basla);
    }

    [Fact]
    public void Bir_gunde_iki_fiyat_varsa_dusugu_sayilir()
    {
        var (_, raf) = HaftaninAviServisi.Raf([Nokta(10, 100m), Nokta(5, 100m), Nokta(5, 80m, 3), Nokta(4, 100m), Nokta(0, 100m)]);
        Assert.Equal([100m, 80m, 100m], raf.Select(r => r.Fiyat));
    }

    [Fact]
    public void Gece_okunan_fiyat_Turkiye_saatine_gore_ertesi_gundur()
    {
        // 26 Aralık 22:00 UTC = 27 Aralık 01:00: ikisi de aynı gün, düşüğü geçerli.
        var (gun, raf) = HaftaninAviServisi.Raf([new(100m, Bugun.AddHours(-11)), new(90m, Bugun)]);
        Assert.Equal(1, gun);
        Assert.Equal([90m], raf.Select(r => r.Fiyat));
    }

    [Fact]
    public void Gecmisi_kisa_urunde_cizgi_takip_edilen_gun_kadardir()
    {
        var (gun, raf) = HaftaninAviServisi.Raf([Nokta(19, 100m), Nokta(0, 90m)]);
        Assert.Equal(20, gun);
        Assert.Equal([new RafAdimi(0m, 100m), new RafAdimi(0.95m, 90m)], raf);
        Assert.Equal((0, 0), (HaftaninAviServisi.Raf([]).Gun, HaftaninAviServisi.Raf([]).Raf.Count));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("""{"gun":"2026-12-27","urunler":[""", null)] // yarım yazılmış
    [InlineData("""{"gun":"2026-12-27","afis":null,"urunler":[]}""", null)]
    [InlineData("""{"gun":"2026-12-27","afis":"https://x/1-afis.jpg","urunler":[{"id":692,"ad":"Torq Creatorq","fiyat":374.5,"gorsel":"https://x/692.webp"}]}""", 692)]
    public async Task Bot_listesi_okunur_bozuksa_sayfa_bos_kalir(string? icerik, int? beklenen)
    {
        var dizin = Directory.CreateTempSubdirectory("hafta");
        try
        {
            Directory.CreateDirectory(Path.Combine(dizin.FullName, "afis"));
            if (icerik is not null)
                await File.WriteAllTextAsync(Path.Combine(dizin.FullName, HaftaninAviServisi.DosyaYolu), icerik);
            var servis = new HaftaninAviServisi(null!, null!, new ProductImageOptions { Dizin = dizin.FullName }, NullLogger<HaftaninAviServisi>.Instance);

            var kayit = await servis.KaydiOkuAsync(CancellationToken.None);

            Assert.Equal(beklenen, kayit?.Urunler![0].Id);
            if (kayit is not null)
                Assert.Equal((new DateOnly(2026, 12, 27), 374.5m), (kayit.Gun, kayit.Urunler![0].Fiyat));
        }
        finally
        {
            dizin.Delete(recursive: true);
        }
    }
}
