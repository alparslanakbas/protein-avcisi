using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// <c>Products</c> üzerindeki fiyat özeti alanlarını yeniden hesaplar.
///
/// <b>NEDEN VAR (3 Eylül'de ölçüldü).</b> <c>/api/deals</c> isteğinin
/// %97,7'si PostgreSQL içinde geçiyordu: COUNT 654 ms + veri sorgusu
/// 1.437 ms, C# tarafı 49 ms. Sebep, sorgunun 2713 ürünün HER BİRİ için
/// <c>PriceHistories</c> üzerinde 6-8 korelasyonlu alt sorgu çalıştırması
/// (son fiyat, 30 günün en yükseği/en düşüğü — üstelik indirim yüzdesi
/// hesabında aynı alt sorgular tekrar tekrar). İndeks
/// (<c>ProductId, ScrapedAt</c>) zaten vardı; sorun tek aramanın maliyeti
/// değil, 2713 kez tekrarlanmasıydı.
///
/// Burada aynı bilgi TEK küme sorgusuyla hesaplanıp ürüne yazılıyor.
///
/// <b>TÜRETİLMİŞ VERİ.</b> Bu alanlar kaynak değil; <c>PriceHistories</c>
/// tek doğru kaynak olmaya devam ediyor. Kolonlar silinse tekrar
/// hesaplanabilir; yanlışlarsa da düzeltilebilir.
///
/// <b>PENCERE SABİT 30 GÜN.</b> <c>GetDealsAsync</c>'in <c>days</c>
/// parametresi 30'dan farklı gelirse sorgu eski canlı hesaba düşüyor — o
/// yol bilinçli olarak duruyor.
///
/// <b>REFERANS FİYAT = OLAĞAN FİYAT (3 Ekim; 24 Aralık'ta daraltıldı).</b> Pencerede EN AZ
/// <see cref="OlaganGunSayisi"/> FARKLI GÜN görülmüş en yüksek fiyat; güncel
/// fiyat ondan yüksekse (zam) ya da böyle bir fiyat yoksa (yeni ürün) güncel
/// fiyat, yani indirim 0. Önceden düz en yüksekti ve tek taramalık bir sıçrama
/// 30 gün "gerçek indirim" üretiyordu: ana sayfanın öne çıkan fırsatı
/// ProteinOcean Whey Isolate birkaç günlük 7.699 ₺ yüzünden "%70,1" diyordu,
/// gerçekte 2.199 → 2.299 ₺ zam vardı. Canlıda ölçüldü: %25+ indirimli 143
/// TR ürününün 128'i, UK'deki 162 indirimin 157'si bir haftadan kısa görülmüş
/// fiyata dayanıyordu. Eşik kullanıcı kararı ("bir haftalık fiyat").
/// Alan bilerek aynı kaldı (anlamı değişti): liste sorguları NULL referanslı
/// ürünü dışarıda bırakıyor, yeni bir alan geçmişi kısa ürünleri listeden
/// düşürürdü. Listelerin indirim filtresi, yüzdesi ve sıralaması bu alanı
/// zaten okuyordu. Ürün sayfası, favoriler, vitrin ve ana sayfa/marka
/// istatistikleri ise referansı kendileri canlı (pencerenin en yükseği)
/// hesaplıyordu; ilk sürümde gözden kaçtı ve ürün sayfası eski yüzdeyi
/// göstermeye devam etti. Artık hepsi bu alanı okuyor, alan henüz yoksa
/// (yeni ürün) canlı hesaba düşüyor.
///
/// <b>ZAM YAPIP GERİ ÇEKMEK İNDİRİM DEĞİL (24-25 Aralık).</b> 3 Ekim kuralı "bir haftalık fiyatların en
/// YÜKSEĞİ"ydi: ürün fiyatı yükseltip bir süre bekleyince zamlı fiyat olağan sayılıyor, eski fiyatına (ya da
/// onun biraz üstüne) dönünce "gerçek indirim" görünüyordu. Artık bugünkü fiyat, başlamadan ÖNCE ürünün
/// satıldığı fiyatların da altında olmalı. Ürün şu iki durumda indirimli SAYILMIYOR:
///  - önceki 30 günün en az <see cref="OlaganGunSayisi"/> gününde bugünkü fiyata ya da daha ucuza satıldıysa
///    (ProteinOcean HIGH+: 1.499, 8 gün 4.399, yine 1.499 ₺ → "%66"). Yedi gün aynı fiyatta aranmıyor:
///    Myprotein fiyatı birkaç günde bir değiştirdiği için öyle kaçıyordu;
///  - önceki <see cref="UzunPencereGun"/> günün en az üçte birinde bu fiyata ya da daha ucuza satıldıysa.
///    Bir aylık zam 30 güne sığmıyor: Nois'te 58 ürün böyleydi (biri: 40 gün 219,50, 31 gün zamlı, yine
///    219,50 ₺, etiketi "%29"). Yani zam ancak iki ay sürerse yeni olağan fiyat oluyor.
/// "Önce", indirim başlamadan önce demek; indirim sürerken yapılan küçük artış (<see cref="AyniIndirimPayi"/>) yeni
/// fiyat sayılmıyor. Yoksa indirimin kendi günleri etiketi silerdi: Hardline ARG 66 gün 549, kampanyada bir 439 bir 466 ₺.
/// Olağan fiyat iki ölçütün düşüğü: 3.800'den 5.000'e çıkıp 3.600'e inen ürün %28 değil %5 gösteriyor.
/// 3 Ekim kuralı üst sınır olarak duruyor, yani değişiklik yalnızca daraltıyor.
/// Ölçüldü (sekiz gün, 31 Ekim - 24 Aralık): 24 Aralık'ta 596 → 253 etiket, Efsane Cuma'da 697 → 564; incelenen
/// elenenlerin hepsi zam-indirim kalıbında. Üçte bir yerine dörtte bir olsaydı eski bir 27 günlük kampanya yüzünden
/// Sygenix'in gerçek yılbaşı indirimi silinirdi; yarısı olsaydı 49 günlük zam (Kingsize) geçerdi.
///
/// <b>TAZELİK.</b> Referans fiyat 30 günlük KAYAN pencereden hesaplanıyor,
/// yani yeni tarama olmasa bile eski bir nokta pencereden çıkınca değişir.
/// Bu yüzden her taramadan sonra (6 saatte bir) yeniden hesaplanıyor.
/// Aradaki sapma en fazla bir tarama turu kadar ve yalnızca 30 gün önceki
/// bir noktanın düşmesinden kaynaklanabilir.
/// </summary>
public sealed class PriceSummaryRefresher(AppDbContext db, ILogger<PriceSummaryRefresher> logger)
{
    /// <summary>
    /// Özetin hesaplandığı pencere. <c>GetDealsAsync</c> yalnızca bu değere
    /// eşit bir <c>days</c> için önceden hesaplanmış alanları kullanabilir.
    /// </summary>
    public const int WindowDays = 30;

