export interface ProductDescriptionInput {
  displayName: string;
  brandName: string;
  priceText: string;
  discountPercent: number;
  description: string | null | undefined;
}

// Arama sonucunda görünen açıklama. Önceden yalnızca fiyat cümlesinden
// ibaretti; artık 500'den fazla üründe markanın kendi açıklama metni
// veritabanında olduğu için ürünün NE OLDUĞUNU söyleyen bir cümle öne
// alınıyor, fiyat arkasına ekleniyor.
//
// Ham metin doğrudan kullanılamıyor: her markanın kendine özgü bir gürültüsü
// var (HIQ "Açıklama:" önekiyle, Hardline "... NEDİR ?:" başlığıyla, SSN ürün
// adını tekrarlayarak başlıyor; hepsinde sert boşluk karakterleri geçiyor).
// Aşağıdaki temizlik bu üç kalıba karşı gerçek üretim verisiyle denendi.
export function buildProductDescription(input: ProductDescriptionInput): string {
  const intro = extractIntro(input.description, input.displayName);

  if (!intro) {
    // Açıklaması olmayan ürünlerde eski şablon aynen kalıyor — boş bırakmıyoruz.
    return input.discountPercent > 0
      ? `${input.displayName} şu an ${input.priceText} — ${input.brandName} markasında %${formatDiscountPercent(input.discountPercent)} doğrulanmış indirim. Fiyat geçmişini Protein Avcısı'nda takip et.`
      : `${input.displayName} güncel fiyatı ${input.priceText}. ${input.brandName} markasının fiyat geçmişini Protein Avcısı'nda takip et.`;
  }

  const priceSentence = input.discountPercent > 0
    ? `${input.priceText}, %${formatDiscountPercent(input.discountPercent)} doğrulanmış indirim.`
    : `Güncel fiyatı ${input.priceText}.`;

  const full = `${intro} ${priceSentence} Fiyat geçmişi Protein Avcısı'nda.`;
  // Google açıklamayı ~160 karakterde kesiyor; sığmıyorsa marka kuyruğunu
  // atıyoruz, çünkü ürünün ne olduğu ve fiyatı daha değerli.
  return full.length > 165 ? `${intro} ${priceSentence}` : full;
}

const LEADING_PUNCTUATION = /^[\s:：.,;·–—-]+/;

