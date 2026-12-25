import { tasinanMarkaHedefi } from './tasinan-marka';

const hedef = (adres: string) => tasinanMarkaHedefi(adres.split('?')[0], adres);

describe('tasinanMarkaHedefi', () => {
  it('marka sayfalarını yeni markanın aynı sayfasına götürür', () => {
    expect(hedef('/marka/protein-ocn/indirim-kodu')).toBe('/marka/proteinocean/indirim-kodu');
    expect(hedef('/marka/protein-ocn/protein-tozu')).toBe('/marka/proteinocean/protein-tozu');
    // Kısaltılmış adres iki yönlendirme zincirine girmeden.
    expect(hedef('/marka/protein-ocn')).toBe('/marka/proteinocean/indirim-kodu');
    expect(hedef('/marka/protein-ocn/')).toBe('/marka/proteinocean/indirim-kodu');
  });

  it('karşılaştırmada çifti yeniden alfabetik sıralar', () => {
    expect(hedef('/karsilastir/hiq-vs-protein-ocn')).toBe('/karsilastir/hiq-vs-proteinocean');
    expect(hedef('/karsilastir/protein-ocn-vs-ssn')).toBe('/karsilastir/proteinocean-vs-ssn');
    // "protein-house", "protein-ocn"den önce ama "proteinocean"dan da önce; "protein-xl" ise arada kalıyor.
    expect(hedef('/karsilastir/protein-ocn-vs-protein-xl')).toBe('/karsilastir/protein-xl-vs-proteinocean');
  });

  it('iki kaydın birbiriyle karşılaştırması marka sayfasına gider', () => {
    expect(hedef('/karsilastir/protein-ocn-vs-proteinocean')).toBe('/marka/proteinocean/indirim-kodu');
  });

  it('adı yeni markanın başında geçen eski markayı da çözer', () => {
    expect(hedef('/marka/reflex/kreatin')).toBe('/marka/reflex-nutrition/kreatin');
    expect(hedef('/marka/reflex-nutrition/kreatin')).toBeNull();
    expect(hedef('/karsilastir/reflex-vs-reflex-nutrition')).toBe('/marka/reflex-nutrition/indirim-kodu');
    // İki tarafı da taşınmış çift tek yönlendirmede.
    expect(hedef('/karsilastir/burugge-vs-trec-nutrition')).toBe('/karsilastir/brugge-vs-trec');
  });

  it('sorgu parametrelerini korur', () => {
    expect(hedef('/marka/protein-ocn/indirim-kodu?utm_source=x')).toBe('/marka/proteinocean/indirim-kodu?utm_source=x');
  });

  it('başka adrese dokunmaz', () => {
    expect(hedef('/marka/proteinocean/indirim-kodu')).toBeNull();
    expect(hedef('/karsilastir/hiq-vs-ssn')).toBeNull();
    expect(hedef('/karsilastir-urun/12-vs-34')).toBeNull();
    expect(hedef('/marka/protein-ocn/a/b')).toBeNull();
    expect(hedef('/urun/12/protein-ocn')).toBeNull();
  });
});
