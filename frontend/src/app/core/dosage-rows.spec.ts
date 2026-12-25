import { dosageRows, examplePairs } from './dosage-rows';
import { PricePerGramItem } from './price-per-gram.model';

let id = 0;
const urun = (brandName: string, productName: string, packageGrams: number, currentPrice: number, inStock: boolean | null = true): PricePerGramItem => ({
  productId: ++id,
  productName,
  brandName,
  imageUrl: null,
  packageGrams,
  currentPrice,
  inStock,
});

describe('dosageRows', () => {
  // Sunucunun verdiği sıra: gram fiyatı, eşitse stokta olan önce.
  const urunler = [
    urun('Kingsize', 'Creatine Powder 1000 Gr', 1000, 999),
    urun('Kingsize', 'KİNGSİZE CREATINE POWDER 1000 GR', 1000, 999),
    urun('SSN', 'Raw Creatine 1000 gram', 1000, 999),
    urun('ProteinOcean', 'PROTEİNOCEAN CREATINE 300 GR ÇİLEK', 300, 400),
    urun('ProteinOcean', 'PROTEİNOCEAN CREATINE 300 GR LİMON', 300, 400, false),
    urun('Prime', 'CREATİNE 3 GR - 1 ADET', 3, 25),
  ];

  it('günlük maliyeti ve kaç gün yeteceğini hesaplar, sunucunun sırasını korur', () => {
    const satirlar = dosageRows(urunler, 5, '', new Set());

    expect(satirlar.map((s) => [s.product.brandName, s.daysSupply, s.costPerDay])).toEqual([
      ['Kingsize', 200, 4.995],
      ['SSN', 200, 4.995],
      ['ProteinOcean', 60, 400 / 60],
    ]);
  });

  it('aynı ürünün aromalarını ve bayilerini tek satır yapar ama aroma adıyla aranınca bulur', () => {
    expect(dosageRows(urunler, 5, '', new Set()).filter((s) => s.product.brandName === 'ProteinOcean')).toHaveLength(1);
    expect(dosageRows(urunler, 5, 'limon', new Set()).map((s) => s.product.productName)).toEqual([
      'PROTEİNOCEAN CREATINE 300 GR LİMON',
    ]);
  });

  it('Türkçe büyük harfli adı küçük harfle ve marka adıyla bulur', () => {
    expect(dosageRows(urunler, 5, 'protein ocean cilek', new Set())).toHaveLength(1);
    expect(dosageRows(urunler, 5, 'ssn', new Set())).toHaveLength(1);
  });

  it('marka süzgecini uygular; bir güne yetmeyen paketi ve geçersiz dozu listelemez', () => {
    expect(dosageRows(urunler, 5, '', new Set(['SSN'])).map((s) => s.product.brandName)).toEqual(['SSN']);
    expect(dosageRows(urunler, 3, '', new Set(['Prime']))).toHaveLength(1);
    expect(dosageRows(urunler, 0, '', new Set())).toEqual([]);
    expect(dosageRows(urunler, NaN, '', new Set())).toEqual([]);
  });

  it('örnek karşılaştırmalar listenin başından, her markadan stokta olan bir ürünle kurulur', () => {
    const ciftler = examplePairs(
      [urun('Tükenen', 'Kreatin 500 Gr', 500, 100, false), ...urunler, urun('HIQ', 'HIQ Creatine 240g', 240, 500)],
      5,
    );

    expect(ciftler.map((c) => c.map((p) => p.brandName))).toEqual([
      ['Kingsize', 'SSN'],
      ['ProteinOcean', 'HIQ'],
    ]);
    expect(examplePairs([urunler[0]], 5)).toEqual([]);
  });
});