function extractIntro(raw: string | null | undefined, productName: string): string | null {
  if (!raw) return null;

  // Sert boşluk (U+00A0) üç markanın metninde de geçiyor.
  let text = raw.replace(/ /g, ' ').replace(/\s+/g, ' ').trim();

  // Baştaki başlık kalıpları. Türkçe "İ" harfi JavaScript'te büyük/küçük harf
  // duyarsız eşleşmede "i" ile EŞLEŞMEZ, bu yüzden harf sınıfları açıkça
  // yazılıyor — aynı tuzak daha önce kategori tespitinde de yaşanmıştı.
  text = text.replace(/^(ürün\s+)?a[çc][ıi]klamas[ıi]\s*[:：]\s*/i, '');
  text = text.replace(/^a[çc][ıi]klama\s*[:：]\s*/i, '');
  text = text.replace(/^[İIiı]çerik\s*[:：]\s*/, '');
  text = text.replace(/^.{0,60}?ned[iıİI]r\s*\??\s*[:：]\s*/i, '');

  // Bazı markaların metni ürün adını ARKA ARKAYA İKİ KEZ yazıyor:
  // "BIGJOY® Classic High Protein Bar BIGJOY® Classic High Protein Bar
  // içeriğinde…". Aşağıdaki ad kontrolü buna takılmıyor, çünkü metindeki
  // yazım ürün adıyla birebir aynı değil (® işareti, "2100 g" ile "2100gr"
  // farkı, parantezli aroma). Baştaki beş kelimelik blok metinde tekrar
  // geçiyorsa ikinci geçişten başlatıyoruz — birinci kopya atılmış oluyor.
  const kelimeler = text.split(' ');
  if (kelimeler.length >= 10) {
    const blok = kelimeler.slice(0, 5).join(' ');
    const ikinci = text.indexOf(blok, 1);
    if (ikinci > 0) {
      text = text.slice(ikinci).replace(LEADING_PUNCTUATION, '').trim();
    }
  }

  // Metin ürün adını tekrarlıyorsa at — ad zaten başlıkta var.
  const name = productName.replace(/ /g, ' ').replace(/\s+/g, ' ').trim();
  if (name && text.toLocaleLowerCase('tr').startsWith(name.toLocaleLowerCase('tr'))) {
    const stripped = text.slice(name.length).replace(LEADING_PUNCTUATION, '');
    // Adı atmak cümleyi ortasından kesiyorsa vazgeç: "GI+ ürünü; lif..."
    // metninden "ürünü; lif..." gibi küçük harfle başlayan bir parça kalıyordu.
    if (stripped && stripped[0] === stripped[0].toLocaleUpperCase('tr')) {
      text = stripped;
    }
  }

  text = text.replace(LEADING_PUNCTUATION, '').trim();
  if (text.length < 30) return null;

  // İlk cümle; en az 40 karakter olsun ki "Nedir." gibi bir parça kalmasın.
  const sentence = /^(.{40,}?[.!?])(\s|$)/.exec(text);
  const intro = sentence ? sentence[1] : text;

  if (intro.length <= 120) return intro;
  return intro.slice(0, 117).replace(/\s+\S*$/, '') + '…';
}

/**
 * Arama sonucunda kırpılmayan bir başlık üretir.
 *
 * Google başlığı ~60-70 karakterde kesiyor. Daha da önemlisi: aşırı uzun
 * başlıklarda Google başlığı tamamen kendi yeniden yazıyor, yani kontrolü
 * kaybediyoruz. Denetimde 37 sayfanın 7'si 70 karakteri aşıyordu; en uzunu
 * 118 karakterdi (uzun ürün adları yüzünden).
 *
 * Öncelik sırası: (1) ürün adı tam sığıyorsa marka kuyruğuyla birlikte
 * kullan, (2) sığmıyorsa marka kuyruğunu at, (3) ad kısaltma markasının
 * açılımını tekrarlıyorsa açılımı at, (4) kısa eke geç ("Fiyatı ve Fiyat
 * Geçmişi" yerine "Fiyatı"), (5) o da sığmazsa adı kelime sınırından kırp.
 * Ürün adı her zaman başta kalıyor çünkü aramada görünen ve tıklamayı
 * belirleyen kısım orası.
 *
 * Kısa ek neden var (6 Ekim): uzun ek ada 41 karakter bırakıyordu ve kırpılan
 * şey gramaj/aroma/adet kuyruğuydu, yani aynı ürünün varyantları aynı başlığı
 * alıyordu. Canlıdaki 5.649 ürünün %45,6'sının başlığı kırpılıyor, %20,6'sı
 * başka bir ürünle aynı başlığı taşıyordu; bu sırayla %13,1 ve %1,5. Adı
 * birebir aynı satıcı kayıtları sayılmadı, onları canonical zaten birleştiriyor.
 * Kırparken parantezleri atmak da denendi: çakışmayı %2,6'ya çıkardı, çünkü
 * bazı varyantları ayıran tek bilgi parantezin içinde.
 */
export function buildPageTitle(subject: string, suffix: string, tail: string, shortSuffix = suffix): string {
  const MAX = 65;
  const full = `${subject} ${suffix} | ${tail}`;
  if (full.length <= MAX) return full;

  const withoutTail = `${subject} ${suffix}`;
  if (withoutTail.length <= MAX) return withoutTail;

  const sade = kisaltmaAciliminiAt(subject, tail);
  if (sade !== subject && `${sade} ${suffix}`.length <= MAX) return `${sade} ${suffix}`;

  const kisa = `${sade} ${shortSuffix}`;
  if (kisa.length <= MAX) return kisa;

  const room = MAX - shortSuffix.length - 2;
  return `${kelimeSinirindaKirp(sade, Math.max(20, room))} ${shortSuffix}`;
}

