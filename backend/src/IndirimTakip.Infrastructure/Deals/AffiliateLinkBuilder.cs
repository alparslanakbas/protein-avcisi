namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// Markaların ortaklık programı ayarları. Kodlar yapılandırmadan (VM'deki
/// .env) geliyor, repoya girmiyor: hesaba bağlı bilgiler.
/// Örnek: Affiliate__TrackingCodes__Hardline=765c5a13e1
/// </summary>
public sealed class AffiliateOptions
{
    /// <summary>Marka adı -> takip kodu. Marka adı büyük/küçük harfe duyarsız eşleşir.</summary>
    public Dictionary<string, string> TrackingCodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Takip parametresinin adı. Hardline mağazasını 23 Aralık 2026'da yeniledi, yeni ortaklık paneli
    /// bağlantıyı "ref" ile veriyor. OpenCart'tan kalma "tracking" 25 Aralık'ta hâlâ sayılıyordu (panelin
    /// sayacıyla ölçüldü), ama panelde artık geçmeyen bir ad haber verilmeden kapanabilir.
    /// </summary>
    public string ParameterName { get; set; } = VarsayilanParametre;

    internal const string VarsayilanParametre = "ref";

    /// <summary>
    /// ReklamAction (ReklamStore) ağındaki yayıncı kimliğimiz (aff_id). Boşsa ağ bağlantısı kurulmaz, bayi
    /// adresi olduğu gibi kalır. Örnek: Affiliate__ReklamActionAffiliateId=12345
    /// </summary>
    public string? ReklamActionAffiliateId { get; set; }
}

/// <summary>
/// Ürünün mağaza adresine kaynağımızı (utm) ve varsa markanın ortaklık takip kodunu ekler.
/// </summary>
public static class AffiliateLinkBuilder
{
    /// <summary>
    /// ReklamAction'daki bayi teklifleri: mağaza alan adı (www'suz) -> teklif kimliği. Ağın izni 30 Kasım 2026'da
    /// yazılı geldi (teklif sayfası "Fiyat Karşılaştırma"yı yasak gösteriyor, ağ direktörü fiyat karşılaştırma
    /// sitesinde kullanılabileceğini yazdı). Komisyon %5, çerez 1 saat.
    /// </summary>
    private static readonly Dictionary<string, int> ReklamActionTeklifleri = new(StringComparer.OrdinalIgnoreCase)
    {
        ["supplementler.com"] = 60810,
    };

    /// <summary>
    /// Mağazanın kendi analizinde trafiğimizin görünmesi için eklenen parametreler (24 Aralık; markalarla
    /// iş birliği konuşulurken gönderdiğimiz tıklamayı kendi panellerinde görsünler).
    /// </summary>
    /// <remarks>
    /// <c>utm_medium</c> süs değil: Google Analytics yalnız <c>utm_source</c> gördüğünde ziyareti "referral"
    /// kanalından çıkarıp "Unassigned"a yazıyor; etiketsiz bağlantıdan daha kötü görünürdük.
    /// </remarks>
    private static readonly (string Ad, string Deger)[] Kaynak =
        [("utm_source", "proteinavcisi"), ("utm_medium", "referral")];

    /// <summary>
    /// Mağaza adresini tıklanacak hale getirir: kod tanımlıysa markanın takip parametresi, her adreste
    /// <see cref="Kaynak"/>. Ağdaki bir bayinin adresi ağın bağlantısıyla sarılır ve başka hiçbir şey
    /// eklenmez (marka kodundan önce: bayide markanın kodu geçmez, UTM'leri de ağ istiyor). Mutlak http(s)
    /// adresi olmayan her şeye dokunulmaz — yönlendirmenin çalışması, takip edilmesinden önce gelir.
    /// </summary>
    public static string Apply(string url, string? brandName, AffiliateOptions options)
    {
        if (AgBaglantisi(url, options) is { } ag)
            return ag;

        if (!HttpAdresi(url, out var adres))
            return url;

        if (!string.IsNullOrWhiteSpace(brandName) && options.TrackingCodes is not null &&
            options.TrackingCodes.TryGetValue(brandName, out var code) && !string.IsNullOrWhiteSpace(code) &&
            KendiMagazasi(adres, brandName))
        {
            url = ParametreEkle(url, string.IsNullOrWhiteSpace(options.ParameterName) ? AffiliateOptions.VarsayilanParametre : options.ParameterName, code);
        }

        // Adres kendi kaynak etiketini taşıyorsa karışılmıyor: onun kaynağı bizim türümüzle yan yana yanlış okunurdu.
        if (ParametreVar(url, Kaynak[0].Ad))
            return url;
        foreach (var (ad, deger) in Kaynak)
            url = ParametreEkle(url, ad, deger);
        return url;
    }

