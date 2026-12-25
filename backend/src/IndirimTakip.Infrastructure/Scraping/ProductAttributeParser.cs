using System.Globalization;
using System.Text.RegularExpressions;

namespace IndirimTakip.Infrastructure.Scraping;

// Marka scraper'ları ürün ismini olduğu gibi veriyor (örn. "SSN ... 2100 Gr
// (Bisküvi) Protein Tozu"). Boyut, aroma ve (eksikse) kategori bilgisini bu
// tek isimden çıkarıyoruz — böylece 4 farklı sitede ayrı ayrı parse mantığı
// yazmak yerine tüm markalar için tek bir yerde çözülüyor. Ayrıca arama
// kutusunun markadan bağımsız çalışması da buna dayanıyor (bkz. Category).
public static partial class ProductAttributeParser
{
    private static readonly Dictionary<string, string> UnitCanonical = new(StringComparer.OrdinalIgnoreCase)
    {
        ["g"] = "Gr",
        ["gr"] = "Gr",
        ["gram"] = "Gr",
        ["kg"] = "Kg",
        ["mg"] = "Mg",
        ["ml"] = "Ml",
        ["lt"] = "Lt",
        ["l"] = "Lt",
        ["adet"] = "Adet",
        ["tablet"] = "Tablet",
        ["kapsul"] = "Kapsül",
        ["kapsül"] = "Kapsül",
        ["kaps"] = "Kapsül",
        ["caps"] = "Kapsül",
        ["softjel"] = "Softjel",
        ["sase"] = "Şase",
        ["şase"] = "Şase",
    };

