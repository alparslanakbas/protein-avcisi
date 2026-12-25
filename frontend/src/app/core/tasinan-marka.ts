// Başka bir marka kaydıyla birleştirilen markanın eski adresleri, yeni markanın aynı sayfasına kalıcı (301) gidiyor.
//
// Provitamin 17 Ekim 2026'dan beri ProteinOcean'ı "Protein ocn" yazıyor; tarama bunu yeni bir marka sanmıştı. İki kayıt
// 25 Aralık'ta birleşti. Erişim günlüğünde eski markanın 164 adresi vardı: indirim kodu, iki kategori ve
// karşılaştırmalar. Yönlendirme olmadan hepsi 404'e düşerdi. Ötekiler de aynı gün, aynı sebeple birleşti;
// "Kampanyalar" bir marka değil, proteinim.com'un paketlerini koyduğu etiketti.
const TASINAN_MARKALAR: ReadonlyMap<string, string> = new Map([
  ['protein-ocn', 'proteinocean'],
  ['just-nutrition', 'just'],
  ['olimp-sport-nutrition', 'olimp'],
  ['trec-nutrition', 'trec'],
  ['nutrever-bcaa-powder', 'nutrever'],
  ['nutrever-creatine', 'nutrever'],
  ['reflex', 'reflex-nutrition'],
  ['burugge', 'brugge'],
  ['kampanyalar', 'proteinim'],
]);

const MARKA_YOLU = /^\/marka\/([^/]+)(\/[^/]+)?\/?$/;
const KARSILASTIRMA_YOLU = /^\/karsilastir\/([^/]+?)-vs-([^/]+?)\/?$/;

/** Yeni adres; taşınan marka yoksa null. */
export function tasinanMarkaHedefi(yol: string, adres: string): string | null {
  const sorgu = new URL(adres, 'http://yerel').search;

  const marka = MARKA_YOLU.exec(yol);
  if (marka) {
    const yeni = TASINAN_MARKALAR.get(marka[1]);
    return yeni ? `/marka/${yeni}${marka[2] ?? '/indirim-kodu'}${sorgu}` : null;
  }

  const cift = KARSILASTIRMA_YOLU.exec(yol);
  if (!cift) return null;
  const yeniler = [cift[1], cift[2]].map((slug) => TASINAN_MARKALAR.get(slug) ?? slug);
  if (yeniler[0] === cift[1] && yeniler[1] === cift[2]) return null;
  // Eski iki kaydın birbiriyle karşılaştırması: artık tek marka.
  if (yeniler[0] === yeniler[1]) return `/marka/${yeniler[0]}/indirim-kodu${sorgu}`;
  // Karşılaştırmanın tek adresi alfabetik sıralı olan (bkz. server.ts site haritası).
  return `/karsilastir/${yeniler.sort().join('-vs-')}${sorgu}`;
}
