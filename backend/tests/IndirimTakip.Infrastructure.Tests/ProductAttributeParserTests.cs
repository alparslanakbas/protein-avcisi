using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Scraping;

namespace IndirimTakip.Infrastructure.Tests;

public class ProductAttributeParserTests
{
    // Regresyon testi: tr-TR kültürüyle küçük harfe çevirme, büyük "I"yi
    // noktasız "ı" yapıp İngilizce anahtar kelimelerle eşleşmeyi
    // engelliyordu (bkz. CLAUDE.md, 2026-08-14 "kreatin araması" bug'ı).
    [Theory]
    [InlineData("CREATINE", "kreatin")]
    [InlineData("CREATINE CHEWS", "kreatin")]
    [InlineData("HIQ Creatine 240g", "kreatin")]
    [InlineData("SSN ... Whey Protein Tozu", "protein-tozu")]
    [InlineData("HIQ Beta Alanine 300g", "amino-asitler")]
    [InlineData("HIQ B.M.F. Extreme Thermo Burner", "yag-yakici")]
    // Regresyon testi: l-carnitine-cla CategoryKeywords'te hiç yoktu, bu
    // yüzden HIQ/Hardline/ProteinOcean'ın L-Carnitine ürünleri yanlışlıkla
    // yag-yakici'nin anahtar kelime listesine (l-carnitine/karnitin/cla)
    // takılıp o kategoriye düşüyordu — kullanıcı canlıda kategori sayfasında
    // L-Carnitine'de sadece SSN görünce fark etti (SSN kendi slug'ını elle
    // veriyor, diğerleri InferCategory'ye bağımlı).
    [InlineData("HIQ L-Carnitine Tartare 120 Kapsül", "l-carnitine-cla")]
    [InlineData("Hardline L-Karnitin Matrix 3000 Mg", "l-carnitine-cla")]
    [InlineData("L-CARNITINE SHOT", "l-carnitine-cla")]
    // Regresyon testi: Türkçe büyük noktalı "İ" ToLowerInvariant ile hiç
    // küçülmüyordu ("VİTAMİNİ" -> "vİtamİnİ"), bu da tüm-büyük-harfli Türkçe
    // ürün isimlerinin "vitamin" gibi anahtar kelimelerle eşleşmesini
    // engelliyordu.
    [InlineData("C VİTAMİNİ EFERVESAN", "vitamin")]
    // Kapsamlı kategori taraması (2026-08-17): önceden hiçbir kategoriye
    // düşmeyen gerçek ürün örnekleri, canlı veriden bulundu.
    [InlineData("HIQ Gain Deluxe 3 kg", "kilo-hacim")]
    [InlineData("HIQ Maltodextrin 1500g Unflavored", "kilo-hacim")]
    [InlineData("GLYCINE", "amino-asitler")]
    [InlineData("Taurine 300 Gr", "amino-asitler")]
    [InlineData("BIOTIN", "vitamin")]
    [InlineData("HIQ Collagen Vitaplus 300g", "protein-tozu")]
    [InlineData("Hipro 908 Gr", "protein-tozu")]
    // Markalı/özel karışım isimleri kanıtsız girmiyor (isimden çıkarım değil
    // tahmin olurdu); GH-UP ve Smash Pro içeriklerine bakılınca eklendi
    // (26 Aralık 2026, bkz. UrunAdiKategoriTests).
    [InlineData("HIQ Gh-Up 120 Kapsül", "amino-asitler")]
    [InlineData("ULTRA FOCUS", null)]
    // İkinci tur (kullanıcı isteğiyle tüm 235 ürün tek tek incelendi):
    // markalı ama şeffaf isimler (bileşeni doğrudan taşıyanlar) eklendi.
    [InlineData("Hardline Creapure 120 Kapsül", "kreatin")]
    [InlineData("Hardline Glutapure 300 Gr", "amino-asitler")]
    [InlineData("HIQ High Pro+ 900gr", "protein-tozu")]
    [InlineData("ALCAR", "l-carnitine-cla")]
    [InlineData("Hardline Carnıfıt 500 Ml", "l-carnitine-cla")]
    [InlineData("CAFFEINE", "pre-workout")]
    [InlineData("TERMOJENİK PAKET", "yag-yakici")]
    [InlineData("HIQ Glucoflex 60 Kapsül", "vitamin")]
    [InlineData("HIQ Curcumin 30 Sıvı Kapsül", "vitamin")]
    [InlineData("SPIRULINA POWDER", "vitamin")]
    // Gliserol: canlıda 13 ürünün 7'si hiçbir kategoride değildi. Amino asit
    // DEĞİL — antrenman öncesi hiperhidrasyon/pump maddesi.
    [InlineData("Bigjoy Hydro Glycerol 140g", "pre-workout")]
    [InlineData("GLISEROL", "pre-workout")]
    [InlineData("Pure Waves Gliserol - 200 g", "pre-workout")]
    [InlineData("SWISS GLYCEROL %90 HYDROXYPUMP", "pre-workout")]
    // Sıra koruması: adında hem amino asit hem gliserol geçen bir ürün
    // amino-asitler'de kalmalı, çünkü o kategori listede önce geliyor.
    [InlineData("BCAA + Glycerol Blend", "amino-asitler")]
    [InlineData("Bilinmeyen bir ürün adı", null)]
    public void InferCategory_dogru_kategoriyi_donuyor(string productName, string? expectedCategory)
    {
        var result = ProductAttributeParser.InferCategory(productName);

        Assert.Equal(expectedCategory, result);
    }