    /// <summary>
    /// Bir fiyatın "olağan" sayılması için görülmesi gereken en az farklı gün
    /// (UTC); pencerede de, indirimden önceki 30 günde de. Kullanıcı kararı:
    /// bir hafta.
    /// </summary>
    public const int OlaganGunSayisi = 7;

    /// <summary>
    /// İndirimden önceki uzun dönem: bunun en az <c>1 / UzunPencerePayi</c>'sinde bugünkü fiyata ya da daha
    /// ucuza satılmış ürün indirimli sayılmıyor (bir haftadan kısa süren hariç).
    /// </summary>
    public const int UzunPencereGun = 90;

    /// <inheritdoc cref="UzunPencereGun"/>
    public const int UzunPencerePayi = 3;

    /// <summary>
    /// Bugünkünden ucuz ama bugünkünün en az bu katı olan günler aynı indirimin parçası. Daha ucuzu (yarı fiyatına
    /// kampanyadan kısmen dönüş) ayrı bir fiyat; o günler bugünküne karşı sayılıyor.
    /// </summary>
    public const decimal AyniIndirimPayi = 0.9m;

    /// <summary>
    /// Olağan fiyatın yüzde birinden az düşüş indirim değil, yuvarlama: 7.220 TL'den 7.219 TL'ye inen ürün "%0 gerçek
    /// indirim" etiketi alıyordu (25 Aralık: 350 etiketin 16'sı). Fiyat, olağan fiyatın bu katından yüksekse olağan
    /// fiyat bugünkü fiyat sayılıyor.
    /// </summary>
    public const decimal EnAzIndirimPayi = 0.99m;

