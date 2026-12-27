using System.Text.RegularExpressions;
using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Images;
using IndirimTakip.Infrastructure.Scraping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IndirimTakip.Infrastructure.Deals;



// GetDealsAsync/GetProductByIdAsync/GetDealsByIdsAsync'in ortak DealDto'ya
// çevirme mantığı (indirim yüzdesi vb.) burada tek yerde toplanıyor. ÖNEMLİ:
// bu record sadece materialize edildikten (ToListAsync/FirstOrDefaultAsync)
// SONRA, bellek içinde kuruluyor — EF Core'un SQL'e çevirmesi gereken bir
// projeksiyonun parçası DEĞİL. İlk halinde "Latest" iç içe ayrı bir record
// (PricePointRow) olarak doğrudan sorgu projeksiyonunda kuruluyordu; sonraki
// .Where() filtreleri o iç içe record'un alanlarına (r.Latest!.Price vb.)
// eriştiğinde EF Core "could not be translated" hatasıyla 500 dönüyordu
// (canlıda yakalandı). Çözüm: sorgu tarafında filtreleme/sıralama düz bir
// anonim tip + PriceHistory ENTITY'si (Latest) üzerinden yapılıyor — EF
// Core'un native desteklediği bir kalıp — DealRow'a çevirme işi listeye
// dönüştükten sonra yapılıyor.
internal sealed record DealRow(Product Product, string BrandName, PriceHistory Latest, decimal ReferencePrice, decimal ThirtyDayLowPrice);