    [Fact]
    public void InferCategory_ilk_eslesen_kategoriyi_donuyor()
    {
        // "protein" hem protein-tozu hem (dolaylı olarak) başka kategorilerde
        // geçebilir — CategoryKeywords sırasına göre İLK eşleşen kazanmalı.
        var result = ProductAttributeParser.InferCategory("Whey Protein Creatine Kombinasyonu");

        Assert.Equal("protein-tozu", result);
    }

    [Theory]
    [InlineData("SSN Whey 2100 Gr Protein Tozu", "2100 Gr")]
    [InlineData("HIQ Creatine 240g", "240 Gr")]
    [InlineData("Ürün 1,5 Kg Paket", "1.5 Kg")]
    [InlineData("Prime Nutrition Creatine 420 gram Green Apple", "420 Gr")]
    [InlineData("Boyut bilgisi olmayan ürün", null)]
    public void ExtractSize_dogru_boyutu_cikariyor(string productName, string? expectedSize)
    {
        var result = ProductAttributeParser.ExtractSize(productName);

        Assert.Equal(expectedSize, result);
    }

    [Theory]
    [InlineData("SSN Whey 2100 Gr (Çikolata) Protein Tozu", "Çikolata")]
    [InlineData("Ürün (60 Ml *18 Adet)", null)] // boyut bilgisi taşıyan parantez aroma sayılmamalı
    [InlineData("Aroma parantezi olmayan ürün", null)]
    public void ExtractFlavor_boyut_parantezini_aroma_sanmiyor(string productName, string? expectedFlavor)
    {
        var result = ProductAttributeParser.ExtractFlavor(productName);

        Assert.Equal(expectedFlavor, result);
    }

    // Aşağıdaki vakaların TAMAMI canlı veriden alındı. Alan kullanıcıya
    // "Aroma: ..." olarak gösteriliyor ve aramaya dahil, bu yüzden yanlış
    // değer boş değerden kötü.
    [Theory]
    // Tire biçimi — Yeşilmarka'nın mağaza API'si aromayı ismin sonuna koyuyor.
    [InlineData("BCAA 4:1:1 - Ananas", "Ananas")]
    [InlineData("Whey Protein Tozu - Anamur Muzu", "Anamur Muzu")]
    [InlineData("Whey Protein Tozu - Beyoğlu Çikolatası", "Beyoğlu Çikolatası")]
    // Ünsüz yumuşaması: "çileği" gövdesi "çilek" ile başlamıyor.
    [InlineData("Whey Protein Tozu - Ereğli Çileği", "Ereğli Çileği")]
    // Noktasız ı: "AROMASIZ" invariant küçültmede "aromasiz" oluyor.
    [InlineData("Whey Protein Tozu - Aromasız", "Aromasız")]
    [InlineData("Whey Protein Tozu - Kakao/Vanilya", "Kakao/Vanilya")]
    // Büyük noktalı İ invariant kültürde hiç küçülmüyor.
    [InlineData("Ürün (ÇİLEK)", "ÇİLEK")]
    // Markalar İngilizce yazım da kullanıyor.
    [InlineData("Ürün (Creme Caramel)", "Creme Caramel")]
    public void ExtractFlavor_gercek_aromalari_yakaliyor(string productName, string? expectedFlavor)
    {
        Assert.Equal(expectedFlavor, ProductAttributeParser.ExtractFlavor(productName));
    }

    [Theory]
    // Miktar/porsiyon bilgisi — canlıda Flavor alanına yazılmış hâlleri.
    [InlineData("Ürün (40 Servis)")]
    [InlineData("Ürün (15 x 4 Doypacks)")]
    [InlineData("Ürün (30 Saşe)")]
    [InlineData("Ürün (1000 IU / 11,25 mcg)")]
    [InlineData("Torq Ürün - 60 Servis")]
    [InlineData("Ürün - 12 Adet")]
    // Etken madde, aroma değil.
    [InlineData("Ürün (Arginine)")]
    [InlineData("Ürün (Collagen)")]
    [InlineData("Ürün (Maca)")]
    // Paket içeriği.
    [InlineData("Ürün (EAA + HellFire Pre-Workout + Citrulline)")]
    // Marka adı işareti.
    [InlineData("Ürün (Creapure®)")]
    // Aroma olmayan tire son eki.
    [InlineData("Glutamine - Bitkisel Bazlı")]
    [InlineData("Ürün - LARGE")]
    public void ExtractFlavor_aroma_olmayanlari_reddediyor(string productName)
    {
        Assert.Null(ProductAttributeParser.ExtractFlavor(productName));
    }