    /// <summary>
    /// Fiyat geçmişinde bundan uzun bir ara varsa ürün o aralıktan sonra "yeniden başlamış" sayılır:
    /// olağan fiyat ve 30 günün en düşüğü yalnız aradan SONRAKİ noktalardan hesaplanır.
    /// </summary>
    /// <remarks>
    /// Neden (6 Ekim): WheyProof'ta 30 Eylül'den beri görünmeyen bir ON paketi ev tüneliyle geri geldi; içerik
    /// değişmişti ve Eylül'ün 237,56 $'ı olağan fiyat kaldığı için 47,68 $ "%80 gerçek indirim" göründü. Ürünün
    /// kaybolup döndüğünü bilemeyiz; döndüğü fiyatın eskisiyle kıyaslanabilir olduğunu da. Bu yüzden dönen ürün
    /// olağan fiyatını yeniden kazanana kadar (7 gün) indirim göstermiyor.
    /// Eşik ölçülerek seçildi (canlı, son 30 gün): TR'de en büyük arası 48 saati geçen 419 ürün var, çoğu günde bir
    /// taranan kaynaklarda kaçan tek bir tur; 72 saati geçen 53. ON vakasının arası 5 gündü.
    /// </remarks>
    public const int BoslukEsigiSaat = 72;

