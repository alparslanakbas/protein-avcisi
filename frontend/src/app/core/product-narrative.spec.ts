import { Deal } from './deal.model';
import { buildProductNarrative } from './product-narrative';

function besinCumlesi(tablo: Record<string, string>, ustuneYaz: Partial<Deal> = {}): string | undefined {
  const deal = {
    productId: 1,
    productName: 'Test',
    brandName: 'TestMarka',
    category: 'protein-tozu',
    size: '400 Gr',
    servingSizeGrams: null,
    servingsPerPackage: null,
    proteinPerServingGrams: null,
    ratingValue: null,
    ratingCount: null,
    currentPrice: 100,
    referencePrice: 100,
    discountPercent: 0,
    storeOldPrice: null,
    storeDiscountPercent: null,
    scrapedAt: new Date().toISOString(),
    isAtThirtyDayLow: false,
    nutritionJson: JSON.stringify(tablo),
    ...ustuneYaz,
  } as Deal;
  return buildProductNarrative(deal).find((p) => p.startsWith('Besin tablosu'));
}

describe('buildProductNarrative — paket ekonomisi', () => {
  it('gramı virgülle yazıyor ve protein oranına sayıya göre değişen ek takmıyor', () => {
    const deal = {
      productId: 1,
      productName: 'Test',
      brandName: 'TestMarka',
      category: 'protein-tozu',
      size: '900 Gr',
      servingSizeGrams: 22.5,
      servingsPerPackage: null,
      proteinPerServingGrams: 20.25,
      ratingValue: null,
      ratingCount: null,
      currentPrice: 900,
      referencePrice: 900,
      discountPercent: 0,
      storeOldPrice: null,
      storeDiscountPercent: null,
      scrapedAt: new Date().toISOString(),
      isAtThirtyDayLow: false,
      nutritionJson: null,
    } as Deal;
    const metin = buildProductNarrative(deal).join(' ');
    expect(metin).toContain('900 Gr paket ve 22,5 g porsiyona göre paketten yaklaşık 40 servis çıkıyor');
    expect(metin).toContain('Porsiyon başına 20,25 g protein var; porsiyonun protein oranı %90.');
  });
});

describe('buildProductNarrative — bulunamayan bilgi', () => {
  // "Marka paylaşmıyor" yazıyordu; bulamamış olmamız markanın paylaşmadığını göstermez (2 Ocak 2027).
  const anlat = (ustuneYaz: Partial<Deal>) =>
    buildProductNarrative({
      brandName: 'TestMarka',
      productName: 'Test',
      currentPrice: 100,
      referencePrice: 100,
      servingSizeGrams: null,
      servingsPerPackage: null,
      proteinPerServingGrams: null,
      ratingValue: null,
      ratingCount: null,
      nutritionJson: null,
      scrapedAt: new Date().toISOString(),
      ...ustuneYaz,
    } as Deal).join(' ');

  it('eksiği markaya yüklemiyor, bulamadığımızı söylüyor', () => {
    const metin = anlat({});
    expect(metin).toContain('Bu TestMarka ürünü için güvenebileceğimiz bir porsiyon bilgisi ve besin değeri tablosu bulamadık.');
    expect(metin).not.toContain('paylaşmıyor');
  });

  it('yalnızca eksik olanı sayıyor, ikisi de varsa cümle kurmuyor', () => {
    expect(anlat({ servingSizeGrams: 30 })).toContain('güvenebileceğimiz bir besin değeri tablosu bulamadık.');
    expect(anlat({ servingSizeGrams: 30, nutritionJson: '{"Protein":"24 g"}' })).not.toContain('bulamadık');
  });
});

describe('buildProductNarrative — sözün sahibi', () => {
  // Eski fiyatı ve puanı gösteren yer ürünün satıldığı mağaza; bayi ürününde markanın adı yazıyordu (2 Ocak 2027).
  const anlat = (ustuneYaz: Partial<Deal>) =>
    buildProductNarrative({
      brandName: 'SSN',
      productName: 'Test',
      currentPrice: 100,
      referencePrice: 100,
      servingSizeGrams: null,
      servingsPerPackage: 30,
      proteinPerServingGrams: null,
      storeOldPrice: 150,
      storeDiscountPercent: 33,
      ratingValue: 4.5,
      ratingCount: 10,
      nutritionJson: null,
      scrapedAt: new Date().toISOString(),
      ...ustuneYaz,
    } as Deal).join(' ');

  it('bayi ürününde bayiyi, markanın kendi ürününde markayı söylüyor', () => {
    const bayide = anlat({ seller: 'proteinim.com' });
    expect(bayide).toContain('proteinim.com kendi sitesinde eski fiyatı');
    expect(bayide).toContain('proteinim.com kendi sitesinde bu ürüne');
    expect(bayide).not.toContain('SSN kendi sitesinde');

    const kendinde = anlat({ seller: null });
    expect(kendinde).toContain('SSN kendi sitesinde eski fiyatı');
    expect(kendinde).toContain('SSN kendi sitesinde bu ürüne');
  });

  it('paketteki servis sayısını markaya söyletmiyor, sayı bayiden ya da araştırmadan da gelebiliyor', () => {
    expect(anlat({})).toContain('Paketten 30 servis çıktığı belirtiliyor, yani servis başına');
    expect(anlat({})).not.toContain('SSN paketten');
  });
});

describe('buildProductNarrative — besin cümlesinin ölçüsü', () => {
  // ProteinOcean Pea Protein'in canlıdaki kaydı: porsiyon 25 g, tablo 100 g için. Cümle "25 g porsiyonda protein
  // 80 g" diyordu (25 Aralık 2026).
  it('100 g için yazılan tabloda porsiyon bilinse de 100 grama göre diyor', () => {
    expect(
      besinCumlesi({ Değerler: '100 g başına', Enerji: '405 kcal', Protein: '80 g' }, { servingSizeGrams: 25 }),
    ).toBe('Besin tablosuna göre 100 g başına enerji 405 kcal, protein 80 g bulunuyor.');
  });

  it('porsiyonu gram olarak bilinen üründe porsiyonu söylüyor, ölçü satırını tekrarlamıyor', () => {
    expect(
      besinCumlesi({ Porsiyon: '30 g', Enerji: '120 kcal', Protein: '24 g' }, { servingSizeGrams: 30 }),
    ).toBe('Besin tablosuna göre 30 g porsiyonda enerji 120 kcal, protein 24 g bulunuyor.');
  });

  it('kapsülde porsiyonu etiketteki yazımıyla veriyor', () => {
    expect(besinCumlesi({ Porsiyon: '2 kapsül', Magnezyum: '200 mg' })).toBe(
      'Besin tablosuna göre bir porsiyonda (2 kapsül) magnezyum 200 mg bulunuyor.',
    );
  });

  it('kaynak ölçü vermiyorsa porsiyon iddiası kurmuyor', () => {
    expect(besinCumlesi({ Enerji: '389 kcal', Protein: '19 g' })).toBe(
      'Besin tablosunda enerji 389 kcal, protein 19 g yazıyor.',
    );
  });
});