    // Kategori tahmini için anahtar kelimeler — SSN'in kendi kategori
    // slug'larıyla tutarlı olacak şekilde adlandırıldı.
    private static readonly (string Category, string[] Keywords)[] CategoryKeywords =
    [
        // "collagen"/"hipro"/"high pro" eklendi (2026-08-17 kapsamlı kategori
        // taraması) — üçü de gerçek protein ürünleri, HIQ/Hardline'da hiç
        // yakalanmıyordu. "high pro" araya boşluklu yazıldığı için "hipro"
        // (Hardline'ın bitişik yazımı) onu yakalamıyordu, ayrıca eklendi.
        // "creapure"/"glutapure" markalı ama şeffaf isimler (Creapure = saf
        // kreatin monohidrat, Glutapure = Hardline'ın glutamin ürün adı) —
        // gerçek bileşeni doğrudan taşıyor, tahmin değil.
        ("protein-tozu", ["protein", "whey", "isolate", "izole", "casein", "kazein", "collagen", "hipro", "high pro"]),
        ("kreatin", ["creatine", "kreatin", "creapure"]),
        // Aynı taramada eklenen tekil amino asitler — "amino" kelimesi geçmeyen
        // (ör. sadece "Glycine", "Taurine" yazan) ürünler hiç yakalanmıyordu.
        ("amino-asitler", ["amino", "bcaa", "eaa", "glutamin", "arginin", "arjinin", "sitrulin", "citrulline", "alanine", "alanin", "glycine", "taurine", "theanine", "tyrosine", "leucine", "glutapure"]),
        // "caffeine" eklendi: hem HIQ/Hardline/ProteinOcean'da tek başına
        // satılan kafein ürünleri var, enerji/odaklanma amaçlı pre-workout
        // ailesine en yakın kategori bu.
        // "pre-w-out": GNC'nin kendi kısaltması ("GNC Pro Pre-W-Out – 339 g").
        // 1 Eylül'de canlı katalogda ölçüldü — bu dizi yalnızca o iki ürüne
        // çarpıyor, ikisi de o güne kadar kategorisizdi.
        // "glycerol"/"gliserol" 4 Eylül'de eklendi. Canlıda ölçüldü: adında
        // gliserol geçen 13 ürün ÜÇ parçaya bölünmüştü — 7'si hiçbir
        // kategoride değildi (yani kategori sayfalarında hiç görünmüyorlardı),
        // 3'ü "pump" kelimesi sayesinde zaten buradaydı, 3'ü kaynağın kendi
        // kategorisiyle amino-asitler'de.
        //
        // Kategori olarak pre-workout seçildi çünkü kaynakların çoğunluğu da
        // öyle diyor: gliserol bir amino asit DEĞİL, antrenman öncesi
        // hiperhidrasyon/pump maddesi ("Hydro Pump + Glycerol", "Glycerol
        // %90 Hydroxypump" adlarının kendisi bunu söylüyor).
        //
        // Kaynağın kendi kategorisini VEREN 3 ürün yine amino-asitler'de
        // kalıyor: yutma servisinde kaynak kategorisi parser'ı eziyor
        // (scraped.Category ?? InferCategory) ve bu önceliği tek bir kelime
        // için tersine çevirmek ayrı bir karar. Kazanç yine de net:
        // kategorisiz 7 ürün artık bir kategoride.
        ("pre-workout", ["pre workout", "preworkout", "pump", "nitric", "hellfire", "pre-workout", "pre-w-out", "caffeine", "glycerol", "gliserol"]),
        // SSN kendi ürünlerinde bu kategoriyi doğrudan veriyor (elle set edilmiş
        // slug); diğer markalarda (HIQ/Hardline/ProteinOcean) daha önce burada
        // hiç bir giriş olmadığı için l-carnitine/karnitin/cla ürünleri yanlışlıkla
        // "yag-yakici"nin anahtar kelime listesine düşüp o kategoriye gidiyordu —
        // kullanıcı L-Carnitine kategori sayfasında sadece SSN görünce fark etti.
        // "alcar" (Acetyl L-Carnitine'in sektörde standart kısaltması) ve
        // Hardline'ın "Carnifit"/"Carnıfıt" (Carni+Fit) ürün adı da eklendi.
        ("l-carnitine-cla", ["l-carnitine", "karnitin", "carnitine", "cla", "alcar", "carnifit", "carnıfıt"]),
        // "termojenik" (bundle paket adında geçiyor, kelimenin kendisi zaten
        // "yağ yakıcı/termojenik" anlamına geliyor) eklendi.
        ("yag-yakici", ["burner", "yag yakici", "thermo", "termojenik"]),
        // "gain" ayrı eklendi: "gainer" ile eşleşmeyen "HIQ Gain Deluxe" gibi
        // ürünler var. Karbonhidrat/kütle kaynakları da (maltodextrin,
        // dextrose, Vitargo, Cream of Rice, Carbopure) bu kategoriye eklendi.
        // "bulk": kütle artırıcıların sektördeki ortak adı ("GNC Pro Bulk 1340
        // – 5443 g"). 1 Eylül'de 1100 üründe tarandı; "bulk" geçen diğer üç
        // ürün SSN'in ve onların kategorisi KAYNAKTAN geliyor (SSN kendi slug'ını
        // veriyor), parser'a hiç düşmüyorlar — yani bu ekleme onları taşımaz.
        // "carbonox" (Olimp'in karbonhidrat tozu, 28 Eylül): Supplementler'in
        // "karbonhidrat ve jel" başlığı eşlemeden çıkınca kilo-hacim'den
        // düşecekti; aynı ürün dört bayide zaten kategorisizdi.
        ("kilo-hacim", ["gainer", "gain", "mass", "kilo", "hacim", "bulk", "maltodextrin", "dextrose", "vitargo", "cream of rice", "carbopure", "carboloader", "pirinç unu", "muscle rice", "carbonox"]),
        // Kapsamlı kategori taraması (2026-08-17): vitamin/mineral kategorisinin
        // kendi açıklaması zaten geniş bir yelpaze tanımlıyor ("multivitaminden
        // omega-3'e, magnezyumdan çinkoya") — bu ruhla, önceden hiç bir kategoriye
        // düşmeyen ama gerçek, tanınabilir sağlık takviyesi bileşenleri eklendi.
        // "glucoflex" (Glucosamine+Flex, HIQ'nun eklem sağlığı ürünü, mevcut
        // glucosamine ailesiyle aynı yerde), "curcumin" (zerdeçal özütü) ve
        // "spirulina" (tanınmış bir süperfood takviyesi) de eklendi.
        // Markalı/özel karışım isimleri (GH-UP, Smash Pro, T-Prime vb.) BİLİNÇLİ
        // OLARAK eklenmedi — isimden çıkarım değil tahmin olurdu.
        ("vitamin", ["vitamin", "mineral", "magnesium", "magnezyum", "zinc", "cinko", "omega", "multivitamin", "biotin", "d3k2", "coenzyme", "ginkgo", "glutathione", "hyaluronic", "inulin", "milk thistle", "panax", "ginseng", "psyllium", "rhodiola", "saw palmetto", "selenium", "tribulus", "zma", "glucosamine", "chondroitin", "nmn", "tudca", "ester-c", "5-htp", "b-complex", "lion's mane", "maca", "iron", "chromium", "glucoflex", "curcumin", "spirulina", "coq-10", "coq10", "quercetin", "fish oil", "krill", "bromelain", "turmeric", "folat"]),
        // "bar" BİLİNÇLİ OLARAK burada YOK: alt dizi olarak arandığı için
        // "Barbekü Baharatı"yı atıştırmalık sayıyordu. Bar biçimi artık
        // yukarıda kelime sınırlı SnackBarFormRegex ile yakalanıyor.
        ("saglikli-atistirmaliklar", ["cookie", "kurabiye", "atistirmalik", "rice cake", "pirinc", "fıstık ezmesi", "fıstığı ezmesi", "fındık ezmesi", "fındığı ezmesi", "peanut butter", "ekmek"]),
    ];

    /// <summary>
    /// Sitenin kategori kodları. Yönetim panelinin açılır listesi ve elle kategori
    /// ucunun doğrulaması buna dayanıyor: listede olmayan bir kod, hiçbir kategori
    /// sayfasında görünmeyen bir ürün demek. "enerji-jeli-sporcu-icecekleri"
    /// anahtar kelimeyle değil ürünün biçimiyle belirlendiği için ayrıca ekleniyor.
    /// </summary>
    public static readonly IReadOnlySet<string> CategorySlugs =
        CategoryKeywords.Select(c => c.Category)
            .Append("enerji-jeli-sporcu-icecekleri")
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Paket büyüklüğü. "mg" bir PAKET birimi değil, ETKEN MADDE DOZUdur —
    /// bu yüzden isimde başka bir birim varsa mg'li eşleşme atlanıyor.
    ///
    /// Gerçek örnek: "Herbina Magnezyum Sitrat 500 mg 120 Tablet". İlk
    /// eşleşmeyi almak paket boyutunu "500 Mg" yapıyordu; doğru cevap
    /// "120 Tablet". Aynı hata canlıda West Nutrition'ın üç ürününde de
    /// duruyordu ("200 Mg", "600 Mg", "8300 Mg"), yani Swiss'e özel değil.
    ///
    /// mg TAMAMEN elenmiyor: isimde başka birim hiç yoksa ("SWISS GH MATRIX
    /// 2900MG") elde olan tek ölçü odur, boş bırakmaktansa o gösteriliyor.
    /// </summary>
    public static string? ExtractSize(string productName)
    {
        if (CokluPaketGrami(productName) is { } toplam)
            return $"{toplam.ToString("0.##", CultureInfo.InvariantCulture)} Gr";

        var matches = SizeRegex().Matches(productName);
        if (matches.Count == 0)
            return null;

        static bool IsDoseUnit(Match m) =>
            m.Groups["unit"].Value.Equals("mg", StringComparison.OrdinalIgnoreCase);

        var match = matches.FirstOrDefault(m => !IsDoseUnit(m)) ?? matches[0];

        var value = match.Groups["value"].Value.Replace(',', '.');
        var unitKey = match.Groups["unit"].Value.ToLowerInvariant();
        var unit = UnitCanonical.GetValueOrDefault(unitKey, unitKey);
        return $"{value} {unit}";
    }