/**
 * Marka bir kısaltmaysa ve ad markadan hemen sonra açılımını tekrarlıyorsa
 * açılımı atar: "SSN Sports Style Nutrition Command Quadro Whey" → "SSN Command
 * Quadro Whey". Aranan kısaltma ("ssn protein tozu"); açılım yalnızca yer
 * kaplıyor ve kırpılan başlıklarda varyant kuyruğunu o yiyordu: kısa ekten
 * sonra kalan 122 çakışmanın 38'i bu kuralla ayrıştı (6 Ekim). Yalnızca başlık
 * sığmadığında çağrılıyor; sığan başlık olduğu gibi kalıyor.
 */
function kisaltmaAciliminiAt(subject: string, brand: string): string {
  const harfler = brand.replace(/[^\p{L}]/gu, '');
  if (harfler.length < 2 || harfler.length > 5 || harfler !== harfler.toLocaleUpperCase('tr')) return subject;

  const kelimeler = subject.split(/\s+/);
  const acilim = kelimeler.slice(1, 1 + harfler.length);
  if (
    kelimeler.length <= 1 + harfler.length ||
    kelimeler[0].toLocaleUpperCase('tr') !== harfler ||
    acilim.map((k) => k[0]).join('').toLocaleUpperCase('tr') !== harfler
  ) {
    return subject;
  }
  return [kelimeler[0], ...kelimeler.slice(1 + harfler.length)].join(' ');
}

/**
 * Kesme sonrası SONDA KALAN anlamsız parçalar.
 *
 * Kelime sınırından kesmek tek başına yetmiyor: ölçümde (1 Eylül, canlıdan
 * 160 sayfalık örnek) "…Command Quadro Whey 366…" ve "…Capsule 1250  120…"
 * gibi başlıklar çıktı — sayı kesildiği yerde biriminden koptuğu için tek
 * başına hiçbir şey anlatmıyor. "…Bar 45g x…" örneğinde ise yetim kalan tek
 * harf ("x") başlığı bozuk gösteriyordu.
 *
 * Yalnızca AÇIKÇA parça olanlar atılıyor: sadece rakamdan oluşan bir öbek,
 * tek harf, ya da bağlaç işareti. "45g" gibi birimiyle tam olan bir parça
 * (harf içerdiği için) korunuyor.
 */
const YETIM_PARCA = /(?:\s+[\d.,]+|\s+[a-zA-ZçğıöşüÇĞİÖŞÜ]|\s+[x×+/&–-])+$/;

/** Sonda kalan ayıraç — "2026 |…" gibi bozuk görünen başlıkları önler. */
const SARKAN_AYIRAC = /[\s|·,:;&/–—-]+$/;

/**
 * Metni `max` karakterin altına indirir, kelime ortasından kesmez ve sonda
 * yetim parça/ayıraç bırakmaz. Kırpma gerçekten olduysa sonuna "…" koyar.
 */
function kelimeSinirindaKirp(text: string, max: number): string {
  if (text.length <= max) return text;

  const kirpik = text
    .slice(0, max)
    .replace(/\s+\S*$/, '')
    .replace(YETIM_PARCA, '')
    .replace(SARKAN_AYIRAC, '');

  // Her şey elendiyse (tek kelimelik çok uzun ad) sert kesmeye dön.
  return kirpik ? `${kirpik}…` : `${text.slice(0, max)}…`;
}

/** Meta açıklamayı Google'ın kestiği sınırın altında tutar. */
export function clampDescription(text: string, max = 155): string {
  if (text.length <= max) return text;
  return text.slice(0, max).replace(/\s+\S*$/, '') + '…';
}

