using IndirimTakip.Infrastructure.Deals;

namespace IndirimTakip.Infrastructure.Tests;

// Servis ve gram fiyatı tablolarının bellekteki kısmı. Örneklerin hepsi canlı katalogdan (25 Aralık 2026): elenenler
// kategorinin tamamı sıralanınca listenin başına çıkan yanlış satırlar.
public class BirimFiyatSiralamasiTests
{
    private static int _sonId;

    private static DegerAdayi Aday(
        string ad, decimal fiyat, string? boy = null, decimal? porsiyon = null, int? servis = null, decimal? protein = null,
        string marka = "Marka", string? kategori = "protein-tozu", bool? stok = true) =>
        new(++_sonId, marka, ad, kategori, boy, porsiyon, servis, protein, fiyat, stok);

    private static List<string> Adlar(params DegerAdayi[] adaylar) =>
        DealsQueryService.ServisFiyatinaGoreSirala(adaylar).Select(a => a.Ad).ToList();

    [Fact]
    public void Kategorinin_tamami_servis_fiyatina_gore_diziliyor()
    {
        Assert.Equal(
            ["Whey + Amino Protein Tozu 3750 gram 125 Servis", "Hardline Vmax Protein 2000 Gr", "PROTEIN COFFEE"],
            Adlar(
                Aday("PROTEIN COFFEE", 1399m, porsiyon: 25m, servis: 16),
                Aday("Hardline Vmax Protein 2000 Gr", 2770m, "2000 Gr", 28m),
                Aday("Whey + Amino Protein Tozu 3750 gram 125 Servis", 3349m, "3750 Gr", 30m, 125),
                Aday("Protein tozu, porsiyonu bilinmiyor", 10m, "900 Gr"),
                Aday("CLEAN POWDERS PROTEIN SPREAD 350 GR", 475m, "350 Gr", 20m),
                Aday("GOLD %100 Whey Protein Tozu 1000 g + BCAA 500 g", 100m, "1000 Gr", 25m),
                Aday("NUTREVER PROTEİN PACK(60 GR) - 1 ADET", 23m, "60 Gr", 60m)));
    }

    [Theory]
    // Paket ve porsiyon 30 servis diyor, beyan 60: hangisinin yanlış olduğu bilinmiyor.
    [InlineData("990 Gr", 33.0, 60, 24.1, null)]
    [InlineData("990 Gr", 33.0, 30, 24.1, 30.0)]
    // Porsiyon proteinin kendisi: "bir servisinde 24 gram protein" porsiyon sanılmış.
    [InlineData("900 Gr", 24.0, null, 24.0, null)]
    [InlineData("420 Gr", 24.0, 14, 24.0, 14.0)]
    [InlineData("900 Gr", 30.0, null, 24.0, 30.0)]
    [InlineData(null, 25.0, 64, 20.0, 64.0)]
    // Birim hatası.
    [InlineData("3000 Kg", 30.0, null, null, null)]
    public void Servis_sayisi_celisen_veriden_hesaplanmiyor(string? boy, double porsiyon, int? servis, double? protein, double? beklenen)
    {
        Assert.Equal((decimal?)beklenen, DealsQueryService.PaketServisi(Aday("Whey", 1000m, boy, (decimal)porsiyon, servis, (decimal?)protein)));
    }

    // Amino asitte porsiyonun tamamı protein sayılıyor.
    [Fact]
    public void Amino_asitte_porsiyon_kadar_protein_olabilir()
    {
        Assert.Equal(60m, DealsQueryService.PaketServisi(Aday("Glutamine 300 Gr", 500m, "300 Gr", 5m, protein: 5m, kategori: "amino-asitler")));
    }

    [Fact]
    public void Ayni_urunun_aromalari_tek_satir_ve_stokta_olani()
    {
        Assert.Equal(
            ["Whey Vanilya 900 Gr", "Whey 420 Gr"],
            Adlar(
                Aday("Whey 420 Gr", 750m, "420 Gr", 30m),
                Aday("Whey Çilek 900 Gr", 1299m, "900 Gr", 30m, stok: false),
                Aday("Whey Vanilya 900 Gr", 1299m, "900 Gr", 30m),
                Aday("Whey Muz 900 Gr", 1299m, "900 Gr", 30m)));
    }

    [Theory]
    [InlineData("1 Kg", null, null, 1000.0)]
    [InlineData("505 Gr", 5.0, 100, 505.0)]
    // ProteinOcean paket ağırlığını vermiyor, porsiyonla servis sayısını veriyor.
    [InlineData(null, 5.0, 60, 300.0)]
    [InlineData("120 Kapsül", null, 60, null)]
    public void Paket_agirligi_boydan_yoksa_porsiyondan(string? boy, double? porsiyon, int? servis, double? beklenen)
    {
        Assert.Equal((decimal?)beklenen, DealsQueryService.PaketGrami(Aday("Kreatin", 500m, boy, (decimal?)porsiyon, servis, kategori: "kreatin")));
    }
}