    [Fact]
    public void GetSearchSynonyms_kreatin_aramasi_creatine_i_de_iceriyor()
    {
        var synonyms = ProductAttributeParser.GetSearchSynonyms("kreatin");

        Assert.Contains("creatine", synonyms);
        Assert.Contains("kreatin", synonyms);
    }

    // "kreatin monohidrat" yazan 44 ürün görüyordu, "monohydrate" yazan 89 (27 Aralık 2026).
    [Theory]
    [InlineData("Monohidrat", "monohydrate")]
    [InlineData("izolat", "isolate")]
    [InlineData("argine", "arginine")]
    [InlineData("Elektrolit", "electrolyte")]
    [InlineData("C vitamini", "vitamin c")]
    [InlineData("Vitamin D3", "d3")]
    [InlineData("Balık yağı", "omega 3")]
    [InlineData("Peynir altı suyu proteini", "whey")]
    [InlineData("AROMASIZ", "unflavored")]
    [InlineData("Yer fıstığı ezmesi", "peanut butter")]
    public void GetSearchSynonyms_Turkce_yazilani_urun_adindaki_yazimla_buluyor(string yazilan, string addaki)
    {
        Assert.Contains(addaki, ProductAttributeParser.GetSearchSynonyms(DealsQueryService.NormalizeSearchText(yazilan)));
    }

    [Fact]
    public void GetSearchSynonyms_eslesmeyen_terim_icin_bos_donuyor()
    {
        var synonyms = ProductAttributeParser.GetSearchSynonyms("alakasız-terim-xyz");

        Assert.Empty(synonyms);
    }

    // Porsiyon büyüklüğü, markaların açıklama metninde serbest formda geçiyor —
    // aşağıdaki kalıpların hepsi canlı veriden alınmış gerçek yazım biçimleri.
    [Theory]
    [InlineData("Porsiyon Büyüklüğü: 30 gr olarak tüketilmesi önerilir.", 30)]
    [InlineData("Her porsiyonunda (30 g) 22,1 g protein içerir.", 30)]
    // Hardline'ın kreatin açıklamasından birebir: parantez içindeki gerçek
    // gramaj (5g) alınmalı, cümlenin başındaki "1 porsiyon"daki 1 değil.
    [InlineData("1 porsiyon (1 ölçek, 5g), bir bardak su ile karıştırılır.", 5)]
    [InlineData("Günde 1 ölçek (25 g) tüketilebilir.", 25)]
    [InlineData("Porsiyon büyüklüğü 12,5 gram", 12.5)]
    // Besin miktarı atlanıp aynı metindeki GERÇEK porsiyon ifadesi bulunmalı.
    [InlineData("Her porsiyonda 22 g protein içerir. 1 porsiyon (60 g) ürünü su ile karıştırınız.", 60)]
    public void ExtractServingSizeGrams_gercek_aciklama_kaliplarini_cozuyor(string description, double expected)
    {
        var result = ProductAttributeParser.ExtractServingSizeGrams(description);

        Assert.Equal((decimal)expected, result);
    }

    // BESİN MİKTARI PORSİYON DEĞİL. Bu durum eskiden testte "23" bekliyordu,
    // yani hata beklenen davranış olarak korunuyordu. Cümleler canlı
    // açıklamalardan birebir (Nois ProMeal, Nois V-rex, BigJoy BIGMASS,
    // BigJoy Beef & Whey, Hardline Progainer, SSN Whey Refuel, HIQ Creatine).
    [Theory]
    [InlineData("Servis başına 23 g protein sağlar.")]
    [InlineData("Her porsiyonda 22 g protein ve 213,5 kcal içeren formülü sayesinde")]
    [InlineData("Her serviste 24,9 g protein sunarak kas gelişimini destekler.")]
    [InlineData("Her servisinde 76,4 gram karbonhidrat bulunur.")]
    [InlineData("Her serviste 24 gram yüksek protein sağlar.")]
    [InlineData("NOIS WHEY protein bir servisinde 24 gram bio yararlılığı yüksek formda protein içerir")]
    [InlineData("Her porsiyonda 154 g karbonhidrat ve 38 g protein.")]
    [InlineData("Her servisinde 21g protein içerir.")]
    [InlineData("Her porsiyonda 5 g kreatin monohidrat bulunur.")]
    // Paketin tamamı: servis sayısının yanındaki ağırlık.
    [InlineData("84 Servislik Ekonomik Boy: 255 g kreatin")]
    [InlineData("15 servis\n\n420 g ambalaj")]
    [InlineData("Pratik Ambalajda 8 Servis 240 gr")]
    public void ExtractServingSizeGrams_besin_miktarini_porsiyon_sanmiyor(string description)
    {
        Assert.Null(ProductAttributeParser.ExtractServingSizeGrams(description));
    }