    /// <summary>
    /// Kutuda satılan saşe ve porsiyonların toplam ağırlığı: "33 gr x 66 saşe", "24x5 gr", "30 Gr Çikolata - 15 Paket".
    ///
    /// Boy eskiden tek parçanın ağırlığı oluyordu ve servis sayısı ondan çıktığı için 78 saşelik kutu "1 servis,
    /// 7.659 TL" görünüyordu (25 Aralık 2026). Çarpı işareti yoksa yalnız tek porsiyonluk ağırlıklar çarpılıyor:
    /// "1040 Gr 32 Saşe" kutunun tamamı. Tersi de var: "240 GR (10 GR) - 1 ADET" kutunun değil tek saşenin fiyatı.
    /// </summary>
    private static decimal? CokluPaketGrami(string productName)
    {
        foreach (Match m in CokluPaketRegex().Matches(productName))
        {
            var parca = decimal.Parse(m.Groups["gram"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            var adet = int.Parse(m.Groups["adet"].Value, CultureInfo.InvariantCulture);
            if (adet is >= 1 and <= 200 && parca > 0 && (m.Groups["carpi"].Success || parca <= EnFazlaPorsiyonGrami))
                return parca * adet;
        }

        return null;
    }

    private const decimal EnFazlaPorsiyonGrami = 60m;

    /// <summary>
    /// Ürün adında beyan edilen servis sayısı: "Mass Gainer 4000 gr 40 Servis", "500 g, 100 Porsiyon Kreatin".
    ///
    /// Porsiyon bilgisi vermeyen kaynaklarda tek servis kaynağı bu; verenlerde yanlış okunmuş porsiyonu ele veriyor
    /// (o gainer'ın porsiyonu 12,5 g sanılıyordu, 320 servis çıkıyordu). 25 Aralık 2026'da 226 üründe ölçüldü: porsiyondan
    /// hesaplanabilen 56'nın yalnız ikisi tutmuyor. "24 g Protein x 30 Servis" okunmuyor, orada çarpan kutu sayısını da
    /// içeriyor.
    /// </summary>
    public static int? ExtractServingCount(string productName)
    {
        var match = ServisSayisiRegex().Match(HarfKatla(productName));
        return match.Success && int.Parse(match.Groups["adet"].Value, CultureInfo.InvariantCulture) is > 0 and var adet ? adet : null;
    }

    [GeneratedRegex(@"(?<![\d.,x×*]|[x×*] )(?<adet>\d{1,3})\s*(?:servis|porsiyon|servings?)\b")]
    private static partial Regex ServisSayisiRegex();

    // Aroma sözlüğü. "Parantez içini ya da tireden sonrasını aroma say" gibi
    // biçimsel bir kural GERÇEK VERİYLE ELENDİ: canlıda dolu olan 80 Flavor
    // değerinin 42'si aroma değildi — porsiyon/miktar ("40 Servis",
    // "15 x 4 Doypacks", "1000 IU"), paket içeriği ("EAA + HellFire
    // Pre-Workout") ve etken madde ("Arginine", "Collagen", "Maca") alana
    // yazılmıştı. Bu alan kullanıcıya "Aroma: 40 Servis" olarak gösteriliyor
    // ve DealsQueryService'te ARAMAYA da dahil, yani yanlış değer hem
    // görünüyor hem eşleşiyordu.
    //
    // Bu yüzden kural tersine çevrildi: aday ancak bilinen bir aroma
    // kelimesiyle eşleşirse kabul ediliyor. Bilinmeyen yeni bir aroma boş
    // kalır — bilinçli takas, "uydurma veri yok" kuralıyla aynı yönde:
    // yanlış göstermektense boş bırak.
    //
    // Liste uydurulmadı, canlı veriden çıkarıldı. İngilizce yazımlar da var
    // çünkü markalar karışık kullanıyor (veride "Creme Caramel" bulundu).
    private static readonly string[] FlavorWords =
    [
        "çikolata", "chocolate", "çilek", "strawberry", "muz", "banana",
        "vanilya", "vanilla", "karamel", "caramel", "kivi", "ananas",
        "pineapple", "limon", "lemon", "portakal", "orange", "mango",
        "ahududu", "raspberry", "karpuz", "elma", "apple", "şeftali",
        "peach", "böğürtlen", "coconut", "fındık", "hazelnut", "bisküvi",
        "biscuit", "kurabiye", "cookie", "kola", "cheesecake", "tiramisu",
        "kakao", "cocoa", "blueberry", "mandalina", "mandarin", "nar",
        "vişne", "cherry", "dondurma", "frambuaz", "kavun", "kiraz",
        "tropik", "tropical", "aromasiz", "naturel", "sade", "bal",
        "tarçın", "fistik", "badem", "latte", "kahve", "coffee", "mocha",
        "nane", "mint", "meyve", "krema", "cream", "yogurt", "yoğurt",
    ];

    // Birden fazla kelimeden oluşanlar ayrı: bunlar token eşleşmesiyle değil
    // doğrudan aranıyor.
    private static readonly string[] FlavorPhrases =
    [
        "hindistan cevizi", "yaban mersini", "orman meyve",
    ];

    /// <summary>
    /// Türkçe ünsüz yumuşaması: ek alan kelimenin son sessizi değişiyor
    /// (çilek → çileği, kitap → kitabı). Sadece "çilek" ile başlayanlara
    /// bakılsaydı "Ereğli Çileği" elenirdi — Yeşilmarka'nın gerçek bir
    /// ürünü. Bu yüzden her aroma kelimesinin yumuşamış gövdesi de
    /// eşleştirmeye giriyor.
    /// </summary>
    private static string SoftenFinalConsonant(string word) => word.Length == 0 ? word : word[^1] switch
    {
        'k' => string.Concat(word.AsSpan(0, word.Length - 1), "ğ"),
        'p' => string.Concat(word.AsSpan(0, word.Length - 1), "b"),
        't' => string.Concat(word.AsSpan(0, word.Length - 1), "d"),
        'ç' => string.Concat(word.AsSpan(0, word.Length - 1), "c"),
        _ => word,
    };

    // Eşleştirmede kullanılan gövdeler: sözlüğün kendisi + yumuşamış hâlleri.
    private static readonly string[] FlavorStems =
        [.. FlavorWords.Concat(FlavorWords.Select(SoftenFinalConsonant)).Distinct()];

    /// <summary>
    /// Türkçe harf tuzağı için normalleştirme. "AROMASIZ" ToLowerInvariant
    /// ile "aromasiz" oluyor ama sözlükteki "aromasız" noktasız ı taşıyor;
    /// "ÇİLEK" ise noktalı İ yüzünden invariant kültürde hiç küçülmüyor.
    /// Noktalı/noktasız ayrımı iki tarafta da siliniyor.
    /// </summary>
    private static string NormalizeForFlavorMatch(string value) =>
        value.Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i').ToLowerInvariant();

    public static string? ExtractFlavor(string productName)
    {
        foreach (Match match in ParenthesesRegex().Matches(productName))
        {
            var content = match.Groups[1].Value.Trim();
            if (LooksLikeFlavor(content))
                return content;
        }

        // İkinci kaynak: " - Aroma" son eki. Yeşilmarka'nın mağaza API'si her
        // aromayı ayrı ürün olarak döndürüyor ve aromayı ismin sonuna
        // koyuyor ("BCAA 4:1:1 - Ananas"); parantez hiç kullanmıyor.
        var lastDash = productName.LastIndexOf(" - ", StringComparison.Ordinal);
        if (lastDash >= 0)
        {
            var tail = productName[(lastDash + 3)..].Trim();
            if (LooksLikeFlavor(tail))
                return tail;
        }

        return null;
    }

    private static bool LooksLikeFlavor(string candidate)
    {
        if (candidate.Length == 0)
            return false;

        // Rakam taşıyan aday neredeyse her zaman miktar/porsiyon bilgisidir.
        // Canlı veride rakam içeren tek bir gerçek aroma yok.
        if (candidate.Any(char.IsDigit))
            return false;

        // "+" paket içeriği, "®"/"™" marka adı işaretidir.
        if (candidate.Contains('+') || candidate.Contains('®') || candidate.Contains('™'))
            return false;

        if (SizeRegex().IsMatch(candidate))
            return false;

        var normalized = NormalizeForFlavorMatch(candidate);

        if (FlavorPhrases.Any(phrase => normalized.Contains(phrase, StringComparison.Ordinal)))
            return true;

        // Kelime bazlı eşleşme: "içeriyor mu" yerine "hangi kelimeyle
        // BAŞLIYOR". Böylece Türkçe ekler yakalanıyor ("çilekli", "muzlu",
        // "limonlu") ama kısa kelimeler ("bal", "nar") başka bir kelimenin
        // ortasına denk gelip yanlış eşleşmiyor.
        var tokens = normalized.Split([' ', '-', '/', ',', '.', '&', '(', ')', '*'], StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(token => FlavorStems.Any(stem => token.StartsWith(stem, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Marka adının ürün adı içindeki geçişlerini siler. Marka bilinmiyorsa
    /// ad olduğu gibi döner.
    /// </summary>
    internal static string StripBrandName(string productName, string? brandName)
    {
        if (string.IsNullOrWhiteSpace(brandName))
            return productName;

        var stripped = productName;
        foreach (var yazim in MarkaYazimlari(brandName.Trim()))
        {
            // Harf katlama uzunluğu değiştirmiyor: katlanmış addaki yer, asıl addaki yer.
            for (int yer; (yer = HarfKatla(stripped).IndexOf(yazim, StringComparison.Ordinal)) >= 0;)
                stripped = string.Concat(stripped.AsSpan(0, yer), " ", stripped.AsSpan(yer + yazim.Length));
        }

        // Adın tamamı markadan ibaretse çıkarım yapacak bir şey kalmıyor;
        // orijinali döndürmek yanlış kategoriden iyidir.
        return stripped.Trim().Length == 0 ? productName : stripped;
    }

    /// <summary>
    /// Markanın ürün adında geçebilecek yazımları: kaydın kendisi, boşluksuzu ve bitişik kaydın ayrılmışı.
    ///
    /// Ayrılmış hâli 25 Aralık 2026'da eklendi: kayıt "ProteinOcean", bayiler "Protein Ocean Creatine 300 g"
    /// yazıyor; marka silinemeyince adda kalan "protein" ürünü protein tozu yapıyordu. Büyük harfli adlarda
    /// noktalı İ de aynı sonucu veriyordu ("PROTEİNOCEAN CREATINE"), harfler bu yüzden katlanıyor. Canlıda
    /// ProteinOcean'ın bayideki 40 ürünü protein tozundaydı, 10'u kreatin.
    /// </summary>
    private static IEnumerable<string> MarkaYazimlari(string marka)
    {
        yield return HarfKatla(marka);

        var bitisik = marka.Replace(" ", "", StringComparison.Ordinal);
        if (bitisik.Length > 3 && bitisik.Length != marka.Length)
            yield return HarfKatla(bitisik);

        var ayrik = BitisikMarkaRegex().Replace(marka, " ");
        if (ayrik.Length != marka.Length)
            yield return HarfKatla(ayrik);
    }

    private static string HarfKatla(string metin) =>
        metin.Replace('İ', 'i').Replace('ı', 'i').ToLowerInvariant();

    // "ProteinOcean" -> "Protein Ocean". İki yanda en az iki harf aranıyor ki "SiS" bölünmesin.
    [GeneratedRegex(@"(?<=\p{L}\p{Ll})(?=\p{Lu}\p{Ll})")]
    private static partial Regex BitisikMarkaRegex();

    /// <summary>
    /// Ürün adından kategori çıkarımı.
    /// </summary>
    /// <param name="brandName">
    /// Biliniyorsa üretici markası; ad içinden ÇIKARILIYOR. Bayi kaynakları
    /// ürün adına markayı da yazıyor ("Proteinocean Creatine 300gr Kreatin
    /// Monohidrat") ve marka adı bir kategori anahtar kelimesi içeriyorsa
    /// ürün yanlış kategoriye düşüyor: gerçek veride ProteinOcean'ın
    /// kreatini, omega'sı ve vitamini "protein tozu" olarak kaydedilmişti,
    /// çünkü "Protein-ocean" içindeki "protein" eşleşiyordu.
    ///
    /// Kategori ürünün NE OLDUĞUNDAN çıkarılmalı, kimin ürettiğinden değil.
    /// </param>
    public static string? InferCategory(string productName, string? brandName = null)
    {
        // Markanın ADI ürün tipini söylüyorsa marka silinmeden önce bakılıyor:
        // "Prime Hydration" yalnızca elektrolit içeceği satıyor ve "hydration"
        // markayla birlikte silinince 13 şişe kategorisiz kalıyordu (28 Eylül).
        // "Monster Energy" kutularında da tip yalnızca markada yazıyor
        // ("MONSTER ENERGY MANGO LOCO 500 ML"): 7 kutunun 6'sı kategorisizdi,
        // "Taurine + Ginseng" amino asitlerdeydi. Enerji markasında ml şartı var,
        // aynı kelimeyi taşıyan bir markanın tozu buraya düşmesin. Canlıda bu
        // kelimeleri adında taşıyan markalar yalnızca bu ikisi.
        if (brandName is not null)
        {
            var marka = brandName.Replace('İ', 'i').ToLowerInvariant();
            if (ElektrolitRegex().IsMatch(marka)
                || (EnerjiMarkasiRegex().IsMatch(marka) && HazirIcecekRegex().IsMatch(productName)))
            {
                return "enerji-jeli-sporcu-icecekleri";
            }
        }

        productName = StripBrandName(productName, brandName);

        // ToLowerInvariant bilinçli — tr-TR kültüründe büyük "I" küçülünce
        // noktasız "ı" oluyor ("CREATINE" -> "creatıne"), bu da aşağıdaki
        // İngilizce anahtar kelimelerle ("creatine" gibi) hiç eşleşmiyordu.
        // İkinci, ayrı bir tuzak daha var: Türkçe büyük noktalı "İ"
        // (ör. "C VİTAMİNİ") ToLowerInvariant ile HİÇ küçülmüyor (invariant
        // kültürde bu harf için basit bir eşleme yok) — "vİtamİnİ" olarak
        // kalıp "vitamin" anahtar kelimesiyle asla eşleşmiyordu (canlı veride
        // yüzlerce ürünün kategorisiz kalmasının gerçek sebeplerinden biriydi).
        // Elle .Replace ile düzeltiliyor, culture-sensitive ToLower'a dönmeden.
        var normalized = productName.Replace('İ', 'i').ToLowerInvariant();

        // ÜRÜNÜN BİÇİMİ, İÇERİĞİNDEN ÖNCE GELİR. Anahtar kelime listesi
        // sırayla taranıyor ve "protein-tozu" en başta; bu yüzden adında
        // "protein" geçen bir BAR, toz kategorisine düşüyordu. Canlı veride
        // ölçüldü: 11 markada 39 protein barı "protein-tozu" etiketliydi
        // (Multipower, Musclestation, Grenade, HIQ, Hardline, Torq...),
        // 15 tanesi ise doğru kategorideydi — yani aynı ürün tipi iki
        // kategoriye bölünmüştü.
        //
        // Kelime sınırı ŞART: liste "bar" alt dizisini arıyordu ve
        // "Barbekü Baharatı" bu yüzden atıştırmalık sayılıyordu.
        if (SnackBarFormRegex().IsMatch(normalized))
            return "saglikli-atistirmaliklar";

        // Fıstık/fındık EZMESİ de bir biçim (3 Ekim): "Proteinli Fıstık Ezmesi"
        // adındaki "protein" yüzünden toz kategorisine düşüyordu (canlıda 9
        // ürün, Gigi's'in yeni ezmesi de), büyük harfli "FISTIK EZMESİ" ise
        // listedeki "fıstık"la eşleşmeyip kategorisiz kalıyordu (2 ürün). Yalnız
        // Türkçe isim biçimi: İngilizce "Peanut Butter" tozlarda AROMA adı
        // ("Whey ... Peanut Butter Cookie"); "ezmesi aromalı" ve whey de toz.
        if (SpreadFormRegex().IsMatch(normalized) && !normalized.Contains("whey"))
            return "saglikli-atistirmaliklar";

        // ENERJİ JELİ & SPORCU İÇECEKLERİ (28 Eylül): dayanıklılık sporunda
        // antrenman SIRASINDA alınan yakıt. Bu da BİÇİMLE, içerik kelimelerinden
        // önce belirleniyor: jelin adı içindekini sayıyor ve her biri ürünü yanlış
        // rafa çekiyordu (kafein → pre-workout, karbonhidrat/Vitargo → kilo-hacim,
        // "Proteinocean" → protein tozu). Canlıda ölçüldü: 33 jel, 20 izotonik/
        // sporcu içeceği ve 32 elektrolit ürününün çoğu kategorisizdi, kalanı
        // beş kategoriye dağılmıştı. TR'de ayrı bir elektrolit kategorisi yok;
        // elektrolitler de burada.
        if (EnerjiJeliIcecekMi(normalized))
            return "enerji-jeli-sporcu-icecekleri";

        foreach (var (category, keywords) in CategoryKeywords)
        {
            if (keywords.Any(keyword => normalized.Contains(keyword, StringComparison.Ordinal)))
                return category;
        }

        return null;
    }

    // Arama kutusu için eşanlamlı gruplar — CategoryKeywords'ten BİLİNÇLİ
    // OLARAK AYRI bir yapı. CategoryKeywords listeleri KATEGORİ TESPİTİ için
    // doğru (bir ürünün hangi kategoriye ait olduğunu belirlemek için geniş/
    // heterojen bir kelime havuzu gerekiyor — "vitamin" kategorisinde 35+
    // birbiriyle alakasız bileşen olması kategori tespiti açısından sorun
    // değil). Ama bu geniş listeleri ARAMA EŞANLAMLISI olarak kullanmak
    // (kullanıcı bir kelime yazınca TÜM kategoriyi eşanlamlı saymak) yanlış
    // sonuç veriyordu — ilk bulgu 2026-08-24: "magnezyum" araması "vitamin"
    // kategorisinin tamamını (NMN, ZMA, Biotin dahil, hiçbiri magnezyumla
    // ilgisi olmayan) eşanlamlı sayıp en üste çıkarıyordu. Kullanıcı sorunca
    // aynı deseni TÜM kategorilerde kontrol ettik — "amino-asitler" (16
    // kelime) ve "kilo-hacim" (10 kelime) de aynı şekilde bozuktu (ör.
    // "taurine"/"glutamin"/"arginin" aramalarının HEPSİ aynı 83 ürünü, aynı
    // sırayla döndürdüğü doğrulandı).
    //
    // Çözüm: her kategori için CategoryKeywords'ü OLDUĞU GİBİ bırakıp (kategori
    // tespiti hiç etkilenmiyor), SADECE gerçekten aynı kavramın farklı yazımı/
    // dili/markası olan DAR alt-grupları burada ayrıca tanımlıyoruz. Aynı
    // kategorideki ama birbirinden farklı bileşenler (ör. "glycine" ve
    // "taurine", ikisi de amino-asitler ama biri diğerinin eşanlamlısı değil)
    // BİLİNÇLİ OLARAK hiçbir grupta yer almıyor — kendi başlarına aranıyorlar.
    private static readonly string[][] SynonymGroups =
    [
        // protein-tozu
        ["isolate", "izole"],
        ["casein", "kazein"],
        ["hipro", "high pro"],
        // kreatin (kategori zaten dar/tutarlı, ama tutarlılık için burada da var)
        ["creatine", "kreatin", "creapure"],
        // amino-asitler — "amino"/"bcaa"/"eaa"/"glycine"/"taurine"/"theanine"/
        // "tyrosine"/"leucine" BİLİNÇLİ OLARAK burada yok, hepsi ayrı amino asit/
        // terim, birbirinin eşanlamlısı değil.
        ["arginin", "arjinin"],
        ["sitrulin", "citrulline"],
        ["alanine", "alanin"],
        ["glutamin", "glutapure"],
        // pre-workout — "pump"/"nitric"/"hellfire"/"caffeine" ayrı kalıyor.
        ["pre workout", "preworkout", "pre-workout"],
        // l-carnitine-cla — "cla" BİLİNÇLİ OLARAK hariç, karnitinden farklı bir
        // bileşen (conjugated linoleic acid), karnitin aramasında çıkmamalı.
        ["l-carnitine", "karnitin", "carnitine", "alcar", "carnifit", "carnıfıt"],
        // yag-yakici (kategori zaten dar/tutarlı)
        ["burner", "yag yakici", "thermo", "termojenik"],
        // kilo-hacim — "mass"/"maltodextrin"/"dextrose"/"vitargo"/"cream of
        // rice"/"carbopure" BİLİNÇLİ OLARAK ayrı, her biri farklı bir
        // karbonhidrat kaynağı/terim.
        ["gainer", "gain", "kilo", "hacim"],
        // vitamin — 2026-08-24'te bulunan ilk vaka.
        ["magnezyum", "magnesium"],
        ["cinko", "çinko", "zinc"],
        // saglikli-atistirmaliklar — "bar"/"atistirmalik" ayrı kalıyor.
        ["cookie", "kurabiye"],
        ["rice cake", "pirinc"],
    ];

    public static IReadOnlyCollection<string> GetSearchSynonyms(string term)
    {
        foreach (var group in SynonymGroups)
        {
            if (group.Contains(term, StringComparer.Ordinal))
                return group;
        }

        return [];
    }

    // Markanın kendi ürün açıklamasından porsiyon (servis) büyüklüğünü
    // çıkarır. HIQ'da bu bilgi zaten yapısal olarak (Shopify'ın besin değeri
    // tablosundan) geliyordu ama diğer 3 markada hiç yoktu — açıklamalar
    // çekilmeye başlandıktan sonra bu bilginin metnin içinde ("1 ölçek (30 g)",
    // "Porsiyon Büyüklüğü: 25 g", "Servis başına 23 g" gibi) serbest formda
    // durduğu görüldü. Dört farklı yazım kalıbı deneniyor; hiçbiri tutmazsa
    // null dönüyor (tahmin/varsayım YOK — "30 gr = 1 servis" gibi bir kabul
    // bu projede bilinçli olarak hiç yapılmadı).
    public static decimal? ExtractServingSizeGrams(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return null;

        foreach (var regex in ServingSizeRegexes)
        {
            var match = regex().Match(description);
            if (!match.Success)
                continue;

            if (!decimal.TryParse(
                    match.Groups["value"].Value.Replace(',', '.'),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var grams))
            {
                continue;
            }

            // Makul olmayan eşleşmeleri ele: gerçek veride en küçük porsiyonlar
            // tekil amino asitlerde 1 g (Citrulline/Glycine), en büyükleri
            // gainer'larda 200 g civarı. Bunun dışına taşan bir sayı, metinde
            // porsiyonla ilgisiz bir yerden yakalanmış demektir (ör. bir sos
            // ürününde 0,22 g).
            if (grams is >= 1m and <= 500m)
                return grams;
        }

        return null;
    }

    // Sıra önemli: en açık/az yanılabilir kalıptan başlıyor ("Porsiyon
    // Büyüklüğü: 30 g"), en sonda daha gevşek olan geliyor.
    private static readonly Func<Regex>[] ServingSizeRegexes =
    [
        ServingPortionRegex,
        ServingScoopParenRegex,
        ServingScoopReversedRegex,
        ServingServisRegex,
    ];

    // BESİN MİKTARI PORSİYON DEĞİLDİR (15 Eylül'de düzeltildi). "Her
    // porsiyonda 22 g protein" cümlesi bu kalıplara uyuyordu ve porsiyon
    // 22 g yazılıyordu; canlıda 33 üründe ölçüldü: SSN 16 (porsiyon =
    // protein), Hardline Progainer 154 g (karbonhidrat; proteinle birlikte
    // porsiyon en az 192 g), BigJoy "serviste 24 gram yüksek protein", Nois 6.
    // Sayıdan hemen sonra bir besin adı geliyorsa eşleşme reddediliyor; regex
    // metnin devamındaki gerçek porsiyon ifadesini ("1 porsiyon (60 g)")
    // aramayı sürdürüyor. Kreatin de dahil: "porsiyonda 5 g kreatin" saf
    // kreatinde porsiyona eşit olsa da söylediği şey kreatin miktarı.
    private const string NotANutrientAmount =
        @"(?!\s*(?:protein|karbonhidrat|ya[gğ]|lif|[şs]eker|bcaa|eaa|kreatin|creatine|y[üu]ksek|biy?o\s*yararl))";

    [GeneratedRegex(@"porsiyon[^0-9]{0,25}(?<value>\d+(?:[.,]\d+)?)\s*(?:gr|gram|g)\b" + NotANutrientAmount, RegexOptions.IgnoreCase)]
    private static partial Regex ServingPortionRegex();

    [GeneratedRegex(@"ölçek[^0-9]{0,15}(?<value>\d+(?:[.,]\d+)?)\s*(?:gr|gram|g)\b" + NotANutrientAmount, RegexOptions.IgnoreCase)]
    private static partial Regex ServingScoopParenRegex();

    [GeneratedRegex(@"(?<value>\d+(?:[.,]\d+)?)\s*(?:gr|gram|g)\b[^a-zçğışöü]{0,10}ölçek", RegexOptions.IgnoreCase)]
    private static partial Regex ServingScoopReversedRegex();

    [GeneratedRegex(@"servis[^0-9]{0,20}(?<value>\d+(?:[.,]\d+)?)\s*(?:gr|gram|g)\b" + NotANutrientAmount, RegexOptions.IgnoreCase)]
    private static partial Regex ServingServisRegex();

    [GeneratedRegex(@"(?<value>\d+(?:[.,]\d+)?)\s*(?<unit>gram|gr|g|kg|mg|ml|lt|l|adet|tablet|kaps[uü]l|kaps|caps|softjel|[şs]ase)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SizeRegex();

    private const string ParcaAdi = @"(?:adet|sachets?|[şs]a[şs]e|paket)";

    [GeneratedRegex(
        @"(?<!\d|[.,])(?<adet>\d{1,3})\s*" + ParcaAdi + @"?\s*(?<carpi>[x×*])\s*(?<gram>\d+(?:[.,]\d+)?)\s*(?:gram|gr|g)\b"
        + @"|(?<gram>\d+(?:[.,]\d+)?)\s*(?:gram|gr|g)\b[^\d+]{0,45}?(?<carpi>[x×*])?\s*(?<adet>\d{1,3})\s*" + ParcaAdi + @"\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex CokluPaketRegex();

    [GeneratedRegex(@"\(([^)]+)\)")]
    private static partial Regex ParenthesesRegex();

    /// <summary>
    /// Ürünün bar biçiminde olduğunu söyleyen kelime. Türkçe ekler dahil
    /// ("barı", "barlar"), ama "Barbekü"/"Barbell" gibi kelimelerin içine
    /// denk gelmemesi için kelime sınırıyla.
    /// </summary>
    [GeneratedRegex(@"\bbar(s|ı|i|lar|ler|ları|leri)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex SnackBarFormRegex();

    /// <summary>
    /// Fıstık/fındık ezmesi, isim biçimi. Ad ToLowerInvariant'tan geçtiği için
    /// büyük harfli "FISTIK" noktalı "fistik" oluyor; ikisi de yakalanıyor.
    /// Arkasından "aromalı" geliyorsa bir tozun aromasıdır, ezme değil
    /// ("aromasız" ise ezmenin kendisi).
    /// </summary>
    [GeneratedRegex(@"\bf[ıi](st|nd)[ıi](k|ğ[ıi])\s+ezmesi\b(?!\s+aromal)", RegexOptions.IgnoreCase)]
    private static partial Regex SpreadFormRegex();

    /// <summary>
    /// Jel, izotonik/sporcu/enerji içeceği ve elektrolit ürünleri. Kelimeler canlı
    /// katalogun bütün adlarında ölçüldü (28 Eylül):
    /// <list type="bullet">
    /// <item>"jel/gel" tek başına kapsülü de yakalar ("Soft Jel", "Gel Caps"); o
    /// biçimler veto ediyor. Bitişik "softjel" kelime sınırına zaten takılmıyor.</item>
    /// <item>Elektrolit bir İÇERİK de olabiliyor: adında amino/BCAA/EAA/kreatin
    /// geçen ürün kendi kategorisinde kalıyor ("BCAA + Electrolytes"). Jel ve
    /// içecek biçimi ise her zaman kazanıyor.</item>
    /// <item>Gliserol ürünleri pre-workout'ta kalıyor (4 Eylül kararı); Nois
    /// kendi gliserolüne "Enerji İçeceği" diyor.</item>
    /// <item>Adında açıkça "pre-workout" yazan ürün orada kalıyor.</item>
    /// </list>
    /// </summary>
    private static bool EnerjiJeliIcecekMi(string normalized) =>
        !PreWorkoutAdiRegex().IsMatch(normalized)
        && !normalized.Contains("glycerol", StringComparison.Ordinal)
        && !normalized.Contains("gliserol", StringComparison.Ordinal)
        && !KapsulJelRegex().IsMatch(normalized)
        && (EnerjiBicimiRegex().IsMatch(normalized)
            || (ElektrolitRegex().IsMatch(normalized) && !AminoKreatinRegex().IsMatch(normalized)));

    [GeneratedRegex(
        @"\b(jel|jeli|jelleri|gel|gels|energel|izotonik|isotonic|drink\s+mix)\b|sporcu\s+içece|sports?\s+drinks?|energy\s+drinks?|enerji\s+içece|energy\s+(chews?|blocks?|gummies)",
        RegexOptions.IgnoreCase)]
    private static partial Regex EnerjiBicimiRegex();

    [GeneratedRegex(@"elektrolit|electrolyte|hidrasyon|hydration", RegexOptions.IgnoreCase)]
    private static partial Regex ElektrolitRegex();

    [GeneratedRegex(@"\b(energy|enerji)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EnerjiMarkasiRegex();

    /// <summary>Kutu ya da şişe içecek: miktarı mililitreyle yazılıyor.</summary>
    [GeneratedRegex(@"\d\s*(ml|cl)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HazirIcecekRegex();

    [GeneratedRegex(@"amino|bcaa|eaa|kreatin|creatine", RegexOptions.IgnoreCase)]
    private static partial Regex AminoKreatinRegex();

    [GeneratedRegex(@"\b(soft|liquid)[\s-]?(jel|gel)s?\b|\b(jel|gel)[\s-]?(kaps[uü]l|caps?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex KapsulJelRegex();

    [GeneratedRegex(@"\bpre[\s-]?workout", RegexOptions.IgnoreCase)]
    private static partial Regex PreWorkoutAdiRegex();
}