public partial class DealsQueryService(
    AppDbContext db,
    IOptions<AffiliateOptions> affiliateOptions,
    ProductImageOptions gorselAyarlari)
{
    private string gorselTabanAdresi => gorselAyarlari.TabanAdres;

    // Markalar kendi sitelerinde bir ürünün SKU/URL'sini değiştirdiğinde
    // scraper eski kaydı bir daha bulamıyor, PriceHistory eklenmesi duruyor
    // — ama Product kaydı fiyat geçmişini kaybetmemek için veritabanında
    // kalmaya devam ediyor (bkz. ScrapeIngestionService, bilinçli bir karar).
    // Tüm markalar 6 saatte bir tarandığı için bu süreden çok daha uzun
    // (48 saat, ~2 kat güvenlik payı) hiç güncellenmemiş bir ürün gerçekten
    // artık markanın feed'inde yoktur — kullanıcıya "aktif takip ediliyor"
    // gibi görünen ama aslında donmuş bir kart göstermemek için liste/
    // istatistik sorgularından gizleniyor. Veri SİLİNMİYOR: doğrudan ürün
    // linki (GetProductByIdAsync) ve favoriler (GetDealsByIdsAsync) hâlâ
    // erişilebilir — kullanıcı zaten bildiği/favorilediği bir ürünün
    // "artık güncellenmiyor" bilgisini saklamak yanıltıcı olurdu.
    internal static readonly TimeSpan StaleThreshold = TimeSpan.FromHours(48);

    /// <summary>
    /// Satıcı filtresinde "markanın kendi sitesinden satılanlar" seçeneğini
    /// temsil eden etiket. Veritabanında bu durum Seller = NULL ile tutuluyor;
    /// null bir filtre değeri olarak taşınamadığı için adlandırılmış bir
    /// etikete çevriliyor. Hem filtre listesinde hem sorguda aynı sabit
    /// kullanılıyor ki ikisi birbirinden kaymasın.
    /// </summary>
    public const string BrandDirectSellerLabel = "Markanın kendi sitesi";

    /// <summary>
    /// Bayilerin TAMAMI için tek etiket.
    ///
    /// Filtre bilinçli olarak satıcı satıcı listelenmiyor: kullanıcının sorduğu
    /// soru "bu ürünü markadan mı bayiden mi alıyorum" — hangi bayi olduğu
    /// ürünün kendi satırında zaten yazıyor. Her bayi ayrı seçenek olsaydı
    /// kaynak ekledikçe liste uzayacak ve seçim bir tercihten çok bir envanter
    /// taramasına dönüşecekti.
    /// </summary>
    public const string DealerSellerLabel = "Bayiden satılanlar";

    // Vitrine girmek için gereken en düşük ortalama. Amaç "beğenilen ürünler"
    // göstermek; 3,2 ortalamalı bir ürünü öne çıkarmak bandın anlamını bozardı.
    private const decimal MinimumRatingValue = 4.0m;

    /// <summary>
    /// Arama metnini veritabanındaki `lower()` ile AYNI sonuca indirger.
    ///
    /// Neden gerekli: Postgres `lower('İ')` ve `lower('I')` için "i" üretiyor
    /// (ölçüldü), ama .NET tarafında `ToLower()` invariant kültürde `İ`'yi HİÇ
    /// küçültmüyor — "VİTAMİN" araması "vİtamİn" olup veritabanındaki
    /// "vitamin" ile asla eşleşmiyordu. Canlıda ölçüldü: "vitamin" 260 sonuç,
    /// "VİTAMİN" 0. Büyük harfle yazmak mobilde çok yaygın.
    ///
    /// Noktasız `ı` da `i`'ye katlanıyor ki "fıstık" araması hem "FISTIK"
    /// (Postgres bunu "fistik" yapıyor) hem "Fıstık" ürünlerini bulsun —
    /// alan tarafında da aynı katlama uygulanıyor (bkz. ApplyTermFilter).
    /// </summary>
    internal static string NormalizeSearchText(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().Replace('İ', 'i').Replace('I', 'i').Replace('ı', 'i').ToLowerInvariant();

    /// <summary>
    /// Yazılanı ürün adında aranacak kelimelere böler. Her kelime bir alanda geçmek zorunda olduğu için kenardaki noktalama
    /// ve gram yazımı aramayı boşa düşürüyordu: ad "300g", boy "300 Gr" iken "arginine powder 300 gr." hiçbir şey bulmuyordu.
    /// Kilo olduğu gibi kalıyor: "5kg" yalnız 5'e inerse içinde 5 geçen her ürün gelir.
    /// </summary>
    internal static string[] AramaKelimeleri(string arama)
    {
        var yazilan = arama.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kelimeler = yazilan
            .Select(k => GramliSayi().Replace(k.Trim(AramaNoktalamasi), "$1"))
            .Where(k => k is not ("" or "g" or "gr" or "gram"))
            .Distinct()
            .ToArray();
        return kelimeler.Length > 0 ? kelimeler : yazilan;
    }

    private static readonly char[] AramaNoktalamasi = [.. ".,;:()[]/|\"'!?-&"];

    [GeneratedRegex(@"^(\d{2,})(?:g|gr|gram|mg|ml)$")]
    private static partial Regex GramliSayi();

    public async Task<PagedResult<DealDto>> GetDealsAsync(
        int referenceWindowDays,
        string[]? brands,
        string[]? categories,
        string[]? sellers,
        string? search,
        decimal? minPrice,
        decimal? maxPrice,
        bool onlyDiscounted,
        bool onlyStoreDiscounted,
        string? sortBy,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default,
        // Marka SAYFALARI için: markanın kendi mağazasını öne al.
        //
        // Kural şu: bir markanın kendi sitesinden gelen GÜNCEL ürünü varsa marka
        // sayfasında yalnızca onlar gösterilir — bayideki kopyası aynı sayfada
        // yan yana durup ürünü iki kez listelemez. Yoksa süzgeç uygulanmaz:
        // yalnız bayiden gelen ~25 markanın (Olimp, Multipower, Grenade...) ve
        // mağazası bayatlamış markanın (WheyProof'ta Kaged, 17 Kasım) sayfası
        // tamamen boşalırdı.
        //
        // Yalnızca marka sayfası gönderiyor; ana sayfadaki marka filtresi
        // bunu KULLANMIYOR, orada marka ve satıcı filtreleri birbirinden
        // bağımsız çalışmalı.
        bool preferBrandStore = false,
        // Arama terimini eşanlamlılarıyla genişletmek, kategori SERBEST
        // olduğunda faydalı ("kreatin" yazan "creatine" ürünlerini de
        // bulsun). Ama kategori zaten sabitlenmişse tam tersi etki yapıyor:
        // hesaplayıcı tablosunda "collagen" araması, "collagen" protein-tozu
        // kategorisinin anahtar kelimelerinden biri olduğu için TÜM protein
        // tozlarını döndürüyordu. O yüzden orada kapatılabiliyor.
        bool expandSearchSynonyms = true)
    {
        var referenceSince = DateTimeOffset.UtcNow.AddDays(-referenceWindowDays);
        var staleSince = DateTimeOffset.UtcNow.Subtract(StaleThreshold);

        // ÖNCEDEN HESAPLANMIŞ ÖZET vs CANLI HESAP.
        //
        // Bu sorgu 2713 ürünün HER BİRİ için PriceHistories üzerinde 6-8
        // korelasyonlu alt sorgu çalıştırıyordu; isteğin %97,7'si burada
        // geçiyordu (COUNT 654 ms + veri sorgusu 1.437 ms, C# tarafı 49 ms).
        // Aynı değerler artık her taramadan sonra tek küme sorgusuyla ürüne
        // yazılıyor (PriceSummaryRefresher).
        //
        // Özet SABİT 30 günlük pencere için hesaplanıyor. Çağıran farklı bir
        // pencere isterse (days=7, days=90) ESKİ CANLI HESAP kullanılıyor —
        // o yol bilinçli olarak duruyor, silinmedi. Böylece hızlanma yalnızca
        // varsayılan ve fiilen tek kullanılan pencerede geçerli, diğer
        // pencerelerde davranış birebir aynı kalıyor.
        var ozetiKullan = referenceWindowDays == PriceSummaryRefresher.WindowDays;

        // İki dal AYNI şekle projekte ediliyor; aşağıdaki tüm süzgeç ve
        // sıralama mantığı hangi dalın seçildiğini bilmiyor.
        var query = (ozetiKullan
            ? from p in db.Products
              join b in db.Brands on p.BrandId equals b.Id
              where b.IsActive
              select new
              {
                  Product = p,
                  BrandName = b.Name,
                  LatestPrice = p.LatestPrice,
                  LatestStoreOldPrice = p.LatestStoreOldPrice,
                  LatestScrapedAt = p.LatestScrapedAt,
                  ReferencePrice = p.ReferencePrice30,
                  ThirtyDayLowPrice = p.LowestPrice30,
              }
            : from p in db.Products
              join b in db.Brands on p.BrandId equals b.Id
              where b.IsActive
              select new
              {
                  Product = p,
                  BrandName = b.Name,
                  LatestPrice = (decimal?)p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.Price).FirstOrDefault(),
                  LatestStoreOldPrice = p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.StoreOldPrice).FirstOrDefault(),
                  LatestScrapedAt = (DateTimeOffset?)p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.ScrapedAt).FirstOrDefault(),
                  ReferencePrice = p.PriceHistories
                      .Where(ph => ph.ScrapedAt >= referenceSince)
                      .Max(ph => (decimal?)ph.Price),
                  ThirtyDayLowPrice = p.PriceHistories
                      .Where(ph => ph.ScrapedAt >= referenceSince)
                      .Min(ph => (decimal?)ph.Price),
              }).AsNoTracking();

        // Donmuş/hayalet ürünleri gizle — bkz. StaleThreshold üzerindeki yorum.
        query = query.Where(r => r.LatestScrapedAt != null && r.LatestScrapedAt >= staleSince);

        if (brands is { Length: > 0 })
            query = query.Where(r => brands.Contains(r.BrandName));

        // Tek bir marka hedeflenmişse ve çağıran satıcıyı ayrıca belirtmemişse,
        // markanın kendi mağazası önceliklidir (bkz. preferBrandStore).
        if (preferBrandStore && brands is { Length: 1 } && sellers is null or { Length: 0 })
        {
            var hedefMarka = brands[0];
            var kendiUrunuVar = await db.Products
                .AsNoTracking()
                .AnyAsync(p => p.Seller == null && p.Brand!.Name == hedefMarka && p.LatestScrapedAt >= staleSince, cancellationToken);

            if (kendiUrunuVar)
                query = query.Where(r => r.Product.Seller == null);
        }

        if (sellers is { Length: > 0 })
        {
            // "Markanın kendi sitesi" veritabanında NULL olarak duruyor, bu
            // yüzden koşullar ayrı ayrı kuruluyor.
            var markaDirekt = sellers.Contains(BrandDirectSellerLabel);
            var tumBayiler = sellers.Contains(DealerSellerLabel);
            // Belirli bir bayi adı hâlâ kabul ediliyor: arayüz artık böyle bir
            // seçenek sunmuyor ama /api/deals herkese açık ve eski bağlantılar
            // (sellers=protein7.com) çalışmaya devam etmeli.
            var belirliBayiler = sellers
                .Where(x => x != BrandDirectSellerLabel && x != DealerSellerLabel)
                .ToArray();
            query = query.Where(r =>
                (markaDirekt && r.Product.Seller == null)
                || (tumBayiler && r.Product.Seller != null)
                || (belirliBayiler.Length > 0 && r.Product.Seller != null && belirliBayiler.Contains(r.Product.Seller)));
        }

        if (categories is { Length: > 0 })
            query = query.Where(r => r.Product.Category != null && categories.Contains(r.Product.Category));

        // Verilen terimlerden EN AZ BİRİ ürünün alanlarından birinde geçiyorsa
        // satırı tutar. Birden çok kez çağrılırsa koşullar AND'lenir — kelime
        // bazlı arama tam olarak buna dayanıyor.
        //
        // Yerel fonksiyon, çünkü `query` isimsiz bir tip üzerinde duruyor ve
        // statik bir yardımcıya parametre olarak geçirilemiyor.
        void TerimleriUygula(string[] terimler)
        {
            // Alan tarafında da `ı` -> `i` katlanıyor; Postgres'in lower()'ı
            // İ/I'yı zaten "i" yapıyor ama noktasız ı'yı olduğu gibi bırakıyor.
            // Kategori "protein-tozu" gibi tire'li saklanıyor; "protein tozu"
            // araması da eşleşsin diye tire boşluğa çevriliyor.
            query = query.Where(r =>
                terimler.Any(t => r.Product.Name.ToLower().Replace("ı", "i").Contains(t)) ||
                terimler.Any(t => r.BrandName.ToLower().Replace("ı", "i").Contains(t)) ||
                (r.Product.Category != null && terimler.Any(t => r.Product.Category.Replace("-", " ").ToLower().Replace("ı", "i").Contains(t))) ||
                (r.Product.Size != null && terimler.Any(t => r.Product.Size.ToLower().Replace("ı", "i").Contains(t))) ||
                (r.Product.Flavor != null && terimler.Any(t => r.Product.Flavor.ToLower().Replace("ı", "i").Contains(t))));
        }

        var searchTerm = NormalizeSearchText(search);
        // Aşağıdaki relevance sıralamasında da kullanılıyor (bkz. orderedQuery
        // öncesi) — bu yüzden if bloğunun dışında, boş dizi varsayılanıyla
        // tanımlı.
        string[] searchTerms = [];
        if (!string.IsNullOrEmpty(searchTerm))
        {
            // "kreatin" yazınca "creatine" geçen ürünleri de bulsun diye
            // (ve tersi) eşanlamlı terimlerle arama terimini genişletiyoruz
            // — kategori sabitlenmiş çağrılarda bu kapatılıyor, bkz.
            // expandSearchSynonyms üzerindeki açıklama.
            var synonyms = expandSearchSynonyms
                ? ProductAttributeParser.GetSearchSynonyms(searchTerm)
                : [];

            if (synonyms.Count > 0)
            {
                // Yazılan ifadenin KENDİSİ bilinen bir eşanlamlı grubuysa
                // (tek kelimeli "kreatin" ya da çok kelimeli "yag yakici",
                // "pre workout") tüm ifadeyle aranır. Kelimelere bölmek burada
                // GERİLEME olurdu: "yag yakici" grubunun karşılığı "thermo"/
                // "burner"dır, tek tek "yag" ve "yakici" hiçbir üründe geçmez.
                searchTerms = synonyms.Append(searchTerm).Select(NormalizeSearchText).Distinct().ToArray();
                TerimleriUygula(searchTerms);
            }
            else
            {
                // Bilinen bir grup değilse KELİMELERE BÖL: her kelime en az bir
                // alanda geçmeli (kelimeler arası AND, alanlar arası OR).
                //
                // Eskiden yazılan metnin TAMAMI tek parça aranıyordu ve bu,
                // kullanıcının en doğal arama biçimini tamamen kırıyordu:
                // "Torq Protein" hiçbir şey bulmuyordu çünkü ürün adında
                // "Torq", marka adında "Protein" geçmiyor — hiçbir ALAN tek
                // başına ifadenin tamamını içermiyor. Canlıda ölçüldü:
                // 1974 ürünün 803'ünün (%41) adında markası geçmiyor, yani
                // Hardline/West/ProteinOcean/Torq/BigJoy ürünleri "marka +
                // ürün" yazan kullanıcıya hiç çıkmıyordu.
                foreach (var kelime in AramaKelimeleri(searchTerm))
                {
                    var kelimeEsanlamlari = expandSearchSynonyms
                        ? ProductAttributeParser.GetSearchSynonyms(kelime)
                        : [];
                    var terimler = kelimeEsanlamlari.Count > 0
                        ? kelimeEsanlamlari.Append(kelime).Select(NormalizeSearchText).Distinct().ToArray()
                        : [kelime];

                    TerimleriUygula(terimler);
                }

                // Sıralama tüm ifadeye göre: adında ifadenin tamamı geçen ürün
                // üstte kalmalı.
                searchTerms = [searchTerm];
            }
        }

        query = query.Where(r => r.LatestPrice != null && r.ReferencePrice != null);

        if (onlyDiscounted)
            query = query.Where(r => r.LatestPrice < r.ReferencePrice);

        if (onlyStoreDiscounted)
            query = query.Where(r => r.LatestStoreOldPrice != null && r.LatestStoreOldPrice > r.LatestPrice);

        if (minPrice is not null)
            query = query.Where(r => r.LatestPrice >= minPrice);

        if (maxPrice is not null)
            query = query.Where(r => r.LatestPrice <= maxPrice);

        // Servis başı sıralama SQL'e çevrilemiyor (paket ağırlığı metinden okunuyor): süzgeçlerden geçenlerin TAMAMI
        // küçük satırlar hâlinde belleğe alınıp orada sıralanıyor, tam satırlar yalnız istenen sayfa için yükleniyor.
        // Bu bir değer sıralaması; arama yalnız süzüyor, alaka sırası karışmıyor (bkz. DealsQueryService.Deger.cs).
        List<int>? degerSirasi = null;
        if (sortBy == ServisBasinaSirala)
        {
            var adaylar = await query
                .Select(r => new DegerAdayi(
                    r.Product.Id, r.BrandName, r.Product.Name, r.Product.Category, r.Product.Size,
                    r.Product.ServingSizeGrams, r.Product.ServingsPerPackage, r.Product.ProteinPerServingGrams,
                    r.LatestPrice!.Value, r.Product.InStock))
                .ToListAsync(cancellationToken);
            degerSirasi = ServisFiyatinaGoreSirala(adaylar).Select(a => a.Id).ToList();
            var sayfadakiler = degerSirasi.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            query = query.Where(r => sayfadakiler.Contains(r.Product.Id));
        }

        var totalCount = degerSirasi?.Count ?? await query.CountAsync(cancellationToken);

        // Arama varsa önce ALAKA DÜZEYİNE göre sırala — "magnezyum" araması
        // hem "MAGNESIUM COMPLEX" (sadece o bileşen) hem "vitamin" kategorisinin
        // TÜM eşanlamlı grubu (omega, biotin, coenzyme...) üzerinden bulunan
        // alakasız ürünleri getiriyordu; ikincisi indirim oranına göre üstte
        // çıkıp kullanıcının asıl aradığı ürünü gizleyebiliyordu (kullanıcı geri
        // bildirimi). ÖNEMLİ: karşılaştırma sadece kullanıcının yazdığı ham
        // `searchTerm` ile DEĞİL, tüm `searchTerms` (eşanlamlılar dahil) ile
        // yapılıyor — aksi halde "magnezyum" (Türkçe) hiçbir zaman "magnesium"
        // (İngilizce ürün adı) ile tam/başlangıç eşleşmesi kuramazdı, ürün her
        // zaman en düşük öncelik grubunda kalırdı (bu, ilk turda yaşanan bir
        // bug'dı — deploy sonrası production'da bulundu). Öncelik: tam eşleşme
        // > isimle başlama > isimde geçme (bu üçü de kendi içinde en KISA/
        // spesifik isme göre); arama yoksa bu sıralama no-op.
        //
        // Yalnız ziyaretçi sıralama SEÇMEDİYSE. Ad uzunluğu neredeyse her ürünü ayırdığı için arkasından gelen seçim
        // hiç etki etmiyordu: "kreatin" aramasında artan ve azalan fiyat aynı listeyi veriyordu (25 Aralık, canlıda
        // ölçüldü). Aramaya uyan her ürün aranan sözü bir alanında taşıyor, seçilen sırada öne geçirilecek olan yok.
        //
        // Aynı yerde satışta olmayanlar da sona iniyor (aramada kendi alaka grubunun sonuna): sırayı biz seçtiğimizde
        // liste bir öneri, tükenmiş ürünün indirimi kimsenin işine yaramıyor. Ziyaretçinin seçtiği sıraya dokunulmuyor.
        var relevanceOrdered = searchTerms.Length > 0
            ? query
                .OrderBy(r =>
                    searchTerms.Any(t => r.Product.Name.ToLower().Replace("ı", "i") == t) ? 0
                    : searchTerms.Any(t => r.Product.Name.ToLower().Replace("ı", "i").StartsWith(t)) ? 1
                    : searchTerms.Any(t => r.Product.Name.ToLower().Replace("ı", "i").Contains(t)) ? 2
                    : 3)
                .ThenBy(r => r.Product.InStock == false)
                .ThenBy(r => r.Product.Name.Length)
            : query.OrderBy(r => r.Product.InStock == false);

        // Kullanıcı bir sıralama seçtiyse onu uygula; seçmediyse mağaza
        // kampanyaları görünümünde mağazanın beyan ettiği indirim oranına,
        // diğer görünümlerde bizim doğruladığımız indirim oranına göre sırala.
        // Arama varsa bu varsayılan sıra alaka düzeyinden SONRA (ThenBy) geliyor.
        var orderedQuery = sortBy switch
        {
            "name_asc" => query.OrderBy(r => r.Product.Name),
            "name_desc" => query.OrderByDescending(r => r.Product.Name),
            "price_asc" => query.OrderBy(r => r.LatestPrice).ThenBy(r => r.Product.Name),
            "price_desc" => query.OrderByDescending(r => r.LatestPrice).ThenBy(r => r.Product.Name),
            // Ürünün eklenme sırası: Id artan bir kimlik olduğu için
            // takibe alınma sırasını birebir veriyor. Ayrı bir tarih
            // alanı tutmaya gerek yok — ürün kaydı yalnızca ilk
            // taramada oluşuyor, sonraki taramalar onu güncelliyor.
            "newest" => query.OrderByDescending(r => r.Product.Id),
            "oldest" => query.OrderBy(r => r.Product.Id),
            _ => onlyStoreDiscounted
                ? relevanceOrdered.ThenByDescending(r => (r.LatestStoreOldPrice!.Value - r.LatestPrice!.Value) / r.LatestStoreOldPrice.Value).ThenBy(r => r.Product.Name)
                // Referans fiyat 0 olabiliyor (bir marka ürünü 0 TL ile listelerse):
                // korumasız bırakılınca veritabanı sıfıra bölme hatası veriyor ve
                // TÜM ürün listesi 500 dönüyordu. Bu tür ürünler zaten indirimli
                // sayılmadığı için sıralamada en sona düşmeleri doğru davranış.
                : relevanceOrdered.ThenByDescending(r => r.ReferencePrice!.Value == 0m ? 0m : (r.ReferencePrice.Value - r.LatestPrice!.Value) / r.ReferencePrice.Value).ThenBy(r => r.Product.Name),
        };

        // KESİN EŞİTLİK BOZUCU. Sıralama anahtarları eşit olan kayıtların
        // (aynı indirim oranı + aynı ad — katalogda aynı ürünün iki satıcıdaki
        // kopyaları tam olarak böyle) kendi aralarındaki sırası veritabanına
        // kalıyordu, yani ISTEKTEN İSTEĞE DEĞİŞEBİLİYORDU. Sayfalamada bunun
        // sonucu bir ürünün iki sayfada birden çıkması ya da hiç çıkmamasıdır.
        //
        // Fiyat özetine geçerken yakalandı: sorgu planı değişince beraberliklerin
        // sırası da değişti ve eski/yeni çıktı karşılaştırmasında 22 sorgunun
        // 3'ü ayrıştı — ürün KÜMESİ aynıydı, yalnızca beraberlerin sırası
        // farklıydı. Id benzersiz olduğu için sıra artık her zaman aynı.
        orderedQuery = orderedQuery.ThenBy(r => r.Product.Id);

        var pageRows = await orderedQuery
            .Skip(degerSirasi is null ? (page - 1) * pageSize : 0)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        if (degerSirasi is not null)
            pageRows = [.. pageRows.OrderBy(r => degerSirasi.IndexOf(r.Product.Id))];

        var items = pageRows
            .Select(r => Satir(
                r.Product, r.BrandName, r.LatestPrice!.Value, r.LatestStoreOldPrice, r.LatestScrapedAt!.Value,
                r.ReferencePrice!.Value, r.ThirtyDayLowPrice!.Value))
            .Select(MapToDealDto)
            .ToList();

        return new PagedResult<DealDto>(items, totalCount, page, pageSize);
    }

    // DealRow bir PriceHistory bekliyor; özet kolonlarında gerçek bir satır yok,
    // değerlerden kuruluyor. MapToDealDto yalnızca üç alanını okuyor (Price,
    // StoreOldPrice, ScrapedAt).
    private static DealRow Satir(
        Product urun, string marka, decimal fiyat, decimal? magazaEskiFiyati, DateTimeOffset tarama,
        decimal olaganFiyat, decimal otuzGununDibi) =>
        new(urun, marka,
            new PriceHistory { ProductId = urun.Id, Price = fiyat, StoreOldPrice = magazaEskiFiyati, ScrapedAt = tarama },
            olaganFiyat, otuzGununDibi);

    // Ürün detay sayfası (/urun/:id) için tekil ürün sorgusu — hem paylaşılan
    // bir linkle direkt gelen ziyaretçide hem SSR'da (liste henüz yüklenmemiş
    // olabilir) ürünü listeden bağımsız çekebilmek için gerekli.
    public async Task<DealDto?> GetProductByIdAsync(
        int productId, int referenceWindowDays = 30, CancellationToken cancellationToken = default)
    {
        var referenceSince = DateTimeOffset.UtcNow.AddDays(-referenceWindowDays);
        var ozetiKullan = referenceWindowDays == PriceSummaryRefresher.WindowDays;

        var row = await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive && p.Id == productId
            select new
            {
                Product = p,
                BrandName = b.Name,
                // Referans özetten, listelerle aynı olağan fiyat (bkz. PriceSummaryRefresher); özet yoksa canlı en yüksek.
                ReferencePrice = (ozetiKullan ? p.ReferencePrice30 : null) ?? p.PriceHistories
                    .Where(ph => ph.ScrapedAt >= referenceSince)
                    .Max(ph => (decimal?)ph.Price),
                ThirtyDayLowPrice = p.PriceHistories
                    .Where(ph => ph.ScrapedAt >= referenceSince)
                    .Min(ph => (decimal?)ph.Price),
            }).AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        // Son fiyat ayrı, indeksli sorguda: projeksiyondaki FirstOrDefault EF'te BÜTÜN fiyat
        // geçmişi üzerinde ROW_NUMBER penceresine dönüşüyordu (6 Ekim: tek ürün 0,4-0,9 sn).
        var latest = row is null ? null : await db.PriceHistories.AsNoTracking().Where(ph => ph.ProductId == productId)
            .OrderByDescending(ph => ph.ScrapedAt).FirstOrDefaultAsync(cancellationToken);
        if (latest is null || row!.ReferencePrice is null || row.ThirtyDayLowPrice is null)
            return null;

        var dto = MapToDealDto(new DealRow(row.Product, row.BrandName, latest, row.ReferencePrice.Value, row.ThirtyDayLowPrice.Value));

        // Ürün aynı marka+isimli bir grubun İKİNCİL kaydıysa canonical asıl sayfayı göstermeli.
        // Yalnızca bu uçta hesaplanıyor (liste sorguları sıcak yol; canonical tek ürün sayfasında).
        if (await KopyaUrunHaritasi.AsilIdAsync(db, productId, row.Product.BrandId, row.Product.Name, cancellationToken) is int asilId)
            dto = dto with { CanonicalProductId = asilId };

        // Bu uç, listelerdeki donmuş-ürün filtresinden BİLİNÇLİ olarak muaf
        // (doğrudan paylaşılmış bir link bozulmasın diye). Ama bu, markanın
        // artık taramada döndürmediği bir kaydın sessizce canlı sayfa gibi
        // durmasına yol açıyor: listelerde görünmediği için hiçbir yerden iç
        // bağlantı almıyor, buna karşın arama motorunun dizininde kalmaya
        // devam ediyor ve çoğu zaman aynı ürünün güncel kaydıyla çakışıyor.
        // (HIQ'da 141 üründen 51'i bu durumda — marka ürün adresini
        // değiştirdikçe eski kayıt kalıcı olarak donuyor.)
        //
        // Çözüm silmek değil: fiyat geçmişini korumak baştan beri bilinçli bir
        // tercih. Onun yerine sayfaya, kendisinin güncel olmadığını ve varsa
        // yerine geçen kaydın hangisi olduğunu söylüyoruz.
        var staleSince = DateTimeOffset.UtcNow.Subtract(StaleThreshold);
        var isStale = latest.ScrapedAt < staleSince;
        if (!isStale)
            return dto;

        // Aynı marka + aynı isimli GÜNCEL kayıt varsa, o bu ürünün yerine
        // geçmiş demektir (marka yalnızca adresini değiştirmiş).
        var replacementId = await (
            from p in db.Products
            where p.Id != productId
                && p.BrandId == row.Product.BrandId
                && p.Name == row.Product.Name
                && p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).First().ScrapedAt >= staleSince
            orderby p.Id descending
            select (int?)p.Id).FirstOrDefaultAsync(cancellationToken);

        return dto with { IsStale = true, ReplacementProductId = replacementId };
    }

    // Favoriler listesi (/favorilerim) için — belirli bir ürün ID kümesini,
    // sayfalama/sıralama olmadan toplu çekiyor. Ölçek küçük (bir kişinin
    // favori listesi onlarca ürünü geçmez) bu yüzden basit tutuldu.
    public async Task<IReadOnlyList<DealDto>> GetDealsByIdsAsync(
        IReadOnlyCollection<int> productIds, int referenceWindowDays = 30, CancellationToken cancellationToken = default)
    {
        var referenceSince = DateTimeOffset.UtcNow.AddDays(-referenceWindowDays);
        var ozetiKullan = referenceWindowDays == PriceSummaryRefresher.WindowDays;

        var rows = await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive && productIds.Contains(p.Id)
            select new
            {
                Product = p,
                BrandName = b.Name,
                ReferencePrice = (ozetiKullan ? p.ReferencePrice30 : null) ?? p.PriceHistories
                    .Where(ph => ph.ScrapedAt >= referenceSince)
                    .Max(ph => (decimal?)ph.Price),
                ThirtyDayLowPrice = p.PriceHistories
                    .Where(ph => ph.ScrapedAt >= referenceSince)
                    .Min(ph => (decimal?)ph.Price),
            }).AsNoTracking().ToListAsync(cancellationToken);
        var sonFiyatlar = await SonFiyatSorgusu.UrunlerIcinAsync(db, productIds, cancellationToken); // bkz. SonFiyatSorgusu

        return rows
            .Where(r => sonFiyatlar.ContainsKey(r.Product.Id) && r.ReferencePrice != null && r.ThirtyDayLowPrice != null)
            .Select(r => new DealRow(r.Product, r.BrandName, sonFiyatlar[r.Product.Id], r.ReferencePrice!.Value, r.ThirtyDayLowPrice!.Value))
            .Select(MapToDealDto)
            .ToList();
    }

    // Ana sayfadaki "Kullanıcıların tercih ettikleri" bandı için.
    //
    // Sıralama markaların KENDİ sitelerindeki müşteri puanlarından geliyor —
    // bizim favori sayacımızdan değil. İki kriter birlikte:
    //   1. Eşik: yalnızca ortalaması yüksek ürünler (MinimumRatingValue).
    //   2. Sıra: kaç kişinin puanladığı (çok puanlanan önce).
    //
    // Neden puan tek başına sıralamıyor: puanlar markalar arası KIYASLANABİLİR
    // DEĞİL. Her marka farklı bir yorum sistemi kullanıyor ve yorum bırakma
    // koşulları farklı; "3 yorumdan 5,0" ile "2114 yorumdan 4,89"u yan yana
    // koyup ilkini üste almak yanıltıcı olurdu. Yorum sayısı ise ham bir
    // büyüklük — kaç kişinin gerçekten deneyip görüş bildirdiğini gösteriyor.
    //
    // Puanı olmayan ürünler listeye hiç girmiyor: uydurma bir varsayılan
    // puan üretmiyoruz. Şu an yalnızca yorum toplayan markalarda veri var.
    //
    // Fiyatlar listelerdeki gibi özet kolonlarından. Puanlı her ürün için
    // PriceHistories'te aramak canlıda 3,5 sn sürüyordu (25 Aralık) ve ana sayfa
    // önbellek her boşaldığında onu bekliyordu.
    public async Task<IReadOnlyList<DealDto>> GetPreferredProductsAsync(int count, CancellationToken cancellationToken = default)
    {
        var staleSince = DateTimeOffset.UtcNow - StaleThreshold;

        var rows = await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive
                && p.RatingValue >= MinimumRatingValue
                && p.RatingCount != null
                // Donmuş kayıtlar burada da gizleniyor: artık takip edilmeyen bir
                // ürünü "öne çıkan" diye göstermek yanıltıcı olurdu.
                && p.LatestScrapedAt >= staleSince
                // Şerit bir öneri: alınamayan ürün önerilmiyor, yerine aynı ürünün satışta olan boyu geçiyor.
                && p.InStock != false
                && p.LatestPrice != null && p.ReferencePrice30 != null && p.LowestPrice30 != null
            // Aşağıdaki eşitlikler (aynı fiyatlı iki boy, yorum sayısı aynı iki ürün) bu sırayı koruyor.
            orderby p.Id
            select new { Product = p, BrandName = b.Name })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Aşağıdaki şekillendirme bellekte yapılıyor: puanlı ürün sayısı
        // küçük (birkaç yüz), ve gruplama/marka kotası SQL'de okunaksız
        // pencere fonksiyonları gerektirirdi. Bu dosyada zaten kurulu olan
        // "sorguyu materialize et, sonra şekillendir" kalıbı (bkz. DealRow
        // yorumu) burada da geçerli.
        var shaped = rows
            // Aynı ürünün boy/aroma varyantları markanın yorum havuzunu
            // PAYLAŞIYOR: HIQ High Pro+'ın 300g/510g/900g/2Kg kayıtlarının
            // dördü de "3022 yorum" gösteriyor. Hepsini basmak vitrini aynı
            // ürünün dört kopyasıyla dolduruyordu. Marka + yorum sayısı ikilisi
            // bu varyantları güvenilir biçimde grupluyor; her gruptan en ucuz
            // olanı alıyoruz (ziyaretçi için en kullanışlı giriş noktası).
            .GroupBy(r => (r.Product.BrandId, r.Product.RatingCount))
            .Select(g => g.OrderBy(r => r.Product.LatestPrice).First())
            .OrderByDescending(r => r.Product.RatingCount)
            .ThenByDescending(r => r.Product.RatingValue)
            .ToList();

        // Markalar arasında DÖNÜŞÜMLÜ seçim. Sıralı doldurma denendi ve
        // yetmedi: yorum sayıları markalar arasında büyüklük olarak çok farklı
        // (HIQ binlerce, Torq onlarca), bu yüzden listenin başı tamamen tek
        // markadan oluşuyordu — band yatay bir şerit olduğu için ziyaretçi
        // zaten yalnızca ilk birkaç kartı görüyor ve hepsi aynı markaydı.
        //
        // Dönüşümlü seçim, listenin HANGİ noktasından kesilirse kesilsin
        // marka çeşitliliğini koruyor. Markalar kendi en çok yorumlanan
        // ürünlerine göre sıraya giriyor, her turda her markadan bir ürün
        // alınıyor. Bu bir gösterim kuralı — veriye dair bir iddia değil,
        // her kart kendi puanını ve yorum sayısını olduğu gibi gösteriyor.
        var byBrand = shaped
            .GroupBy(r => r.Product.BrandId)
            .Select(g => g.ToList())
            .OrderByDescending(g => g[0].Product.RatingCount)
            .ToList();

        var selected = new List<DealDto>();
        for (var round = 0; selected.Count < count; round++)
        {
            var addedThisRound = false;
            foreach (var brandProducts in byBrand)
            {
                if (selected.Count >= count) break;
                if (round >= brandProducts.Count) continue;

                var p = brandProducts[round].Product;
                selected.Add(MapToDealDto(Satir(
                    p, brandProducts[round].BrandName, p.LatestPrice!.Value, p.LatestStoreOldPrice, p.LatestScrapedAt!.Value,
                    p.ReferencePrice30!.Value, p.LowestPrice30!.Value)));
                addedThisRound = true;
            }

            // Bütün markaların ürünleri tükendi.
            if (!addedThisRound) break;
        }

        return selected;
    }

    // Marka × kategori kesişim sayfaları (/marka/:brand/:category) için —
    // yalnızca GERÇEKTEN ürünü olan çiftler. Boş bir kombinasyon için sayfa
    // üretmek (ör. bir markanın hiç satmadığı kategori) tam da Google'ın
    // "ince içerik" sayarak indekslemediği şey olurdu; sitemap ve iç
    // linkler bu listeye göre kuruluyor.
    //
    // Marka sayfasının listelediği gibi sayılıyor (bkz. preferBrandStore):
    // kendi mağazasından satan markanın sayfası yalnız onları gösteriyor, bu
    // yüzden onun için yalnız bayilerde olan bir kategori boş sayfa. Bütün
    // satıcıları saymak WheyProof'ta /brand/kaged/vitamins'i (yalnız
    // bodybuilding.com) site haritasına 404 veren boş bir sayfa olarak soktu;
    // burada 5 çift 1-2 ürünle eşiğin üstünde sayılıyordu (16-17 Kasım).
    public async Task<IReadOnlyList<BrandCategoryPairDto>> GetBrandCategoryPairsAsync(
        CancellationToken cancellationToken = default)
    {
        var staleSince = DateTimeOffset.UtcNow.Subtract(StaleThreshold);
        var kendiMagazasiOlanMarkalar = db.Products.Where(p => p.Seller == null && p.LatestScrapedAt >= staleSince).Select(p => p.BrandId);

        var rows = await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive
                  && p.Category != null
                  && p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.ScrapedAt).FirstOrDefault() >= staleSince
                  && (p.Seller == null || !kendiMagazasiOlanMarkalar.Contains(p.BrandId))
            group p by new { BrandName = b.Name, Category = p.Category! } into g
            select new BrandCategoryPairDto(g.Key.BrandName, g.Key.Category, g.Count()))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(r => r.BrandName)
            .ThenByDescending(r => r.ProductCount)
            .ToList();
    }

    // Markalar dizini (/markalar) için — marka başına takip edilen ürün
    // sayısı, TEK sorguda.
    //
    // GetBrandCategoryPairsAsync'i toplayarak bu sayıya ulaşılamaz: o liste
    // `p.Category != null` şartı taşıyor (boş kesişim sayfası üretmemek için,
    // orada doğru). Dizin sayfası onu toplayınca kategorisiz ürünler
    // düşüyordu — HIQ 113 yerine 85, katalog genelinde 414 ürün eksik ve
    // hiç kategorisi olmayan üç marka "0 ürün" görünüyordu.
    //
    // Buradaki şart CatalogStatsQueryService.GetBrandStatsAsync ile BİREBİR AYNI (aktif marka + bayat
    // olmayan ürün); marka sayfası ile dizin artık aynı rakamı veriyor.
    // Değiştirilirse ikisi ayrışır — o yüzden ikisi birlikte düşünülmeli.
    public async Task<IReadOnlyList<BrandProductCountDto>> GetBrandProductCountsAsync(
        CancellationToken cancellationToken = default)
    {
        var staleSince = DateTimeOffset.UtcNow.Subtract(StaleThreshold);

        var rows = await (
            from p in db.Products
            join b in db.Brands on p.BrandId equals b.Id
            where b.IsActive
                  && p.PriceHistories.OrderByDescending(ph => ph.ScrapedAt).Select(ph => ph.ScrapedAt).FirstOrDefault() >= staleSince
            group p by b.Name into g
            select new BrandProductCountDto(g.Key, g.Count()))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(r => r.ProductCount)
            .ThenBy(r => r.BrandName)
            .ToList();
    }
}
