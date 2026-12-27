using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Tests;

// "Alma zamanı" işaretinin kuralı. İşaret bir öğüt; testlerin çoğu öğüdün yanlış olacağı durumda ÇIKMADIĞINI sınıyor.
public class AlmaZamaniTests
{
    private static readonly DateTimeOffset Simdi = new(2026, 12, 27, 3, 0, 0, TimeSpan.Zero);

    private static bool Isaret(
        decimal fiyat = 900m, decimal? olagan = 1000m, decimal? dip = 900m, int? takipGunu = 100, bool? stokta = true) =>
        AlmaZamani.Gecerli(fiyat, olagan, dip, takipGunu is { } gun ? Simdi.AddDays(-gun) : null, stokta, Simdi);

    [Fact]
    public void Gercek_indirimde_ve_altmis_gunun_dibindeki_urun_isaretleniyor() => Assert.True(Isaret());

    [Fact]
    public void Yuzde_yediden_az_indirim_yetmiyor()
    {
        Assert.False(Isaret(fiyat: 931m, dip: 931m));
        Assert.True(Isaret(fiyat: 930m, dip: 930m));
    }

    [Fact]
    public void Son_altmis_gunde_daha_ucuza_satilmis_urun_isaretlenmiyor() => Assert.False(Isaret(dip: 899m));

    [Fact]
    public void Altmis_gunden_kisa_gecmiste_isaret_yok_tam_altmis_gunde_var()
    {
        Assert.False(Isaret(takipGunu: AlmaZamani.PencereGun - 1));
        Assert.True(Isaret(takipGunu: AlmaZamani.PencereGun));
    }

    // Üç durumlu stok: null "bu kaynak stok bilgisi vermiyor" demek, tükendi değil.
    [Fact]
    public void Tukenmis_urun_isaretlenmiyor_stogu_bilinmeyen_isaretleniyor()
    {
        Assert.False(Isaret(stokta: false));
        Assert.True(Isaret(stokta: null));
    }

    // Özet henüz hesaplanmamışsa (göçten sonraki ilk tarama öncesi) alanlar boş: işaret yok, hata yok.
    [Fact]
    public void Ozet_alanlari_bossa_isaret_yok()
    {
        Assert.False(Isaret(olagan: null));
        Assert.False(Isaret(dip: null));
        Assert.False(Isaret(takipGunu: null));
    }

    // Fiyatı girilmemiş ürün 0 TL geliyor; "dipte" görünürdü.
    [Fact]
    public void Fiyati_girilmemis_urun_isaretlenmiyor() => Assert.False(Isaret(fiyat: 0m, dip: 0m));

    // Ürün sayfasında güncel fiyat canlı, özet bir tarama geride olabilir: yeni zam işareti hemen kaldırmalı.
    [Fact]
    public void Canli_fiyat_ozetten_farkliysa_canli_fiyat_belirliyor()
    {
        Assert.False(Isaret(fiyat: 910m, dip: 900m));
        Assert.True(Isaret(fiyat: 880m, dip: 900m));
    }
}