/**
 * Başlığı arama sonucunda kırpılmayacak uzunlukta tutar.
 *
 * Son çare güvenlik ağı: `page-meta.service.ts` bunu TÜM sayfalara uyguluyor,
 * yani `buildPageTitle`'dan geçmeyen marka/kategori sayfaları da buraya
 * düşüyor. Onların başlığı "<Marka> <Kategori> Fiyatları ve İndirimleri 2026
 * | Protein Avcısı" kalıbında ve 65 karakteri aşınca eskiden kuyruğun ORTASINDAN
 * kesiliyordu: "…İndirimleri 2026 |…". Canlıdan alınan 160 sayfalık örnekte
 * sayfaların %16'sı böyleydi ve bunlar neredeyse tamamen marka×kategori
 * sayfaları — GSC'ye göre sayfa başına en çok gösterim alan tip (26 gösterim;
 * ürün sayfası 2,7). Yani kusur en değerli sayfalarda duruyordu.
 *
 * Artık kuyruk kesilecekse tamamı atılıyor: başlık "…İndirimleri 2026" olarak
 * eksiksiz bitiyor. Site adını kaybetmek, yarım bir ayıraç bırakmaktan iyidir.
 */
export function clampTitle(text: string, max = 65): string {
  if (text.length <= max) return text;

  const ayirac = text.lastIndexOf(' | ');
  if (ayirac > 0) {
    const kuyruksuz = text.slice(0, ayirac);
    if (kuyruksuz.length <= max) return kuyruksuz;
    return kelimeSinirindaKirp(kuyruksuz, max);
  }

  return kelimeSinirindaKirp(text, max);
}

// --- Ortak yardımcılar ----------------------------------------------------

/**
 * Meta metinlerinde kullanılan fiyat biçimi.
 *
 * `deals-list` içinde satır içi yazılıydı; inceleme sayfası da aynı biçime
 * ihtiyaç duyunca ortağa taşındı. Bu depoda meta mantığının sayfalara
 * kopyalanması daha önce beş sayfada eksik etikete yol açmıştı, üçüncü bir
 * kopya çıkarmak yerine tek yer.
 *
 * tr-TR biçimlendirmesi BİLİNÇLİ: bu metin kullanıcıya gösteriliyor
 * (makineden okunan sayı değil), yani binlik/ondalık ayracı Türkçe olmalı.
 */
/**
 * Meta metinlerinde indirim yüzdesi TAM SAYI yazılıyor.
 *
 * Ham değer ondalıklı geliyor ve şablonlara doğrudan konduğunda arama
 * sonucunda "%30.8" çıkıyordu: hem NOKTA ayraçlı (Türkçe metinde virgül
 * olmalı) hem de bir SERP parçacığı için gereksiz hassasiyet. Ürün sayfası
 * açıklamasında da aynı kusur vardı, ikisi de buradan geçiyor.
 */
export function formatDiscountPercent(percent: number): string {
  return String(Math.round(percent));
}

/**
 * Metne giren yüzde: Türkçe ondalık virgül, en fazla bir hane ("%44,4"). Ham değer şablonlara ve cümlelere doğrudan
 * konuyordu ve "%44.4" çıkıyordu (7 Ekim, ana sayfanın öne çıkan fırsatında görüldü). Arama sonucu parçacığı için
 * yukarıdaki tam sayı biçimi duruyor.
 */
export function formatPercent(percent: number): string {
  return percent.toLocaleString('tr-TR', { maximumFractionDigits: 1 });
}

/**
 * Metne giren ölçü (gram): Türkçe ondalık virgül, etiketin hassasiyeti korunuyor. Ham değer doğrudan konunca
 * "4.725 g protein" yazıyordu; Türkçede bu dört bin yedi yüz yirmi beş gram demek (26 Aralık, ürün penceresinde görüldü).
 */