    [Theory]
    [InlineData("Porsiyon büyüklüğü 30 g olarak ayarlanmıştır.", 30)]
    // Tek porsiyonu ölçeğiyle söyleyen cümle, "günde 2 porsiyon (80g)" ve "her ölçek 12,5 g" cümlelerinden önce geliyor.
    [InlineData("1 porsiyon [1 ölçek, (75 cc=40g)], bir bardak su ile. Günde 2 porsiyon (80g) alınır.", 40)]
    [InlineData("1 porsiyon [1 ölçek (75 cc = 30 g)], 150 ml su ile. Günde 1-2 porsiyon (30g-60g) alınır.", 30)]
    [InlineData("Her ölçek 12,5 g'dır. 1 servis (4 ölçek, 100g) 400 ml su ile karıştırılır.", 100)]
    [InlineData("1 porsiyon (1 paket, 36g) bir bardak su ile karıştırılır.", 36)]
    public void ExtractServingSizeGrams_basit_porsiyon_ifadesi(string description, double expected)
    {
        var result = ProductAttributeParser.ExtractServingSizeGrams(description);

        Assert.Equal((decimal)expected, result);
    }

    // Makul aralığın (1-500 g) dışındaki eşleşmeler, metinde porsiyonla
    // ilgisiz bir yerden yakalanmış demektir — canlı veride bir sos ürününde
    // 0,22 g gibi bir değer bu şekilde çıkmıştı.
    [Theory]
    [InlineData("Porsiyon başına 0,22 g tuz içerir.")]
    [InlineData("Toplam porsiyon miktarı 900 g paket içindir.")]
    public void ExtractServingSizeGrams_makul_olmayan_degerleri_eliyor(string description)
    {
        var result = ProductAttributeParser.ExtractServingSizeGrams(description);

        Assert.Null(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bu üründe porsiyon bilgisi hiç geçmiyor.")]
    public void ExtractServingSizeGrams_bulamayinca_null_donuyor(string? description)
    {
        var result = ProductAttributeParser.ExtractServingSizeGrams(description);

        Assert.Null(result);
    }

    // Bayi kaynakları ürün adına markayı da yazıyor. Marka adı bir kategori
    // anahtar kelimesi içerdiğinde ("Protein-ocean") tüm ürünleri yanlış
    // kategoriye düşürüyordu — canlıda ProteinOcean'ın kreatini, omega'sı ve
    // vitamini "protein tozu" olarak kaydedilmişti.
    [Theory]
    [InlineData("Proteinocean Creatine 300gr Kreatin Monohidrat", "Proteinocean", "kreatin")]
    [InlineData("Proteinocean Omega 3 45 Kapsül Balık Yağı", "Proteinocean", "vitamin")]
    [InlineData("Proteinocean Vitamin D3 60 Kapsül", "Proteinocean", "vitamin")]
    // Bitişik marka ayrı, küçük harfli marka büyük ve noktalı İ ile yazılabiliyor.
    [InlineData("Protein Ocean Creatine Monohydrate 300 g", "ProteinOcean", "kreatin")]
    [InlineData("PROTEİNOCEAN GLUTAMINE 300 GR", "ProteinOcean", "amino-asitler")]
    [InlineData("VİTARGO CARBOLOADER 700 GR", "Vitargo", "kilo-hacim")]
    public void InferCategory_marka_adini_kategori_sanmiyor(string productName, string brandName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.InferCategory(productName, brandName));
    }

    [Theory]
    // Marka çıkarılınca gerçek protein tozları YİNE protein tozu kalmalı.
    [InlineData("Proteinocean Whey Protein Tozu 1000gr", "Proteinocean", "protein-tozu")]
    [InlineData("PROTEİNOCEAN HİGH+ PROTEİN 400 GR", "ProteinOcean", "protein-tozu")]
    [InlineData("BigJoy Big Whey Classic 2288gr", "BigJoy", "protein-tozu")]
    // Marka bilinmiyorsa eski davranış korunuyor.
    [InlineData("Whey Protein Tozu 1000gr", null, "protein-tozu")]
    public void InferCategory_marka_cikarilinca_dogru_kategoriyi_koruyor(string productName, string? brandName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.InferCategory(productName, brandName));
    }

    // REGRESYON: ürünün BİÇİMİ içeriğinden önce gelir. Anahtar kelime listesi
    // sırayla taranıyor ve "protein-tozu" en başta olduğu için, adında
    // "protein" geçen barlar toz kategorisine düşüyordu. Canlı veride
    // ölçüldü: 11 markada 49 bar yanlış kategorideydi.
    [Theory]
    [InlineData("Multipower %50 Protein Bar 50gr 20 Adet")]
    [InlineData("HIQ High Pro Protein Bar 12*55g")]
    [InlineData("Grenade High Protein Bar 12 Adet")]
    [InlineData("FİTNUT GO PROTEIN BAR FISTIK&ÇİKOLATA 40G")]
    [InlineData("Protein Bar Fındık 50 Gr")]
    // Pre-workout barı da bardır — o da atıştırmalık.
    [InlineData("Pre-Workout Bar Fındık 50 Gr")]
    public void InferCategory_protein_barlarini_toz_sanmiyor(string productName)
    {
        Assert.Equal("saglikli-atistirmaliklar", ProductAttributeParser.InferCategory(productName));
    }

