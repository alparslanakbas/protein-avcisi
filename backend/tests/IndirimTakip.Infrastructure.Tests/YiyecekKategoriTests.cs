using IndirimTakip.Infrastructure.Scraping;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Pankek, granola, cips, makarna, çorba gibi yiyecekler adlarındaki "protein" yüzünden protein tozu sayılıyor ya da
/// hiçbir kategoride görünmüyordu (26 Aralık 2026). Adlar canlı katalogdan.
/// </summary>
public class YiyecekKategoriTests
{
    private const string Atistirmalik = "saglikli-atistirmaliklar";

    [Theory]
    // Kuraldan önce protein tozundaydı.
    [InlineData("Bite&More Proteinli Pankek Speculoos 50gr x 12 Adet", "Bite & More")]
    [InlineData("BİTE MORE PROTEİN PANCAKE (50 GR) - 12 ADET", "Bite & More")]
    [InlineData("Bite & More Protein Waffle Proteinli Gofret 55 Gr × 12 Adet", "Bite & More")]
    [InlineData("CLEAN POWDERS PROTEİN CHİPS 50 GR", "Clean Powders")]
    [InlineData("CLEAN POWDERS PROTEİNLİ MAKARNA", "Clean Powders")]
    [InlineData("Clean Powders Yüksek Proteinli Tortilla Lavaşı 6'lı 420 Gr", "Clean Powders")]
    [InlineData("Clean Powders Protein Pancake Mix Powder 500 Gr", "Clean Powders")]
    [InlineData("Prime Nutrition Smooth Peanut Protein Spread 350 gram", "Prime Nutrition")]
    [InlineData("Balkabaklı Protein Çorba", "Renovafood")]
    [InlineData("PROTEİNLİ ÇABUK ÇORBASI 540 GR", "Mealjoy")]
    [InlineData("Yüksek Proteinli Hızlı Kek Karışımı", "Renovafood")]
    [InlineData("Protein Pudding Muz 450 g", "Torq Nutrition")]
    [InlineData("QNT LIIFE PROTEIN WAFER 35 GR 1 ADET", "QNT")]
    [InlineData("Swiss %60 Protein Ice Cream (Proteinli Dondurma)", "Swiss Nutrition")]
    [InlineData("MEAL JOY PROTEINLI ÇIKOLATA 40GR X 12 ADET", "Mealjoy")]
    [InlineData("Protein Layer Karamel & Yerfıstığı / 18 x 50 Gr.", "Multipower")]
    [InlineData("MULTIPOWER PROTEIN DELIGHT 35 GR 18 ADET", "Multipower")]
    [InlineData("MR. SNACK TAHİN PROTEİN CRUNCHY 50 GR X 12 ADET", "MR. FİT")]
    // Hiçbir kategoride değildi.
    [InlineData("Granola - Fındık & Kakao (200 g)", "Fellas")]
    [InlineData("Glutensiz Müsli - Kırmızı Meyveli (270 g)", "Fellas")]
    [InlineData("Nohut Cipsi - Paprika (50 g) x 3 Adet", "Fellas")]
    [InlineData("Kakaolu Fındık Kreması (315 g) x 2 Adet", "Fellas")]
    [InlineData("Karabuğday Patlağı", "MLA Protein")]
    [InlineData("bahs. Noodle Cup | x24 Körili & Kremalı", "Bahs")]
    // Aroma biçimden önce ya da ayrı yazılıyorsa ürün yine yiyecek.
    [InlineData("Çilek Aromalı Proteinli Pankek 750 Gr", null)]
    [InlineData("Protein Pudding Çilek Aromalı 500 Gr", null)]
    public void Yiyecek_protein_tozu_sayilmiyor(string ad, string? marka)
    {
        Assert.Equal(Atistirmalik, ProductAttributeParser.InferCategory(ad, marka));
    }

    [Theory]
    // Setin öbür parçası.
    [InlineData("Supplementler.com Whey Protein 2000 Gr + Protein Gofret 12 Adet Kombinasyonu", "protein-tozu")]
    [InlineData("Supplementler.com Gainer 3000 Gr + Clean Powders Granola Kombinasyonu", "kilo-hacim")]
    // Tozun aroması.
    [InlineData("Vegan Protein Waffle Aromalı 900 g", "protein-tozu")]
    [InlineData("Protein Tozu Chocolate Chips 1000 g", "protein-tozu")]
    [InlineData("Whey Protein Crunchy Peanut 900 g", "protein-tozu")]
    // Bayi "Proteinli Atıştırmalıklar" başlığını ada ekliyor.
    [InlineData("Bite&More Proteinli Soğuk Kahve Espresso 33gr x 10 Adet Proteinli Atıştırmalıklar", "protein-tozu")]
    [InlineData("Bahs Öğün Tozu 600gr Proteinli Atıştırmalıklar Bahs Diğer", "protein-tozu")]
    // Pirinç unu.
    [InlineData("Muscle Rice Pirinç Kreması Çikolata 1000 g", "kilo-hacim")]
    [InlineData("Kingsize Nutrition Rice Pudding 1500 Gr", "kilo-hacim")]
    [InlineData("Rice Cream (Prinç Kreması)", "kilo-hacim")]
    [InlineData("RİCE CREAM NEW YORK COOKİE 800 GRAM", "kilo-hacim")]
    [InlineData("Mustang Nutrition Rice Up Pirinç Kreması 750 Gr", "kilo-hacim")]
    [InlineData("HIQ Flav'n Rice 840g", "kilo-hacim")]
    [InlineData("Dr Pan Rice Cream - 10 Porsiyon Yulaf Ezmesi & Granola Dr Pan Diğer", "kilo-hacim")]
    [InlineData("Big Joy Sports Rice & Whey Proteinli Pirinç Kreması 1200 Gr Vanilya", "protein-tozu")]
    public void Toz_yiyecek_sayilmiyor(string ad, string? beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.InferCategory(ad));
    }

    [Theory]
    [InlineData("protein-tozu", "Bigjoy Proteinli Çorba Paketi", "BigJoy", Atistirmalik)]
    [InlineData("protein-tozu", "Clean Powders Protein Pudding 25 Gr 10 Saşe", "Clean Powders", Atistirmalik)]
    // Yiyecek değilse söz kaynağın, o da susuyorsa adın.
    [InlineData("vitamin", "Hardline Whey 3 Matrix 2300 Gr", "Hardline", "vitamin")]
    [InlineData(null, "Hardline Whey 3 Matrix 2300 Gr", "Hardline", "protein-tozu")]
    public void Yiyecek_bicimi_kaynagin_kategorisinden_once(string? kaynaktaki, string ad, string marka, string beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.KategoriSec(kaynaktaki, ad, marka));
    }
}
