import { Deal } from './deal.model';
import { AvDurumu, avDurumu, boyVeBirim, durumCumlesi, fiyatYaz, rafCizgisi } from './haftanin-avi';

const urun = (alanlar: Partial<Deal>) => ({ currentPrice: 374.5, inStock: true, isStale: false, ...alanlar }) as Deal;

describe('avDurumu', () => {
  it.each<[AvDurumu, Partial<Deal>]>([
    ['ayni', {}],
    ['ayni', { inStock: null }],
    ['dustu', { currentPrice: 349 }],
    ['yukseldi', { currentPrice: 749 }],
    ['tukendi', { currentPrice: 749, inStock: false }],
    ['okunamadi', { currentPrice: 749, isStale: true }],
  ])('%s', (beklenen, alanlar) => {
    expect(avDurumu({ urun: urun(alanlar), afisFiyati: 374.5 })).toBe(beklenen);
  });
});

describe('durumCumlesi', () => {
  it.each<[string, AvDurumu[]]>([
    ['Beş ürünün hepsi hâlâ afişteki fiyatında.', ['ayni', 'ayni', 'ayni', 'ayni', 'ayni']],
    ['Üç ürünün hepsi hâlâ afişteki fiyatında ya da daha ucuz.', ['ayni', 'dustu', 'ayni']],
    ['Dört ürün hâlâ afişteki fiyatında, birinin fiyatı yükseldi.', ['ayni', 'yukseldi', 'ayni', 'ayni', 'ayni']],
    [
      'Bir ürün hâlâ afişteki fiyatında ya da daha ucuz, ikisinin fiyatı yükseldi, biri tükendi, birinin fiyatını okuyamadık.',
      ['dustu', 'yukseldi', 'yukseldi', 'tukendi', 'okunamadi'],
    ],
    ['Ürünlerin hiçbiri artık afişteki fiyatında değil.', ['yukseldi', 'yukseldi', 'tukendi']],
  ])('%s', (beklenen, durumlar) => {
    expect(durumCumlesi(durumlar)).toBe(beklenen);
  });
});

describe('rafCizgisi', () => {
  it('yarıya inen fiyat çizgiyi de yarıya indirir', () => {
    expect(rafCizgisi([{ basla: 0, fiyat: 749 }, { basla: 0.75, fiyat: 374.5 }], 749, 30)).toEqual({
      cizgi: 'M0 70H75V85H100',
      alan: 'M0 70H75V85H100V100H0Z',
      son: 15,
    });
  });

  it('olağan fiyatın çok üstündeki eski fiyat alanın dışına taşmaz', () => {
    expect(rafCizgisi([{ basla: 0, fiyat: 5000 }, { basla: 0.5, fiyat: 1000 }], 1000, 30).cizgi).toBe('M0 3H50V70H100');
  });
});

describe('metinler', () => {
  it.each([
    [374.5, '374,50 ₺'],
    [4392, '4.392 ₺'],
  ])('fiyat %s', (fiyat, beklenen) => expect(fiyatYaz(fiyat)).toBe(beklenen));

  it.each([
    ['300 Gr', 374.5, '300 Gr, kilosu 1.248 ₺'],
    ['1.95 Kg', 4392, '1,95 Kg, kilosu 2.252 ₺'],
    ['1 Kg', 807.5, '1 Kg'],
    ['120 Kapsül', 681.75, '120 Kapsül, tanesi 5,68 ₺'],
    [null, 100, ''],
  ])('boy %s', (size, currentPrice, beklenen) => expect(boyVeBirim({ size, currentPrice })).toBe(beklenen));
});
