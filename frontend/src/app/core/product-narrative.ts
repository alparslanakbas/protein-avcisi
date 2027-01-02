import { Deal } from './deal.model';
import { displayName } from './display-name';
import { formatAmount, formatPercent } from './meta-description';
import { takipBaslangici } from './takip-dibi';
import {
  PROTEIN_REFERENCE_GRAMS,
  pricePerServing,
  proteinRatioPercent,
  proteinReferenceCost,
  servingsInPackage,
} from './value-metrics';

/**
 * Ürün sayfasının kendi ölçümlerimizden üretilen anlatı bölümü.
 *
 * NEDEN VAR: Search Console, taradığı ürün sayfalarının bir kısmını dizine
 * eklemiyordu ("Tarandı - şu anda dizine eklenmiş değil"). Ölçtük: ürün
 * sayfaları birbirine %47,7 benziyor ve ~300 kelimeydi. Sebebi, markanın
 * tanıtım metnini (kopya içerik olduğu için) kaldırdıktan sonra geriye
 * yalnızca şablon bir etiket-değer listesi kalmasıydı — sayfalarda değişen
 * tek şey sayılardı.
 *
 * Buradaki cümleler yalnızca sayıları değil, YAPILARI da veriye göre
 * değiştiriyor: fiyatı hiç oynamamış bir ürünle 30 günün dibindeki bir ürün
 * tamamen farklı cümleler alıyor. Böylece her sayfa gerçekten farklılaşıyor.
 *
 * Tamamı kendi ölçümümüz — markadan kopyalanan tek kelime yok, ve
 * hesaplanamayan hiçbir şey için cümle kurulmuyor (uydurma yok).
 */

