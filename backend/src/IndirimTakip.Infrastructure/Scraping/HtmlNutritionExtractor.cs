using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace IndirimTakip.Infrastructure.Scraping;

// SSN, HIQ ve ProteinOcean besin değerlerini klasik bir <table> içinde
// veriyor (Hardline'ınki JSON, o kendi scraper'ında ayrıca ele
// alınıyor). Satırları ham (etiket, değer) çiftlerine çeviren ortak yer —
// normalize etme/filtreleme işi NutritionParser'da.
internal static partial class HtmlNutritionExtractor
{
    public static IEnumerable<(string Label, string Value)> FromTables(HtmlNode container)
    {
        // "self::table" da dahil — çağıran bir kapsayıcı değil, doğrudan
        // <table> node'unun kendisini verirse de (HIQ'nun scope'lanmış
        // nutrition-table'ı gibi) çalışsın diye.
        var tables = container.SelectNodes(".//table | self::table");
        if (tables is null)
            yield break;

        foreach (var table in tables)
        {
            var sondanKacinci = 1;
            foreach (var row in table.SelectNodes(".//tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var cells = row.SelectNodes("./td|./th");
                if (cells is null || cells.Count < 2)
                    continue;

                // Başlık satırı ("Bileşen | 100 g | 4 g" gibi) veri değil,
                // sütunları etiketliyor — hepsi <th> olduğu için tanınıyor.
                // "Bileşen | 100 g | 30 g | %RI" başlığında sondaki sütun günlük gereksinimin yüzdesi, miktar bir
                // öncekinde: "Protein 40%" porsiyon başına 40 g protein diye okunuyordu (25 Aralık 2026).
                if (cells[0].Name == "th")
                {
                    sondanKacinci = cells.Count > 2 && cells[^1].InnerText.Contains('%') ? 2 : 1;
                    continue;
                }

                if (cells.Count <= sondanKacinci)
                    continue;

                var label = HtmlEntity.DeEntitize(cells[0].InnerText).Trim();
                // HIQ gibi markalarda tablo "Bileşen | 100 g | porsiyon"
                // şeklinde 3 sütunlu — ortadaki 100g bazlı değer, SON sütun
                // gerçek porsiyon başına değer. 2 sütunluysa zaten tek değer.
                var value = HtmlEntity.DeEntitize(cells[^sondanKacinci].InnerText).Trim();

                if (label.Length > 0 && value.Length > 0)
                    yield return (label, value);
            }
        }
    }

    /// <summary>
    /// Besin değerini <c>&lt;table&gt;</c> yerine div satırlarıyla veren
    /// kaynaklar için: her satırda İLK çocuk öğe etiketi, SONUNCUSU değeri
    /// taşıyor.
    /// </summary>
    /// <remarks>
    /// <b>Neden gerekti.</b> 5 Eylül'de ölçüldü: katalogda besin değeri olan
    /// ürün 4.918'de 328 (%6,7) ve eksiklerin bir kısmı "kaynakta veri yok"
    /// değil, "kaynak tablo kullanmıyor" yüzündendi. BigJoy'un ürün sayfası
    /// besin değerlerini eksiksiz yayınlıyor (Enerji, Yağ, Karbonhidrat,
    /// Protein…) ama sayfada tek bir <c>&lt;table&gt;</c> yok — hepsi
    /// <c>div.bdegersatir</c> içinde etiket/değer çifti. <see cref="FromTables"/>
    /// bunu göremiyordu.
    ///
    /// Satır seçici ÇAĞIRANDAN geliyor, burada tahmin edilmiyor: "iki çocuğu
    /// olan her div" gibi genel bir kural sayfadaki her yerleşim satırını
    /// besin satırı sanardı.
    /// </remarks>
    public static IEnumerable<(string Label, string Value)> FromRowElements(HtmlNode container, string rowXPath)
    {
        var yuzluk = YuzGramAminoBasligi(container);
        foreach (var row in container.SelectNodes(rowXPath) ?? Enumerable.Empty<HtmlNode>())
        {
            var cells = row.SelectNodes("./*");
            if (cells is null || cells.Count < 2)
                continue;

            var label = HtmlEntity.DeEntitize(cells[0].InnerText).Trim();
            var value = HtmlEntity.DeEntitize(cells[^1].InnerText).Trim();

            if (label.Length > 0 && value.Length > 0 && !(row.StreamPosition > yuzluk && AminoAsitMi(label)))
                yield return (label, value);
        }
    }

    /// <summary>
    /// Çok sütunlu besin tabloları: hem "%RDA" sütunlarını eleyip doğru
    /// sütunu seçer, hem de tek hücreye <c>&lt;br&gt;</c> ile sıkıştırılmış
    /// birden çok besini ayırır.
    /// </summary>
    /// <remarks>
    /// <b>NEDEN <see cref="FromTables"/> YETMİYOR.</b> O metot SON sütunu
    /// alıyor ve bu HIQ için doğru karar (orada son sütun porsiyon başına
    /// değer). Muscle Pump'ta ise sütunlar şöyle:
    /// <c>BESİN | 100gr İÇİN | 100gr İÇİN RA* % | 30gr İÇİN | 30gr İÇİN RA* %</c>
    /// — son sütun YÜZDE. Son sütunu almak "Protein: 6" gibi sessizce yanlış
    /// bir değer yazardı; sayı olduğu için hiçbir süzgeç de yakalamazdı.
    /// Sütun kuralı: <see cref="SecilecekSutun"/>.
    ///
    /// <b>İKİNCİ TUZAK — br ile paketlenmiş satırlar.</b> Kaynak iki besini
    /// tek satıra koyabiliyor: etiket <c>YAĞ&lt;br&gt;DOYMUŞ YAĞ</c>, değer
    /// <c>1,32gr&lt;br&gt;0,81gr</c>. Düz metin okumak "YAĞ DOYMUŞ YAĞ =
    /// 1,32gr 0,81gr" üretirdi — değerde sayı olduğu için bu da süzgeçten
    /// geçer ve tabloya saçma bir satır olarak girerdi. Parça sayıları
    /// eşleşiyorsa satır bölünüyor; eşleşmiyorsa BÖLÜNMÜYOR (yanlış
    /// eşleştirmektense birleşik bırak).
    ///
    /// <b>BAŞLIK SATIRI SABİT DEĞİL.</b> <c>&lt;th&gt;</c> olmayabilir
    /// (Muscle Pump'ta <c>&lt;td&gt;&lt;strong&gt;</c>) ve İLK SATIR DA
    /// olmayabilir (Swiss'in tablosu tek hücreli bir ürün başlığıyla
    /// başlıyor). Başlık, en az iki hücresi olan ilk satır kabul ediliyor;
    /// öncesindeki satırlar atlanıyor.
    ///
    /// <b>BAŞLIK HİÇ OLMAYABİLİYOR.</b> Swiss EAA Matrix'te makrolardan sonra vitaminler, mineraller ve amino asitler
    /// kendi <c>&lt;table&gt;</c>'larında, başlıksız: "Taurin | 1000mg | **". Grizzone'un üç ürününde tek tablo başlıksız
    /// ("L-Karnitin | 2000 mg"). İlk satır başlık sanılınca ürünün asıl etken maddesi tabloya girmiyordu.
    /// </remarks>
    public static IEnumerable<(string Label, string Value)> FromMultiColumnTable(HtmlNode container) =>
        Oku(Tablolar(container)).SelectMany(t => t.Satirlar);

    /// <summary>
    /// Çok sütunlu tabloların besin JSON'u, porsiyon başı proteini ve porsiyonu.
    /// </summary>
    /// <remarks>
    /// <b>Tablo 100 g (ml) içinse</b> ölçüsü ilk satıra yazılıyor, protein ve porsiyon boş kalıyor: ikisi de porsiyon
    /// beyanı ister. Grizzone'un fıstık ezmesinde 100 gramın proteini "porsiyon başına 35,6 g" görünüyordu
    /// (26 Aralık 2026).
    ///
    /// <b>Porsiyon büyüklüğü</b> bazı kaynaklarda ayrı bir alanda değil, tam da seçilen sütunun başlığında yazılı
    /// ("30gr İÇİN"). Sütun seçme kuralını scraper'a ikinci kez yazmamak için buradan veriliyor: iki kopya zamanla
    /// ayrışır ve porsiyon yanlış sütundan okunmaya başlardı.
    /// </remarks>
    public static (string? Json, decimal? Protein, decimal? PorsiyonGram) MultiColumnNutrition(HtmlNode container) =>
        MultiColumnNutrition(Tablolar(container), _ => true);

    public static (string? Json, decimal? Protein, decimal? PorsiyonGram) MultiColumnNutrition(
        IEnumerable<HtmlNode> tablolar, Func<string, bool> etiketAlinir)
    {
        var okunan = Oku(tablolar);
        var porsiyonluk = okunan.Find(t => t.Porsiyonluk);
        var taban = porsiyonluk is null ? okunan.Find(t => t.Taban is not null)?.Taban : null;

        var json = NutritionParser.BuildNutritionJson(
            okunan.SelectMany(t => t.Satirlar).Where(satir => etiketAlinir(satir.Label)), taban);
        return (json,
            NutritionParser.ExtractProteinGrams(json),
            json is null ? null : NutritionServingParser.Grams(porsiyonluk?.Olcu));
    }

    /// <summary>Başlığı besin ya da etken madde tablosu olduğunu söyleyen tablolar.</summary>
    /// <remarks>
    /// Açıklama metnindeki tablo başka bir şey de olabiliyor: Kiperin'de "Bilgi | Değer" (Form: Toz; Paket: 30 saşe),
    /// Grizzone'un paketlerinde kutunun içeriği ("L-CARNITINE 120 GR | LİMON | 40 Servis"). Sayı içerdikleri için
    /// besin süzgeci onları eleyemiyor.
    /// </remarks>
    public static List<HtmlNode> BesinBaslikliTablolar(HtmlNode container) =>
        [.. Tablolar(container).Where(tablo =>
            KendiSatirlari(tablo).Find(hucreler => hucreler.Count >= 2) is { } baslik
            && BesinBasligiRegex().IsMatch(ProductAttributeParser.HarfKatla(Metin(baslik[0]))))];

    private static IEnumerable<HtmlNode> Tablolar(HtmlNode container) =>
        container.SelectNodes(".//table | self::table") ?? Enumerable.Empty<HtmlNode>();

    // Olcu: seçilen sütunun neye göre olduğunu söyleyen metin ("1 Porsiyon (30 g)", "100ml için").
    // Taban: 100 g ya da ml içinse onun adı ("100 ml").
    private sealed record OkunanTablo(
        List<(string Label, string Value)> Satirlar, string Olcu, bool Porsiyonluk, string? Taban);

    private static List<OkunanTablo> Oku(IEnumerable<HtmlNode> tablolar)
    {
        var sonuc = new List<OkunanTablo>();
        var sutun = 0;
        foreach (var tablo in tablolar)
        {
            var satirlar = KendiSatirlari(tablo);

            // Başlık HER ZAMAN ilk satır değil: Swiss'in tablosu tek hücreli
            // bir ürün başlığıyla başlıyor ("Yüksek Karbonhidratlı Sporcu
            // Gıdası"). İlk satıra bakıp tabloyu atlamak, o tabloyu tamamen
            // kaybetmek demekti — canlıda ölçüldü, makro tablosu düşüyor ve
            // geriye yalnızca değerleri "**" olan enzim tablosu kalıyordu.
            var ilk = satirlar.FindIndex(hucreler => hucreler.Count >= 2);
            if (ilk < 0)
                continue;

            var baslik = satirlar[ilk];
            if (VeriSatiri(baslik) && (sonuc.Count > 0 || baslik.Count == 2))
            {
                // Başlıksız tablo öncekinin devamı: sütunu ve ölçüsü onunki.
                var hedef = sutun > 0 && sutun < baslik.Count ? sutun : SonMiktar(baslik);
                var devam = SatirlariOku(satirlar.Skip(ilk), hedef, birim: "");
                sonuc.Add(sonuc.Count > 0
                    ? sonuc[^1] with { Satirlar = devam }
                    : new OkunanTablo(devam, "", Porsiyonluk: false, Taban: null));
                continue;
            }

            sutun = SecilecekSutun(baslik);

            // "Amino Asit | Miktar (g)" başlığında birim yalnız burada, hücrede çıplak sayı var ("3,2").
            var okunan = SatirlariOku(
                satirlar.Skip(ilk + 1), sutun, BaslikBirimiRegex().Match(Metin(baslik[sutun])).Groups["birim"].Value);
            if (okunan.Count == 0)
                continue;

            // "Besin Değeri (100 GR) | Miktar": ölçü sütunun değil, tablonun başlığında.
            var olcu = new[] { baslik[sutun], baslik[0] }.Select(Metin).FirstOrDefault(OlcuYaziyor, "");
            var porsiyonluk = PorsiyonSutunuRegex().IsMatch(ProductAttributeParser.HarfKatla(olcu));
            sonuc.Add(new OkunanTablo(okunan, olcu, porsiyonluk, porsiyonluk ? null : Taban(olcu)));
        }

        // Aynı sayfada "100gr İÇİN" makro tablosu ile "7gr İÇİN" etken madde tablosu yan yana durabiliyor (Muscle Pump,
        // Glutamine Prime). Tek tabloda iki ölçü okunmaz: porsiyonunki kalıyor, 100 gramınkinden yalnız sıfırlar, sona.
        return sonuc.Exists(t => t.Porsiyonluk)
            ? [.. sonuc.Where(t => t.Taban is null),
                .. sonuc.Where(t => t.Taban is not null)
                    .Select(t => t with { Satirlar = t.Satirlar.FindAll(s => SifirRegex().IsMatch(s.Value)) })]
            : sonuc;
    }

    private static List<(string Label, string Value)> SatirlariOku(IEnumerable<HtmlNodeCollection> satirlar, int sutun, string birim)
    {
        var sonuc = new List<(string Label, string Value)>();
        void Ekle(string etiket, string deger)
        {
            if (etiket.Length > 0 && deger.Length > 0)
                sonuc.Add((etiket, birim.Length > 0 && CiplakSayiRegex().IsMatch(deger) ? $"{deger} {birim}" : deger));
        }

        foreach (var hucreler in satirlar)
        {
            if (hucreler.Count <= sutun)
                continue;

            var etiketler = SatirlaraBol(hucreler[0]);
            var degerler = SatirlaraBol(hucreler[sutun]);

            // Parça sayıları tutuyorsa besin başına ayrı satır; tutmuyorsa
            // birleşik hâliyle tek satır (yanlış eşleştirme yapma).
            if (etiketler.Count == degerler.Count && etiketler.Count > 1)
            {
                for (var i = 0; i < etiketler.Count; i++)
                    Ekle(etiketler[i], degerler[i]);
            }
            else
            {
                Ekle(string.Join(" ", etiketler).Trim(), string.Join(" ", degerler).Trim());
            }
        }

        return sonuc;
    }

    /// <summary>
    /// Porsiyondaki miktarın sütunu: porsiyonu yazan ilk sütun, yoksa 100 g için olmayan en sağdaki, o da yoksa en
    /// sağdaki.
    /// </summary>
    /// <remarks>
    /// Yüzde ve başlıksız sütunlar aday değil. Yüzde sütunu her zaman "%" demiyor: "BRD*", "1 porsiyon için RA*",
    /// "BRD** / DRV** (100 g)". Yalnız "%" aranınca GNC'de "Vitamin C: %1250", Swiss'te "Protein: %0" yazılmıştı.
    /// Porsiyon sütunu en sağda olmayabilir: "30 g | 100 g", "1 Porsiyon (6 g) | 100 g". Birden çok doz varsa ilki
    /// etiketin temel dozu: "Miktar (3 kapsül) | Miktar (6 kapsül)" (26 Aralık 2026).
    /// </remarks>
    private static int SecilecekSutun(HtmlNodeCollection headerCells)
    {
        var basliklar = headerCells.Select(Metin).Select(ProductAttributeParser.HarfKatla).ToList();
        var adaylar = Enumerable.Range(1, basliklar.Count - 1)
            .Where(i => basliklar[i].Length > 0 && !YuzdeSutunuRegex().IsMatch(basliklar[i]))
            .ToList();
        if (adaylar.Count == 0)
            return basliklar.Count - 1;

        var porsiyon = adaylar.FindIndex(i => PorsiyonSutunuRegex().IsMatch(basliklar[i]));
        if (porsiyon >= 0)
            return adaylar[porsiyon];

        var yuzlukOlmayan = adaylar.FindLastIndex(i => !YuzlukSutunRegex().IsMatch(basliklar[i]));
        return yuzlukOlmayan >= 0 ? adaylar[yuzlukOlmayan] : adaylar[^1];
    }

    private static bool OlcuYaziyor(string baslik)
    {
        var katli = ProductAttributeParser.HarfKatla(baslik);
        return PorsiyonSutunuRegex().IsMatch(katli) || YuzlukSutunRegex().IsMatch(katli);
    }

    private static string? Taban(string olcu)
    {
        var yuzluk = YuzlukSutunRegex().Match(ProductAttributeParser.HarfKatla(olcu));
        return !yuzluk.Success ? null : yuzluk.Groups["birim"].Value == "ml" ? "100 ml" : "100 g";
    }

    /// <summary>
    /// Tablonun kendi satırları, hücre hücre; içindeki başka bir tablonunkiler değil. GNC'nin paket sayfasında dıştaki
    /// yerleşim tablosunun sütunu içteki üç ürünün tablolarına uygulanmış, "100 g için" porsiyon sanılmıştı.
    /// </summary>
    private static List<HtmlNodeCollection> KendiSatirlari(HtmlNode table) =>
        [.. (table.SelectNodes(".//tr") ?? Enumerable.Empty<HtmlNode>())
            .Where(satir => satir.Ancestors("table").First() == table)
            .Select(satir => satir.SelectNodes("./td|./th"))
            .OfType<HtmlNodeCollection>()];

    // "Taurin | 1000mg | **", "L-Karnitin | 2000 mg": etiket sütun başlığı değil, öbür hücreler miktar ya da yıldız.
    // "BCAA | 30 g" porsiyon başlığı da olabilir: gram ve ml tek başına kanıt sayılmıyor.
    private static bool VeriSatiri(HtmlNodeCollection hucreler)
    {
        var metinler = hucreler.Select(Metin).ToList();
        var degerler = metinler.Skip(1).Where(m => m.Trim('*', '-', '–', ' ').Length > 0).ToList();
        return metinler[0].Length > 0
            && !BaslikEtiketiRegex().IsMatch(ProductAttributeParser.HarfKatla(metinler[0]))
            && degerler.All(m => MiktarRegex().IsMatch(m))
            && degerler.Exists(m => !AgirlikRegex().IsMatch(m));
    }

    private static int SonMiktar(HtmlNodeCollection hucreler)
    {
        for (var i = hucreler.Count - 1; i > 0; i--)
        {
            var metin = Metin(hucreler[i]);
            if (!metin.Contains('%') && MiktarRegex().IsMatch(metin))
                return i;
        }

        return hucreler.Count - 1;
    }

    private static string Metin(HtmlNode hucre) =>
        BoslukRegex().Replace(HtmlEntity.DeEntitize(hucre.InnerText) ?? "", " ").Trim();

    // Aşağıdaki beş kalıp HarfKatla'dan geçmiş metne uygulanıyor ("ı" da "i").
    [GeneratedRegex(@"%|\b(?:brd|drv|rda|ra|ri|nrv|dv|gd)\b|günlük (?:değer|referans|ihtiyaç)|referans")]
    private static partial Regex YuzdeSutunuRegex();

    [GeneratedRegex(
        @"porsiyon|servis|serving|ölçek|kapsül|tablet|[şs]a[şs]e|softjel|softgel|kaşi[ğg]i|damla|ampul"
        + @"|(?<![\d.,])(?!100\s*[gm])\d+(?:[.,]\d+)?\s*(?:gram|gr|g|ml)\b")]
    private static partial Regex PorsiyonSutunuRegex();

    [GeneratedRegex(@"(?<![\d.,])100\s*(?<birim>gram|gr|g|ml)\b")]
    private static partial Regex YuzlukSutunRegex();

    [GeneratedRegex(@"^(?:etken madde|içerik|bileşen|besin)")]
    private static partial Regex BesinBasligiRegex();

    [GeneratedRegex(@"besin|enerji ve|ö[ğg]e|amino ?asit(?:ler)?$|amino ?asitler|bileşen|etken|içeri[kğ]|içindekiler|değer|madde|miktar|vitaminler|mineraller|profil|ürün")]
    private static partial Regex BaslikEtiketiRegex();

    // Hücrenin tamamı miktar: "290 mg", "%62", "0.0g", "29,6/kcal", "580kj/140kcal". "30 g için" değil.
    [GeneratedRegex(@"^[<>~≤]?\s*%?\s*\d[\d.,]*\s*/?\s*(?:mg|mcg|µg|μg|gram|gr|g|ml|iu|kcal|kj|%)?(?:\s*/\s*\d[\d.,]*\s*(?:kcal|kj))?\s*\**$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MiktarRegex();

    [GeneratedRegex(@"^\d[\d.,]*\s*(?:gram|gr|g|ml)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AgirlikRegex();

    // "0gr", "0KJ / 0 kcal", "0kj/kcal".
    [GeneratedRegex(@"^[^1-9]*0[^1-9]*$")]
    private static partial Regex SifirRegex();

    [GeneratedRegex(@"\(\s*(?<birim>mg|mcg|µg|μg|g|ml)\s*\)$")]
    private static partial Regex BaslikBirimiRegex();

    [GeneratedRegex(@"^\d[\d.,]*$")]
    private static partial Regex CiplakSayiRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex BoslukRegex();

    /// <summary>Hücreyi &lt;br&gt; sınırlarından parçalara ayırır.</summary>
    private static List<string> SatirlaraBol(HtmlNode cell)
    {
        var parcalar = new List<string>();
        var tampon = new System.Text.StringBuilder();

        void Bitir()
        {
            var metin = HtmlEntity.DeEntitize(tampon.ToString()).Trim();
            if (metin.Length > 0)
                parcalar.Add(metin);
            tampon.Clear();
        }

        foreach (var node in cell.DescendantsAndSelf())
        {
            if (node.Name == "br")
                Bitir();
            else if (node.NodeType == HtmlNodeType.Text)
                tampon.Append(node.InnerText);
        }

        Bitir();
        return parcalar;
    }

    // SSN besin değerini HTML <table> olarak değil, tek bir açıklama
    // paragrafının içinde "<strong>Etiket</strong> — değer<br>" satırları
    // olarak veriyor (gerçek bir ürün sayfasında doğrulandı). "—" öncesi
    // <strong> metni etiket, sonrası bir sonraki <strong>/<br>'a kadarki
    // metin değer.
    public static IEnumerable<(string Label, string Value)> FromLabelDashValuePattern(HtmlNode container)
    {
        var yuzluk = YuzGramAminoBasligi(container);
        foreach (var strong in container.SelectNodes(".//strong") ?? Enumerable.Empty<HtmlNode>())
        {
            // "— Şekerler" gibi alt kalem etiketlerindeki öndeki tireyi de temizliyoruz.
            var label = HtmlEntity.DeEntitize(strong.InnerText).TrimStart(' ', '—', '-').Trim();
            if (label.Length == 0 || (strong.StreamPosition > yuzluk && AminoAsitMi(label)))
                continue;

            // <strong> etiketinden sonraki, aynı satırdaki metni (bir sonraki
            // <br>/<strong>'a kadar) topluyor.
            var value = new System.Text.StringBuilder();
            for (var sibling = strong.NextSibling; sibling is not null; sibling = sibling.NextSibling)
            {
                if (sibling.Name is "br" or "strong")
                    break;
                value.Append(HtmlEntity.DeEntitize(sibling.InnerText ?? sibling.OuterHtml));
            }

            // Aynı satırda birden çok besin "24 g · BCAA — 5,4 g" diye ayrılıyor; ayraç değerin sonunda kalmasın.
            var valueText = value.ToString().TrimStart(' ', '—', '-', ':').TrimEnd().TrimEnd('·').Trim();
            if (valueText.Length > 0)
                yield return (label, valueText);
        }
    }

    /// <summary>
    /// "AMİNO ASİT PROFİLİ (100 g peyniraltı suyu proteininde)" (SSN), "AMİNOASİT PROFİLİ (100g için).." (BigJoy)
    /// başlığının sayfadaki yeri; başlık yoksa null.
    /// </summary>
    /// <remarks>
    /// Bölüm porsiyon tablosunun hemen altında ama sayılar 100 gram proteinin dağılımı: 19 g proteinli porsiyonda
    /// "L-lösin 11 g" görünüyordu (28 Aralık 2026, 7 ürün). Miktar yazmayan "Amino Asit Profili" başlığında (Torq,
    /// Grizzone) değerler porsiyonun, onlar tabloda kalıyor. Yalnız amino asit satırları atılıyor: başlığın altında
    /// başka bir besin satırı varsa o yine okunuyor.
    /// </remarks>
    private static int? YuzGramAminoBasligi(HtmlNode container) =>
        container.Descendants()
            .Where(n => n.NodeType == HtmlNodeType.Text && n.ParentNode?.Name is not ("script" or "style"))
            .FirstOrDefault(n => YuzGramAminoRegex().IsMatch(ProductAttributeParser.HarfKatla(HtmlEntity.DeEntitize(n.InnerText).Trim())))
            ?.StreamPosition;

    private static bool AminoAsitMi(string etiket) => AminoAsitRegex().IsMatch(ProductAttributeParser.HarfKatla(etiket));

    [GeneratedRegex(@"^amino\s*asit profili\s*\(\s*100\s*gr?\b")]
    private static partial Regex YuzGramAminoRegex();

    [GeneratedRegex(@"^(?:l\s*-\s*)?(?:alanin|arjinin|aspartik|sistin|sistein|glutamik|glisin|histidin|izolösin|lösin|lizin|metiyonin|fenilalanin|prolin|serin|treonin|triptofan|tirozin|valin)")]
    private static partial Regex AminoAsitRegex();
}