    /// <summary>
    /// Markanın kodu yalnız kendi mağazasında geçer. Önceden bayideki Hardline ürünlerine de ekleniyordu;
    /// "ref" yaygın bir ad, başka bir mağaza onu kendi ortaklık kodu sanabilir.
    /// </summary>
    private static bool KendiMagazasi(Uri adres, string marka) =>
        adres.Host.Contains(marka.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sorgu parametresini ekler; adreste aynı adla bir parametre varsa dokunmaz (mağaza tarafında
    /// hangisinin okunacağı belirsiz olurdu).
    /// </summary>
    private static string ParametreEkle(string url, string ad, string deger)
    {
        if (ParametreVar(url, ad))
            return url;

        // Adreste sorgu dizesi varsa & ile, yoksa ? ile eklenmeli; yanlış
        // ayraç linki tamamen bozar. Bağlantı çapası (#) varsa parametre
        // ondan ÖNCE gelmeli, yoksa sunucu parametreyi hiç görmez.
        var fragmentIndex = url.IndexOf('#');
        var basePart = fragmentIndex >= 0 ? url[..fragmentIndex] : url;
        var fragment = fragmentIndex >= 0 ? url[fragmentIndex..] : string.Empty;

        var separator = basePart.Contains('?') ? '&' : '?';
        return $"{basePart}{separator}{Uri.EscapeDataString(ad)}={Uri.EscapeDataString(deger)}{fragment}";
    }

    private static bool ParametreVar(string url, string ad) =>
        url.Contains($"?{ad}=", StringComparison.OrdinalIgnoreCase) ||
        url.Contains($"&{ad}=", StringComparison.OrdinalIgnoreCase);

    /// <summary>Şema kontrolü gerekli: Linux'ta "/urun" mutlak bir file:// adresi olarak ayrıştırılıyor.</summary>
    private static bool HttpAdresi(string url, out Uri uri) =>
        Uri.TryCreate(url, UriKind.Absolute, out uri!) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    /// <summary>
    /// ReklamAction deep link'i: panelin teklif sayfasındaki "Add Deep Link" aracının ürettiği biçimin aynısı
    /// (30 Kasım 2026, teklif 60810): <c>https://ad.reklm.com/aff_c?offer_id=…&amp;aff_id=…&amp;url=…</c>. Hedef adrese
    /// reklamverenin istediği UTM'ler ve ağın tıklama anında doldurduğu <c>{affiliate_id}</c>,
    /// <c>{transaction_id}</c> yer tutucuları ekleniyor; yer tutucuların süslü parantezleri panelde olduğu gibi
    /// kodlanmadan kalıyor. Ağda olmayan adres ya da tanımsız yayıncı kimliğinde null.
    /// </summary>
    private static string? AgBaglantisi(string url, AffiliateOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ReklamActionAffiliateId) || !HttpAdresi(url, out var uri))
            return null;
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        if (!ReklamActionTeklifleri.TryGetValue(host, out var teklif))
            return null;

        var fragmentIndex = url.IndexOf('#');
        var basePart = fragmentIndex >= 0 ? url[..fragmentIndex] : url;
        var fragment = fragmentIndex >= 0 ? url[fragmentIndex..] : string.Empty;
        var hedef = $"{basePart}{(basePart.Contains('?') ? '&' : '?')}utm_source=reklamaction&utm_medium=affiliate" +
                    $"&utm_campaign={{affiliate_id}}&transaction_id={{transaction_id}}{fragment}";
        var kodlu = Uri.EscapeDataString(hedef).Replace("%7B", "{").Replace("%7D", "}");
        return $"https://ad.reklm.com/aff_c?offer_id={teklif}&aff_id={Uri.EscapeDataString(options.ReklamActionAffiliateId.Trim())}&url={kodlu}";
    }

    /// <summary>
    /// Adresi Location başlığının taşıyabileceği hale getirir: yalnız ASCII, dışındaki harfler (ü, ş,
    /// ı...) UTF-8 yüzde kodlamasıyla. Mutlak http(s) adresi olmayan her şey olduğu gibi döner.
    /// </summary>
    /// <remarks>
    /// Kestrel ASCII dışı karakterli başlığı reddediyor, yönlendirme 500 ile düşüyordu. 3 Kasım 2026'da
    /// 242 ürünün mağaza adresinde böyle bir harf vardı (209'u Provitamin, ör. "...-90-kapsül"):
    /// "Mağazaya git" bunların hepsinde çalışmıyordu. Şema kontrolü süs değil: Linux'ta "/urun" mutlak
    /// bir file:// adresi olarak ayrıştırılıyor (WheyProof'un CI'ı yakaladı; Windows'ta olmuyor).
    /// Zaten yalnız yazdırılabilir ASCII olan adres olduğu gibi geçiyor: AbsoluteUri ağ bağlantısındaki
    /// {affiliate_id} yer tutucularını %7B…%7D'ye çeviriyordu (30 Kasım, testle ölçüldü).
    /// </remarks>
    public static string ToLocation(string url) =>
        !url.AsSpan().ContainsAnyExceptInRange('!', '~')
            ? url
            : HttpAdresi(url, out var uri)
                ? uri.AbsoluteUri
                : url;
}