    public async Task<int> RefreshAsync(CancellationToken cancellationToken = default)
    {
        // Tek deyim, küme tabanlı. Ürün başına döngü YOK — düzeltmeye
        // çalıştığımız sorunun ta kendisi o olurdu.
        //
        // `son` : en güncel fiyat noktası (DISTINCT ON ile ürün başına bir satır)
        // `bolum` : son BoslukEsigiSaat'ten uzun aradan sonraki ilk tarama (ara yoksa NULL)
        // `pencere` : son 30 günün (ara varsa aradan sonrasının) en yüksek/en düşük fiyatı
        // `gunluk` : her fiyatın aynı aralıkta görüldüğü farklı gün sayısı
        // `olagan` : en az OlaganGunSayisi gün görülmüş fiyatların en yükseği (üst sınır)
        // `dusus`  : olağan fiyatın altındaki ürünlerde bugünkü indirim başlamadan önceki an: fiyatın bugünkünden
        //            yüksek (ya da AyniIndirimPayi'ndan ucuz) olduğu son tarama. Yalnızca etikete aday ürünler.
        // `onceki_gunler` : o andan geriye UzunPencereGun günün her gününde görülen en düşük fiyat
        // `onceki` : iki ölçütün düşüğü. WindowDays günün en ucuz OlaganGunSayisi'ncı günü ve bütün günlerin en
        //            ucuz üçte birinin son günü; ikisi de "bu fiyata ya da altına en az şu kadar gün satıldı"nın
        //            sınırı. Aradan önceki noktalar da sayılıyor, çünkü yalnızca etiketi eksiltebilirler: birkaç
        //            gün listeden kaybolup zamlı dönen ürünün eski ucuz fiyatı unutulmamalı (25 Aralık,
        //            WheyProof UK'de 45 etiket). Üst sınır (`olagan`) ise yalnız aradan sonrasından geliyor.
        // `tum`    : bütün geçmişin en düşük fiyatı ve ilk taraması (takip dibi rozeti, bkz. TakipDibi), aynı okumada
        //            son AlmaZamani.PencereGun günün en düşüğü (alma zamanı işareti).
        //            Tablonun tamamını okuyor: canlıda 915 bin satır 0,18 sn (7 Ekim).
        //
        // Penceresi boş ürünlerde (30 gündür taranmayan) referans eskisi gibi
        // NULL kalıyor; fiyat geçmişi HİÇ olmayan ürünlerde de alanlar NULL.
        // Sorgu tarafında bu ürünler zaten eleniyor (bayat/veri yok).
        const string sql = """
            WITH son AS (
                SELECT DISTINCT ON (ph."ProductId")
                       ph."ProductId", ph."Price", ph."StoreOldPrice", ph."ScrapedAt"
                FROM "PriceHistories" ph
                ORDER BY ph."ProductId", ph."ScrapedAt" DESC
            ),
            bolum AS (
                SELECT a."ProductId",
                       MAX(a."ScrapedAt") FILTER (WHERE a."ScrapedAt" - a.onceki > @boslukEsigi) AS baslangic
                FROM (
                    SELECT ph."ProductId", ph."ScrapedAt",
                           LAG(ph."ScrapedAt") OVER (PARTITION BY ph."ProductId" ORDER BY ph."ScrapedAt") AS onceki
                    FROM "PriceHistories" ph
                    WHERE ph."ScrapedAt" >= @pencereBaslangici
                ) a
                GROUP BY a."ProductId"
            ),
            pencere AS (
                SELECT ph."ProductId",
                       MAX(ph."Price") AS en_yuksek,
                       MIN(ph."Price") AS en_dusuk
                FROM "PriceHistories" ph
                JOIN bolum b ON b."ProductId" = ph."ProductId"
                WHERE ph."ScrapedAt" >= COALESCE(b.baslangic, @pencereBaslangici)
                GROUP BY ph."ProductId"
            ),
            gunluk AS (
                SELECT ph."ProductId", ph."Price",
                       COUNT(DISTINCT (ph."ScrapedAt" AT TIME ZONE 'UTC')::date) AS gun
                FROM "PriceHistories" ph
                JOIN bolum b ON b."ProductId" = ph."ProductId"
                WHERE ph."ScrapedAt" >= COALESCE(b.baslangic, @pencereBaslangici)
                GROUP BY ph."ProductId", ph."Price"
            ),
            olagan AS (
                SELECT g."ProductId", MAX(g."Price") AS fiyat
                FROM gunluk g
                WHERE g.gun >= @olaganGun
                GROUP BY g."ProductId"
            ),
            dusus AS (
                SELECT son."ProductId", MAX(ph."ScrapedAt") AS son_farkli
                FROM son
                JOIN olagan ON olagan."ProductId" = son."ProductId" AND olagan.fiyat > son."Price"
                JOIN "PriceHistories" ph ON ph."ProductId" = son."ProductId"
                 AND (ph."Price" > son."Price" OR ph."Price" < son."Price" * @ayniIndirim)
                WHERE ph."ScrapedAt" >= @pencereBaslangici
                GROUP BY son."ProductId"
            ),
            onceki_gunler AS (
                SELECT ph."ProductId", MIN(ph."Price") AS fiyat,
                       BOOL_OR(ph."ScrapedAt" >= d.son_farkli - @pencere) AS yakin
                FROM dusus d
                JOIN "PriceHistories" ph ON ph."ProductId" = d."ProductId"
                WHERE ph."ScrapedAt" <= d.son_farkli
                  AND ph."ScrapedAt" >= d.son_farkli - @uzunPencere
                GROUP BY ph."ProductId", (ph."ScrapedAt" AT TIME ZONE 'UTC')::date
            ),
            onceki AS (
                -- Dizide o kadar gün yoksa sonuç NULL, LEAST onu atlıyor.
                SELECT g."ProductId",
                       LEAST((ARRAY_AGG(g.fiyat ORDER BY g.fiyat) FILTER (WHERE g.yakin))[@olaganGun],
                             (ARRAY_AGG(g.fiyat ORDER BY g.fiyat))
                                 [GREATEST(@olaganGun, CEIL(COUNT(*)::numeric / @uzunPay)::int)]) AS fiyat
                FROM onceki_gunler g
                GROUP BY g."ProductId"
            ),
            tum AS (
                SELECT ph."ProductId", MIN(ph."Price") AS en_dusuk, MIN(ph."ScrapedAt") AS ilk,
                       MIN(ph."Price") FILTER (WHERE ph."ScrapedAt" >= @almaBaslangici) AS alma_dibi
                FROM "PriceHistories" ph
                GROUP BY ph."ProductId"
            ),
            yeni AS (
                SELECT son."ProductId", son."Price", son."StoreOldPrice", son."ScrapedAt",
                       pencere.en_dusuk, tum.alma_dibi,
                       -- LEAST NULL'u atlıyor: aday değilse `onceki` yok. Olağan fiyat hiç yoksa ya da bugünküyle
                       -- arasındaki fark yuvarlama kadarsa (EnAzIndirimPayi) güncel fiyat.
                       CASE WHEN pencere."ProductId" IS NULL THEN NULL
                            WHEN son."Price" <= LEAST(olagan.fiyat, onceki.fiyat) * @enAzIndirim THEN LEAST(olagan.fiyat, onceki.fiyat)
                            ELSE son."Price" END AS referans,
                       -- Pencerede ara varsa ürün aradan sonra yeniden başlamış: başlangıç aradan sonraki ilk
                       -- tarama, en düşük de aradan sonrasınınki (pencereninki).
                       COALESCE(bolum.baslangic, tum.ilk) AS takip_baslangici,
                       CASE WHEN bolum.baslangic IS NULL THEN tum.en_dusuk ELSE pencere.en_dusuk END AS takip_en_dusuk
                FROM son
                LEFT JOIN pencere ON pencere."ProductId" = son."ProductId"
                LEFT JOIN olagan ON olagan."ProductId" = son."ProductId"
                LEFT JOIN onceki ON onceki."ProductId" = son."ProductId"
                LEFT JOIN bolum ON bolum."ProductId" = son."ProductId"
                LEFT JOIN tum ON tum."ProductId" = son."ProductId"
            )
            UPDATE "Products" p
            SET "LatestPrice"           = yeni."Price",
                "LatestStoreOldPrice"   = yeni."StoreOldPrice",
                "LatestScrapedAt"       = yeni."ScrapedAt",
                "ReferencePrice30"      = yeni.referans,
                "LowestPrice30"         = yeni.en_dusuk,
                "LowestPrice60"         = yeni.alma_dibi,
                "TrackedSince"          = yeni.takip_baslangici,
                "LowestTrackedPrice"    = yeni.takip_en_dusuk,
                "PriceSummaryUpdatedAt" = @simdi
            FROM yeni
            WHERE p."Id" = yeni."ProductId"
              AND (
                    p."LatestPrice"      IS DISTINCT FROM yeni."Price"
                 OR p."LatestStoreOldPrice" IS DISTINCT FROM yeni."StoreOldPrice"
                 OR p."LatestScrapedAt" IS DISTINCT FROM yeni."ScrapedAt"
                 OR p."ReferencePrice30" IS DISTINCT FROM yeni.referans
                 OR p."LowestPrice30"   IS DISTINCT FROM yeni.en_dusuk
                 OR p."LowestPrice60"   IS DISTINCT FROM yeni.alma_dibi
                 OR p."TrackedSince"    IS DISTINCT FROM yeni.takip_baslangici
                 OR p."LowestTrackedPrice" IS DISTINCT FROM yeni.takip_en_dusuk
              );
            """;

        var simdi = DateTimeOffset.UtcNow;
        var pencereBaslangici = simdi.AddDays(-WindowDays);

        var etkilenen = await db.Database.ExecuteSqlRawAsync(
            sql,
            [
                new Npgsql.NpgsqlParameter("pencereBaslangici", pencereBaslangici),
                new Npgsql.NpgsqlParameter("pencere", TimeSpan.FromDays(WindowDays)),
                new Npgsql.NpgsqlParameter("olaganGun", OlaganGunSayisi),
                new Npgsql.NpgsqlParameter("uzunPencere", TimeSpan.FromDays(UzunPencereGun)),
                new Npgsql.NpgsqlParameter("uzunPay", UzunPencerePayi),
                new Npgsql.NpgsqlParameter("ayniIndirim", AyniIndirimPayi),
                new Npgsql.NpgsqlParameter("enAzIndirim", EnAzIndirimPayi),
                new Npgsql.NpgsqlParameter("boslukEsigi", TimeSpan.FromHours(BoslukEsigiSaat)),
                new Npgsql.NpgsqlParameter("almaBaslangici", simdi.AddDays(-AlmaZamani.PencereGun)),
                new Npgsql.NpgsqlParameter("simdi", simdi),
            ],
            cancellationToken);

        logger.LogInformation("Fiyat özeti güncellendi: {Adet} ürün değişti.", etkilenen);
        return etkilenen;
    }
}