export function formatAmount(amount: number): string {
  return amount.toLocaleString('tr-TR', { maximumFractionDigits: 3 });
}

export function formatPriceText(price: number): string {
  return `${price.toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} TL`;
}

// --- İnceleme sayfası açıklaması ------------------------------------------

/**
 * Bir gün sayısının açıklamada ANILMAYA değer sayılması için alt sınır.
 *
 * 5 Eylül'de canlıda ölçüldü ve tasarımı bu belirledi: 4825 ürünün yalnızca
 * 515'inde 14+ günlük fiyat geçmişi var (katalog çok hızlı büyüdü, tek günde
 * 1100+ ürün eklendi). "30 günün en düşük fiyatı" ölçütü ürünlerin %95'inde
 * teknik olarak DOĞRU çıkıyor ama çoğunda 1-2 günlük veriye dayanıyor, yani
 * içi boş. Rakiplerin indirimi olmayan üründe "indirim" yazmasıyla aynı
 * aileden bir iddia olurdu; bu sitenin varlık sebebi tam olarak onu teşhir
 * etmek, o yüzden gün sayısı ancak gerçekten varsa anılıyor.
 */
const ANLAMLI_GECMIS_GUNU = 14;

/**
 * "Doğrulanmış indirim" demek için gereken en az geçmiş.
 *
 * Ayrı ve daha düşük bir eşik: indirim iddiası bir ARALIK değil, gözlenmiş
 * bir düşüş. Yine de iki günlük veriye "doğrulanmış" demek kelimenin
 * taşıyabileceğinden fazlası — ölçüldü, indirimli 71 üründen 8'i bu eşiği
 * geçiyor. Geçmeyenlerde indirim İDDİA EDİLMİYOR, sadece fiyat yazılıyor.
 */
const INDIRIM_ICIN_GEREKEN_GUN = 7;

export interface ReviewDescriptionInput {
  displayName: string;
  priceText: string;
  discountPercent: number;
  /** Kaç FARKLI günde fiyat noktamız var (aynı günün tekrarları sayılmaz). */
  gecmisGunSayisi: number;
}

/**
 * İnceleme sayfasının arama sonucu açıklaması.
 *
 * NEDEN DEĞİŞTİ: eskiden 247 sayfanın hepsinde birebir aynı cümle vardı
 * ("… gerçek fiyat geçmişi, besin değeri ve kategori karşılaştırmasına
 * dayanan bağımsız inceleme") ve içinde TEK BİR SOMUT SAYI yoktu. İnceleme
 * sayfaları sitenin en çok gösterim alan tipi (gösterimin %42'si) ama TO
 * %1,3'te kalıyordu. Arama yapan kişi ürün adını yazıp fiyat arıyor; fiyatı
 * göstermek elimizdeki en dürüst ve en güçlü koz.
 */
export function buildReviewDescription(input: ReviewDescriptionInput): string {
  const gecmisAnlamli = input.gecmisGunSayisi >= ANLAMLI_GECMIS_GUNU;
  const indirimSoylenebilir =
    input.discountPercent > 0 && input.gecmisGunSayisi >= INDIRIM_ICIN_GEREKEN_GUN;

  const kuyruk = gecmisAnlamli
    ? `${input.gecmisGunSayisi} günlük fiyat geçmişi, besin değeri ve kategori karşılaştırmasıyla bağımsız inceleme.`
    : 'Besin değeri ve kategori karşılaştırmasıyla bağımsız inceleme.';

  const bas = indirimSoylenebilir
    ? `${input.displayName} ${input.priceText} — markanın etiketine değil, kendi fiyat geçmişimize göre %${formatDiscountPercent(input.discountPercent)} doğrulanmış indirim.`
    : `${input.displayName} güncel fiyatı ${input.priceText}.`;

  return clampDescription(`${bas} ${kuyruk}`);
}
