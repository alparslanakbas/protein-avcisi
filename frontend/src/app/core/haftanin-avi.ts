import { Deal } from './deal.model';
import { parsePackageGrams } from './value-metrics';

// /haftanin-avi: haftalık Instagram afişinin ürünleri, bugünkü fiyatlarıyla (backend HaftaninAviServisi).

export interface RafAdimi {
  /** Fiyatın pencerede başladığı yer: 0 en eski gün, 1 bugünün sonu. */
  basla: number;
  fiyat: number;
}

export interface HaftaninAviUrunu {
  urun: Deal;
  /** Afişteki kısa ad, marka dahil. */
  ad: string;
  afisFiyati: number;
  /** Zemini kırpılmış görsel; yoksa ürünün kendi görseli. */
  gorsel: string | null;
  rafGunu: number;
  raf: RafAdimi[];
}

export interface HaftaninAvi {
  gun: string;
  afis: string | null;
  urunler: HaftaninAviUrunu[];
}

export type AvDurumu = 'ayni' | 'dustu' | 'yukseldi' | 'tukendi' | 'okunamadi';

/** Afişten bu yana ne oldu. Stok ve okuma önce geliyor: tükenen ya da okuyamadığımız ürünün fiyatı bir şey söylemiyor. */
export function avDurumu({ urun, afisFiyati }: Pick<HaftaninAviUrunu, 'urun' | 'afisFiyati'>): AvDurumu {
  if (urun.inStock === false) return 'tukendi';
  if (urun.isStale) return 'okunamadi';
  const fark = urun.currentPrice - afisFiyati;
  if (Math.abs(fark) < 0.01) return 'ayni';
  return fark < 0 ? 'dustu' : 'yukseldi';
}

const SAYI = ['Sıfır', 'Bir', 'İki', 'Üç', 'Dört', 'Beş', 'Altı', 'Yedi'];
const BIRI = ['', 'biri', 'ikisi', 'üçü', 'dördü', 'beşi', 'altısı', 'yedisi'];
const BIRININ = ['', 'birinin', 'ikisinin', 'üçünün', 'dördünün', 'beşinin', 'altısının', 'yedisinin'];

/** Sayfanın başındaki cümle: afişteki fiyatların kaçı hâlâ geçerli. */
export function durumCumlesi(durumlar: AvDurumu[]): string {
  const say = (durum: AvDurumu) => durumlar.filter((d) => d === durum).length;
  const [dustu, yukseldi, tukendi, okunamadi] = [say('dustu'), say('yukseldi'), say('tukendi'), say('okunamadi')];
  const duran = durumlar.length - yukseldi - tukendi - okunamadi;
  if (duran === 0) return 'Ürünlerin hiçbiri artık afişteki fiyatında değil.';

  const fiyatinda = `hâlâ afişteki fiyatında${dustu ? ' ya da daha ucuz' : ''}`;
  if (duran === durumlar.length) return `${SAYI[duran]} ürünün hepsi ${fiyatinda}.`;
  return (
    [
      `${SAYI[duran]} ürün ${fiyatinda}`,
      yukseldi && `${BIRININ[yukseldi]} fiyatı yükseldi`,
      tukendi && `${BIRI[tukendi]} tükendi`,
      okunamadi && `${BIRININ[okunamadi]} fiyatını okuyamadık`,
    ]
      .filter(Boolean)
      .join(', ') + '.'
  );
}

/**
 * Ürünün üstünde durduğu çizgi, 100 x 100 birimlik alanda. Sıfırdan başlıyor: olağan fiyat `tavan` yükseklikte, yarı
 * fiyat onun yarısında. `son`, çizginin sağ ucunun yüksekliği: fiyat etiketinin altında aynı düzeyde sürüyor.
 */
export function rafCizgisi(raf: RafAdimi[], olagan: number, tavan: number): { cizgi: string; alan: string; son: number } {
  const yukseklik = (fiyat: number) => Math.min((fiyat / olagan) * tavan, 97);
  const yuvarla = (n: number) => Math.round(n * 100) / 100;
  const cizgi =
    raf
      .map(({ basla, fiyat }, i) => {
        const y = yuvarla(100 - yukseklik(fiyat));
        return i === 0 ? `M0 ${y}` : `H${yuvarla(basla * 100)}V${y}`;
      })
      .join('') + 'H100';
  return { cizgi, alan: `${cizgi}V100H0Z`, son: yuvarla(yukseklik(raf[raf.length - 1].fiyat)) };
}

/** Etikette lira büyük, kuruş küçük yazılıyor; tam lirada kuruş yok. */
export function fiyatParcalari(fiyat: number): { lira: string; kurus: string } {
  const [lira, kurus] = fiyat
    .toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
    .split(',');
  return { lira, kurus: kurus === '00' ? '' : `,${kurus}` };
}

export function fiyatYaz(fiyat: number): string {
  const { lira, kurus } = fiyatParcalari(fiyat);
  return `${lira}${kurus} ₺`;
}

/** "300 Gr, kilosu 1.248 ₺" ya da "120 Kapsül, tanesi 5,68 ₺". Bir kiloluk pakette kilo fiyatı zaten fiyatın kendisi. */
export function boyVeBirim({ size, currentPrice }: Pick<Deal, 'size' | 'currentPrice'>): string {
  if (!size) return '';
  const boy = size.replace(/(\d)\.(\d)/, '$1,$2');
  const gram = parsePackageGrams(size);
  if (gram) return gram === 1000 ? boy : `${boy}, kilosu ${fiyatYaz(Math.round((currentPrice / gram) * 1000))}`;
  const adet = /^(\d+) (?:kapsül|tablet|softjel|saşe)$/i.exec(size)?.[1];
  return adet ? `${boy}, tanesi ${fiyatYaz(currentPrice / Number(adet))}` : boy;
}
