import { PricePerGramItem } from './price-per-gram.model';
import { matchesSearch } from './search-normalize';

export interface DosageRow {
  product: PricePerGramItem;
  daysSupply: number;
  costPerDay: number;
}

/**
 * Takviye dozu sayfasının tablosu: seçilen günlük doza göre her paket kaç gün yetiyor, günü kaça geliyor.
 *
 * Ürünler sunucudan gram fiyatına göre geliyor; günlük maliyetin sırası da o, yeniden sıralanmıyor.
 *
 * Aynı markanın aynı ağırlık ve fiyattaki ürünleri tek satır: aromalar ve bayiler ayrı kayıt, dört bayide satılan bir
 * kreatin ilk sayfanın üçte birini dolduruyordu. Birleştirme aramadan SONRA, yoksa aroma adıyla arayan ürününü
 * bulamazdı. Sunucu stokta olanı öne koyduğu için kalan satır, varsa, stokta olan ürün.
 */
export function dosageRows(
  products: readonly PricePerGramItem[],
  dailyGrams: number,
  query: string,
  brands: ReadonlySet<string>,
): DosageRow[] {
  if (!(dailyGrams > 0)) return [];

  const seen = new Set<string>();
  const rows: DosageRow[] = [];
  for (const product of products) {
    if (brands.size > 0 && !brands.has(product.brandName)) continue;
    if (!matchesSearch(`${product.brandName} ${product.productName}`, query)) continue;

    const daysSupply = product.packageGrams / dailyGrams;
    if (daysSupply < 1) continue;

    const key = `${product.brandName}|${product.packageGrams}|${product.currentPrice}`;
    if (seen.has(key)) continue;
    seen.add(key);
    rows.push({ product, daysSupply, costPerDay: product.currentPrice / daysSupply });
  }
  return rows;
}

/**
 * Sayfanın altındaki örnek karşılaştırmalar: listenin başındaki ürünler ikişer ikişer, her markadan bir tane.
 *
 * Eskiden rastgele seçiliyordu. Liste kategorinin tamamına çıkınca her sunucu yanıtı kırk bin olası çiftten üç yeni
 * bağlantı üretirdi; arama motoru dizine girmeyen sayfaları tarardı.
 */
export function examplePairs(
  products: readonly PricePerGramItem[],
  dailyGrams: number,
): [PricePerGramItem, PricePerGramItem][] {
  const brands = new Set<string>();
  const best = dosageRows(products, dailyGrams, '', new Set())
    .map((row) => row.product)
    .filter((p) => p.inStock !== false && !brands.has(p.brandName) && brands.add(p.brandName))
    .slice(0, 6);

  const pairs: [PricePerGramItem, PricePerGramItem][] = [];
  for (let i = 0; i + 1 < best.length; i += 2) pairs.push([best[i], best[i + 1]]);
  return pairs;
}