    // REGRESYON (3 Ekim): fıstık ezmesi de bir biçim. Adlar canlı katalogdan;
    // ilk üçü protein tozu, sonraki ikisi kategorisizdi.
    [Theory]
    [InlineData("Mealjoy Proteinli Fıstık Ezmesi Kakaolu 320g")]
    [InlineData("Mealjoy Proteinli Fıstık Ezmesi Aromasız 320g")]
    [InlineData("MEAL JOY PROTEİNLİ FISTIK EZMESİ 320 GR BİSKÜVİLİ")]
    [InlineData("PROTEİN FISTIK EZMESİ (VANİLYA)")]
    [InlineData("FISTIK EZMESİ")]
    [InlineData("KAKAOLU FISTIK EZMESİ")]
    [InlineData("Gigi's Yüksek Proteinli Kakaolu Yer Fıstığı Ezmesi 200 g")]
    public void InferCategory_fistik_ezmesini_toz_sanmiyor(string productName)
    {
        Assert.Equal("saglikli-atistirmaliklar", ProductAttributeParser.InferCategory(productName));
    }

    [Theory]
    // İngilizce "Peanut Butter" tozlarda aroma adı; canlıdaki tek örnek bu.
    [InlineData("SWISS WHEY GOLD DELUXE PROTEİN WPC80 - Peanut Butter Cookie", "protein-tozu")]
    // "ezmesi aromalı" ya da whey: tozun aroması, ezme değil.
    [InlineData("Protein Tozu Fıstık Ezmesi Aromalı 1000 gr", "protein-tozu")]
    [InlineData("Whey Protein Fıstık Ezmesi 2000 gr", "protein-tozu")]
    public void InferCategory_fistik_ezmesi_aromali_tozu_tasimiyor(string productName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.InferCategory(productName));
    }

    [Theory]
    // Gerçek protein TOZLARI etkilenmemeli.
    [InlineData("HIQ Whey Protein Tozu 2000 Gr", "protein-tozu")]
    [InlineData("Hardline Whey 3 Matrix 2300 Gr", "protein-tozu")]
    // "bar" bir başka kelimenin İÇİNDE geçiyorsa bar değildir.
    [InlineData("Seedn Grains Barbekü Baharatı 80gr", null)]
    public void InferCategory_bar_kurali_yanlis_pozitif_uretmiyor(string productName, string? expected)
    {
        Assert.Equal(expected, ProductAttributeParser.InferCategory(productName));
    }

    // REGRESYON: "mg" paket birimi değil, etken madde DOZU. İlk eşleşmeyi
    // almak paket boyutunu doza çeviriyordu — canlıda 37 üründe böyleydi.
    [Theory]
    [InlineData("Herbina Magnezyum Sitrat 500 mg 120 Tablet", "120 Tablet")]
    [InlineData("Alpha Lipoic Acid - Alfa Lipoik Asit 200 mg 60 Kapsül", "60 Kapsül")]
    [InlineData("Amino Complex 8300 mg 300 gr Amino Asit Karışımı", "300 Gr")]
    [InlineData("L-Karnitin 2000 mg 1000 ml Yeşil Elma Aromalı", "1000 Ml")]
    [InlineData("Vitamin C Powder 1000 MG  200 Gr - 200 Servis", "200 Gr")]
    public void ExtractSize_dozu_paket_boyutu_sanmiyor(string productName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.ExtractSize(productName));
    }

    [Fact]
    public void ExtractSize_baska_birim_yoksa_mg_gosterilir()
    {
        // Elde olan tek ölçü mg ise boş bırakmaktansa o gösteriliyor.
        Assert.Equal("2900 Mg", ProductAttributeParser.ExtractSize("SWISS GH MATRIX 2900MG"));
    }

    // 25 Aralık 2026: kutunun boyu tek saşenin ağırlığıydı; 78 saşelik whey "30 Gr" görünüyordu.
    [Theory]
    [InlineData("HARDLİNE CREATİNE MİKRONİZE SAŞE 24X5 GR AROMASIZ", "120 Gr")]
    [InlineData("PRİME NUTRİTİON WHEY PROTEİN 33 GR X 66 SAŞE", "2178 Gr")]
    [InlineData("HARDLİNE WHEY 3 MATRİX 30 GR - 78 PAKET", "2340 Gr")]
    [InlineData("WHEY 3MATRIX Sachet 78 adet*30gr.=2.340gr", "2340 Gr")]
    [InlineData("Hardline Whey 3 Matrix 30 Gr 15 Saşe", "450 Gr")]
    [InlineData("Fa Nutrition Ice Pump Antrenman Öncesi 16,5 Gr × 10 Saşe Icy Citrus & Peach", "165 Gr")]
    [InlineData("Yüksek Protein Bar - Yer Fıstıklı ve Kakaolu (45 g) x 12 Adet", "540 Gr")]
    [InlineData("Buster Preworkout L-Arjinin & Beta- Alanin Saşe 22.4 gram Orman Meyveleri Aroması 15 ADET", "336 Gr")]
    // Ağırlık zaten kutunun tamamı.
    [InlineData("SSN Sports Style Nutrition Command Quadro Whey 1760 Gr 80 Şase Çikolata", "1760 Gr")]
    [InlineData("PRİME NUTRİTİON CREATİNE 144 GR (6 GR) - 24 ADET", "144 Gr")]
    // Tek saşe: kutunun ağırlığı da yazsa satılan bir saşe.
    [InlineData("BİTE MORE PROTEİN İCED COFFEE (33 GR) - 1 ADET", "33 Gr")]
    [InlineData("PRİME NUTRİTİON BCAA 2:1:1 240 GR (10 GR) - 1 ADET", "10 Gr")]
    // Çarpı işareti varsa parça adı şart değil.
    [InlineData("BİG JOY EASY PROTEIN  34g X 12 ANANAS", "408 Gr")]
    [InlineData("Dominicana Crunchie 4'lü Stok Paketi (115g x 4)", "460 Gr")]
    [InlineData("Muzlu Protein Bar 16lı Kutu x 50 gram", "800 Gr")]
    [InlineData("Whey Protein Tozu 540 gr 18 Servis x 3 Adet", "1620 Gr")]
    [InlineData("SSN Creatine 300g Kombo Paket ( 5 x  SSN Creatine300g Aromasız )", "1500 Gr")]
    [InlineData("Kingsize Nutrition BCAA + Glutamine Powder 12 GR 20 Şas...", "240 Gr")]
    // "3'lü": ağırlık bir paketin.
    [InlineData("Protein Granola - Kırmızı Meyveler (270 g) - 3'lü Paket", "810 Gr")]
    [InlineData("Protein Granola (270 g) 3'lü Mix Paket - Hindistan Cevizi + Kırmızı Meyveler + Karışık Kuruyemişli", "810 Gr")]
    [InlineData("Clean Powders Protein Makarna 240 Gr 2'li Set", "480 Gr")]
    [InlineData("RICE CAKE PİRİNÇ PATLAĞI 135 GR 12'li Paket", "1620 Gr")]
    [InlineData("WMEAL Öğün Tozu 900 gr 15 Öğün 2 li", "1800 Gr")]
    [InlineData("Clean Powders Yüksek Proteinli Tortilla Lavaşı 6'lı 420 Gr", "420 Gr")]
    // Üç adede kadar "Adet" alım sayısı, üstü kutudaki parça.
    [InlineData("Clean Powders Protein Granola 300 Gr 3 Adet", "900 Gr")]
    [InlineData("Animal Joy Karabuğday Mısır Patlağı 85 Gr 9 Adet", "85 Gr")]
    // Adet önce yazılmış.
    [InlineData("Hardline Whey 3Matrix Tek Kullanımlık - 26 Adet - 780gr", "780 Gr")]
    [InlineData("Universal Animal Creatine 7 Saşe 35 Gr", "35 Gr")]
    [InlineData("Ozef Pharma Auxilium 30 Saşe 5 Gr Limon", "30 Saşe")]
    [InlineData("1 Adet GOLD %100 Whey Protein Tozu Çikolata 35 Gr Saşe", "35 Gr")]
    [InlineData("Matcha Collagen | 2 g Saf Matcha Çayı & 10 g Çift Hidrolize Kolajen | Doğal Çilek Aromalı | 30 Saşe", "30 Saşe")]
    [InlineData("Nature's Supreme Collagen Peptides 30 Saşe Aromasız", "30 Saşe")]
    public void ExtractSize_kutudaki_saseleri_topluyor(string productName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.ExtractSize(productName));
    }

    // 2.100 g'lık dört poşet "24 Gr" görünüyordu: 24 g bir servisteki protein. Barın adındaki ise kendi ağırlığı.
    [Theory]
    [InlineData("Whey Protein Tozu-24 g Protein x 60 Servis-Kurabiye Aromalı (525 g) x 4", "2100 Gr")]
    [InlineData("Whey Protein Tozu-24 g Protein x 15 Servis-Çikolata Aromalı (525 g)", "525 Gr")]
    [InlineData("HIQ High Pro+ 30gr x 32 Servis Şase", "960 Gr")]
    [InlineData("Multipower %50 Protein Bar 50gr 20 Adet", "1000 Gr")]
    public void ExtractSize_servisteki_proteini_paket_sanmiyor(string productName, string expected)
    {
        Assert.Equal(expected, ProductAttributeParser.ExtractSize(productName));
    }

    // Farklı ürünlerin seti: ilk ürünün ağırlığı yazılınca gainer seti "480 servis (6000 Gr ÷ 12,5 g)" görünüyordu.
    [Theory]
    [InlineData("Mass Gainer 6000 gr + BCAA 2:1:1 480 gr Paketi")]
    [InlineData("SSN Bulk Power Mass Gainer 5000G Çikolata + SSN Command 2100G")]
    [InlineData("SSN Sports Style Nutrition Hacim Kilo Kombinasyonu 1(Mass 3 Kg + Arginine Powder)")]
    [InlineData("Performans Kombinasyonu 2 (SSN Creatine 300gr + SSN Hellfire Preworkout 300gr)")]
    [InlineData("Supplementler.com Whey Protein 2000 Gr +L-Carnitine Shot 12 Adet Kombinasyonu")]
    [InlineData("900 GR WHEY+ 700 GR PİRİNÇ UNU PAKETİ")]
    [InlineData("ZMA L-Arginine Complex 90 Kapsül + L-Citrulline 100 G")]
    [InlineData("GOLD %100 Whey Protein Tozu 1000 g + Thermogenic L-Carnitine Shot 20 Adet")]
    [InlineData("Creatine (120 g) + Protein Tozu Çikolata Aromalı (525 g)-Güç Seti")]
    [InlineData("Creatine (120 g)+ HighPro+ Protein Bar 3'lü Seti")]
    [InlineData("Fellas Kakaolu Fındık Kreması (315 g) + Choco-Çikolata Kaplı Meyve Bar 6'lı Set (6 x 35g)")]
    [InlineData("Fellas Glutensiz Kahvaltı Seti – Kırmızı Meyveli Müsli (270 g) & Yulaf Ezmesi (300 g)")]
    [InlineData("Granola Seti – Protein Granola Kırmızı Meyveler (270 g) & Yaban Mersinli Granola (200 g)")]
    public void Farkli_urunlerin_setinin_boyu_yok(string productName)
    {
        Assert.True(ProductAttributeParser.FarkliUrunSeti(productName));
        Assert.Null(ProductAttributeParser.ExtractSize(productName));
    }

    // Artı işareti tek başına set demek değil: tek karışım, ürün adı, hediye ya da tek ürünün aromaları.
    [Theory]
    [InlineData("Bigjoy BIG2 Bcaa + Glutamine 600g", "600 Gr")]
    [InlineData("HIQ L-Arginine Hcl Zinc + Magnesium + B6 Vitamin 480g", "480 Gr")]
    [InlineData("BİG JOY BİG MASS +GH FACTORS GO 5000 GR - 50 PAKET", "5000 Gr")]
    [InlineData("Çikolata Kaplı HighPro+ Protein Bar (50 g) Deneme Paketi 3'lü", "150 Gr")]
    [InlineData("Protein Bar (32 g) Süper İkili Kutu - 24 Adet (Duble Kakaolu x 12 Adet + Fındıklı ve Kakaolu x 12 Adet)", "768 Gr")]
    [InlineData("Super Greens (x3 paket) + 1 Green Shaker HEDİYE", null)]
    [InlineData("Matcha Collagen | 2 g Saf Matcha Çayı & 10 g Çift Hidrolize Kolajen | Doğal Çilek Aromalı | 30 Saşe", "30 Saşe")]
    [InlineData("Gigi's 12'li Karışık Bandırmalık Dip Avantaj Paketi – 6 Muzlu + 6 Elmalı", null)]
    [InlineData("Nohut Cipsi 12'li Mix - Mevsim Yeşillikleri (50 g) x 4 + Paprika (50g) x 4 + Deniz Tuzlu (50g) x 4", "600 Gr")]
    [InlineData("Protein Bar Süper Karma Kutu - 24 Adet (Yüksek Protein Bar (45 g) x 12 + Protein Bar (32 g) x 12)", "924 Gr")]
    [InlineData("Whey Protein Tozu-24 g Protein x 60 Servis-Çikolata Aromalı (525 g) x 2 + Kurabiye Aromalı (525 g) x 2", "2100 Gr")]
    public void Tek_urun_set_sayilmiyor(string productName, string? expected)
    {
        Assert.False(ProductAttributeParser.FarkliUrunSeti(productName));
        Assert.Equal(expected, ProductAttributeParser.ExtractSize(productName));
    }

    [Theory]
    [InlineData("Mass Gainer Karbonhidrat Tozu 4000 gr 40 Servis Çikolata", 40)]
    [InlineData("Citrulline Malate 300 GR 200 SERVİS", 200)]
    [InlineData("Xpro Creatine Monohydrate 500 g, 100 Porsiyon Kreatin", 100)]
    [InlineData("Buster Preworkout 22.4 gram Tek Paket Servis", null)]
    [InlineData("Hardline Whey 3 Matrix 2300 Gr", null)]
    // Sayı bütün kutuların toplamı; kutu sayısı servisten sonra yazılmışsa çarpılıyor.
    [InlineData("Whey Protein Tozu-24 g Protein x 30 Servis-Kurabiye Aromalı (525 g) x 2", 30)]
    [InlineData("Whey Protein Tozu 540 gr 18 Servis x 3 Adet", 54)]
    [InlineData("WMEAL Öğün Tozu 900 gr 15 Öğün 2 li", 30)]
    [InlineData("Yüksek Öğün Tozu (24 öğün) | Çilek, Muz", 24)]
    // Artı işareti ürünün adında; ikincisinde iki ayrı ürünün sayısı.
    [InlineData("MASS HACK CARBOEFFECT+ 20 SERVİS", 20)]
    [InlineData("Xpro Large Temel Paketi | Whey Protein 2016 g + Kreatin 500 g | 63 + 100 Porsiyon", null)]
    public void ExtractServingCount_addaki_beyani_okuyor(string productName, int? expected)
    {
        Assert.Equal(expected, ProductAttributeParser.ExtractServingCount(productName));
    }

    // Canlıda paketin tamamı ya da protein miktarı porsiyon yazılmış ürünler (25 Aralık 2026) ve gerçek olanlar.
    [Theory]
    [InlineData(255d, 255d, null, "kreatin", false)]
    [InlineData(420d, 420d, 19d, "protein-tozu", false)]
    [InlineData(24d, 900d, 24d, "protein-tozu", false)]
    [InlineData(30d, 3000d, 30d, "kilo-hacim", false)]
    [InlineData(100d, 100d, 19d, "kilo-hacim", true)]
    [InlineData(100d, 4000d, 14d, "kilo-hacim", true)]
    [InlineData(28d, 1000d, 25d, "protein-tozu", true)]
    [InlineData(7d, 315d, 6.7, "amino-asitler", true)]
    [InlineData(3d, 300d, 3d, "kreatin", true)]
    [InlineData(null, 300d, null, "kreatin", false)]
    public void Porsiyon_paketle_ve_proteinle_tutmali(double? porsiyon, double? paket, double? protein, string kategori, bool beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.PorsiyonInandirici((decimal?)porsiyon, (decimal?)paket, (decimal?)protein, kategori));
    }

    // Sıra: kaynağın beyanı, açıklama, eldeki. Tutmayan atlanıyor; hiçbiri tutmazsa boş.
    [Fact]
    public void PorsiyonSec_tutan_ilk_adayi_aliyor()
    {
        const string whey = "Nois Whey Rex 900G Protein Tozu";
        Assert.Equal(30m, ProductAttributeParser.PorsiyonSec(whey, "900 Gr", 24m, "protein-tozu", 30m, 25m, 24m));
        Assert.Equal(32m, ProductAttributeParser.PorsiyonSec(whey, "900 Gr", 24m, "protein-tozu", 24m, 32m, 30m));
        Assert.Null(ProductAttributeParser.PorsiyonSec(whey, "900 Gr", 24m, "protein-tozu", null, 900m, 24m));
        Assert.Null(ProductAttributeParser.PorsiyonSec(
            "Mass Gainer 6000 gr + BCAA 480 gr Paketi", null, null, "kilo-hacim", 100m));
    }

    [Fact]
    public void ExtractSize_sifir_adette_dusmuyor() =>
        Assert.Equal("35 Gr", ProductAttributeParser.ExtractSize("Whey 0 Adet 35 Gr"));

    // GNC eklenirken (1 Eylül 2026) 45 ürünün 13'ü kategorisiz kaldı; üçü
    // bizde ZATEN kategorisi olan spor ürünüydü, kalanı vitamin/bitkisel.
    // Adlar GNC'nin gerçek kataloğundan.
    [Theory]
    [InlineData("GNC Pro Pre-W-Out – 339 g", "pre-workout")]
    [InlineData("GNC Pro Pre-W-Out – 339 g - Yaban Mersini ve Frambuaz Aromalı", "pre-workout")]
    [InlineData("GNC Pro Bulk 1340 – 5443 g (15 servis)", "kilo-hacim")]
    [InlineData("GNC CoQ-10 100 mg 30 Yumuşak Kapsül", "vitamin")]
    [InlineData("Quercetin – 60 Tablet", "vitamin")]
    [InlineData("Fish Oil - 60 Yumuşak Kapsül", "vitamin")]
    [InlineData("Triple Strenght Krill Oil – 30 Yumuşak Kapsül", "vitamin")]
    [InlineData("Bromelain – 60 Tablet", "vitamin")]
    [InlineData("Herbal Plus Turmeric Complex - 100 Kapsül", "vitamin")]
    [InlineData("GNC FOLAT 400 MCG 100 TABLET", "vitamin")]
    public void InferCategory_gnc_kataloguna_gore(string ad, string beklenen)
    {
        Assert.Equal(beklenen, ProductAttributeParser.InferCategory(ad));
    }

    // "bulk" eklenirken ölçüldü: o dizi 1100 ürün içinde başka yalnızca SSN'in
    // gainer'larında geçiyor. Onların kategorisi KAYNAKTAN geliyor (SSN kendi
    // slug'ını veriyor) ama parser'a düşselerdi de doğru yere giderlerdi —
    // "mass" zaten kilo-hacim'de. Bu test o gerekçeyi sabitliyor: ekleme
    // hiçbir ürünü protein-tozu'ndan çekip almıyor.
    [Theory]
    [InlineData("SSN Bulk Power Gainzilla Mass 5000 g (Çikolata)")]
    [InlineData("SSN Bulk Power Gainzilla Mass 1500 g")]
    public void InferCategory_bulk_gainerlari_protein_tozuna_tasimaz(string ad)
    {
        Assert.Equal("kilo-hacim", ProductAttributeParser.InferCategory(ad));
    }

    // Sıra bağımlılığı: adında hem protein hem gainer geçen ürün protein-tozu
    // kalmalı (liste sırası bilinçli, bkz. `5e8ef43`). "bulk" eklemesi bu
    // dengeyi bozmamalı.
    [Fact]
    public void InferCategory_protein_gecen_bulk_urunu_protein_tozunda_kalir()
    {
        Assert.Equal("protein-tozu", ProductAttributeParser.InferCategory("Bulk Whey Protein 1000 g"));
    }
}