const priceFormatter = new Intl.NumberFormat('tr-TR', {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

const ratingFormatter = new Intl.NumberFormat('tr-TR', {
  minimumFractionDigits: 1,
  maximumFractionDigits: 2,
});

function price(value: number): string {
  return `${priceFormatter.format(value)} ₺`;
}

/** Fiyat hikâyesi — ürünün geçmişine göre tamamen farklı cümleler. */
function priceParagraph(deal: Deal, discountEventCount?: number): string {
  const name = displayName(deal.productName);
  const sentences: string[] = [];

  if (deal.isAtThirtyDayLow) {
    sentences.push(
      deal.lowestSince
        ? `${name}, şu anda ${price(deal.currentPrice)} ile takibe başladığımız ${takipBaslangici(deal.lowestSince)} tarihinden beri ölçtüğümüz en düşük seviyede.`
        : `${name}, şu anda ${price(deal.currentPrice)} ile son 30 günde ölçtüğümüz en düşük seviyede.`,
    );
    sentences.push(
      `Düşüşten önceki olağan fiyatını ${price(deal.referencePrice)} olarak ölçtük; bugünkü fiyat bunun %${formatPercent(deal.discountPercent)} altında.`,
    );
  } else if (deal.discountPercent > 0) {
    sentences.push(
      `${name} şu anda ${price(deal.currentPrice)}. Düşüşten önceki olağan fiyatını ${price(deal.referencePrice)} olarak ölçtük; bugünkü fiyat bunun %${formatPercent(deal.discountPercent)} altında.`,
    );
  } else {
    sentences.push(
      `${name} şu anda ${price(deal.currentPrice)}; kendi fiyat geçmişimize göre bu, gerçek bir indirim değil.`,
    );
  }

  if (discountEventCount !== undefined && discountEventCount > 0) {
    sentences.push(
      discountEventCount === 1
        ? 'Takip ettiğimiz dönemde fiyatı bir kez düştü.'
        : `Takip ettiğimiz dönemde fiyatı ${discountEventCount} kez düştü.`,
    );
  }

  // Mağazanın kendi "eski fiyat" etiketi bizim ölçümümüzden ayrı tutuluyor:
  // sitenin bütün değer önerisi bu ayrımın üstüne kurulu.
  if (deal.storeOldPrice !== null && deal.storeDiscountPercent !== null) {
    sentences.push(
      `${deal.seller ?? deal.brandName} kendi sitesinde eski fiyatı ${price(deal.storeOldPrice)} olarak gösteriyor (%${formatPercent(deal.storeDiscountPercent ?? 0)} indirim); bu mağazanın beyanı, bizim doğruladığımız düşüş yukarıdaki referansa dayanıyor.`,
    );
  }

  return sentences.join(' ');
}

/** Paket ekonomisi — yalnızca gerçek porsiyon verisi varsa. */
function economicsParagraph(deal: Deal): string | null {
  const servings = servingsInPackage(deal);
  const perServing = pricePerServing(deal);
  if (servings === null || perServing === null) return null;

  const sentences: string[] = [];
  const source =
    deal.servingsPerPackage !== null
      ? `Paketten ${Math.round(servings)} servis çıktığı belirtiliyor`
      : `${deal.size} paket ve ${formatAmount(deal.servingSizeGrams!)} g porsiyona göre paketten yaklaşık ${Math.round(servings)} servis çıkıyor`;
  sentences.push(`${source}, yani servis başına ${price(perServing)} düşüyor.`);

  const ratio = proteinRatioPercent(deal);
  const refCost = proteinReferenceCost(deal);
  if (deal.proteinPerServingGrams !== null && ratio !== null) {
    sentences.push(
      `Porsiyon başına ${formatAmount(deal.proteinPerServingGrams)} g protein var; porsiyonun protein oranı %${ratio}.`,
    );
    if (refCost !== null) {
      sentences.push(
        `${PROTEIN_REFERENCE_GRAMS} g proteine ulaşmanın maliyeti bu üründe ${price(refCost)}.`,
      );
    }
  }

  return sentences.join(' ');
}

/** Mağazanın kendi müşteri puanı — bizim değerlendirmemiz olmadığı açıkça yazılı. */
function ratingParagraph(deal: Deal): string | null {
  if (deal.ratingValue === null || deal.ratingCount === null) return null;
  // Uzun bir sorumluluk cümlesi her üründe birebir tekrarlanıyordu ve
  // sayfaları birbirine benzetiyordu; açıklamanın tamamı zaten
  // /nasil-calisiyoruz sayfasında. Burada yalnızca kaynağı belirtiyoruz.
  return (
    `${deal.seller ?? deal.brandName} kendi sitesinde bu ürüne ${deal.ratingCount} değerlendirme ile ` +
    `5 üzerinden ${ratingFormatter.format(deal.ratingValue)} ortalama veriyor (mağazanın müşteri puanı, bizim değil).`
  );
}

/**
 * Neyi ölçemediğimizi de söylüyoruz — eksik veriyi sessizce gizlemiyoruz.
 * "Marka paylaşmıyor" demiyoruz: bulamamış olmamız paylaşmadığını göstermez.
 */
function limitationsParagraph(deal: Deal): string | null {
  const missing: string[] = [];
  if (deal.servingSizeGrams === null && deal.servingsPerPackage === null) {
    missing.push('porsiyon bilgisi');
  }
  if (!deal.nutritionJson) missing.push('besin değeri tablosu');
  if (missing.length === 0) return null;

  return (
    `Bu ${deal.brandName} ürünü için güvenebileceğimiz bir ${missing.join(' ve ')} bulamadık. ` +
    'Bu yüzden ilgili hesaplamaları burada göremiyorsun — tahmini bir değer üretmek yerine ' +
    'alanı boş bırakmayı tercih ediyoruz.'
  );
}

/**
 * Besin değeri tablosundan üretilen cümle. Ürünler arasında en çok değişen
 * veri bu (her ürünün tablosu farklı satırlar taşıyor), bu yüzden sayfayı
 * ayırt etmekte en güçlü katkıyı sağlıyor. Kaynağı "markanın etiketi" diye
 * yazılmıyor: tabloların bir kısmı mağaza sayfalarından okunuyor.
 */
function nutritionParagraph(deal: Deal): string | null {
  if (!deal.nutritionJson) return null;

  let rows: Record<string, string>;
  try {
    rows = JSON.parse(deal.nutritionJson) as Record<string, string>;
  } catch {
    return null;
  }

  // Ölçü satırları besin değil. "Değerler: 100 g başına" tablonun porsiyon için yazılmadığını söylüyor; "25 g porsiyonda
  // protein 80 g" cümlesi yanlıştı, 80 g 100 gramdaki miktar.
  const taban = rows['Değerler'];
  const porsiyon = rows['Porsiyon'];
  const entries = Object.entries(rows).filter(([k, v]) => k && v && k !== 'Değerler' && k !== 'Porsiyon');
  if (entries.length === 0) return null;

  const listed = entries.slice(0, 6).map(([k, v]) => `${k.toLowerCase()} ${v}`);
  const extra = entries.length > 6 ? ` Tabloda toplam ${entries.length} satır var.` : '';

  let olcu: string;
  if (taban) olcu = taban;
  else if (deal.servingSizeGrams !== null) olcu = `${formatAmount(deal.servingSizeGrams)} g porsiyonda`;
  else if (porsiyon) olcu = `bir porsiyonda (${porsiyon})`;
  // Kaynak değerlerin ne kadarı için yazıldığını söylemiyorsa cümle de söylemiyor.
  else return `Besin tablosunda ${listed.join(', ')} yazıyor.${extra}`;

  return `Besin tablosuna göre ${olcu} ${listed.join(', ')} bulunuyor.${extra}`;
}

export function buildProductNarrative(deal: Deal, discountEventCount?: number): string[] {
  const paragraphs: (string | null)[] = [
    priceParagraph(deal, discountEventCount),
    economicsParagraph(deal),
    nutritionParagraph(deal),
    ratingParagraph(deal),
    limitationsParagraph(deal),
    // Jenerik bir kapanış cümlesi bilinçli olarak YOK: her üründe birebir
    // aynı olduğu için sayfaları birbirine benzetmekten başka işe yaramıyordu.
  ];

  return paragraphs.filter((p): p is string => p !== null);
}
