import { URUN_FILTRELERI, UrunFiltresi } from './yonetim.service';

export interface UrunFiltreKutusu {
  ad: UrunFiltresi;
  etiket: string;
  /** Kutunun üstüne gelince çıkan açıklama; neyi listelediği tek bakışta belli değilse. */
  aciklama?: string;
}

/**
 * Ürün listesinin kutucukları, ekrandaki sırasıyla. Şablon bunları döngüyle çiziyor:
 * yeni bir filtre buraya ve servisteki URUN_FILTRELERI'ne bir satır ekler, sayfanın
 * kendisine dokunmaz (sayfa dosyaları satır tavanında).
 */
export const URUN_FILTRE_KUTULARI: readonly UrunFiltreKutusu[] = [
  { ad: 'yalnizGizli', etiket: 'Yalnızca gizliler' },
  { ad: 'eksikBesin', etiket: 'Besin değeri eksik' },
  { ad: 'kategorisiz', etiket: 'Kategorisiz' },
  {
    ad: 'elleGirilmeli',
    etiket: 'Elle girilmeli',
    aciklama:
      'Besin değeri yok ve hiçbir otomatik kaynak artık dolduramaz: normal tarama doldurmadı, detay tamamlama da bu satıra gelmeyecek ya da bakıp bulamadı. Bunları yalnızca bir kişi doldurabilir.',
  },
  {
    ad: 'elleGirilmis',
    etiket: 'Elle girilmiş',
    aciklama:
      "Kategorisi ya da besin değeri buradan girilmiş ürünler; 'bu üründe tablo yok' denenler de burada.",
  },
  {
    ad: 'botDoldurdu',
    etiket: 'Bot doldurdu',
    aciklama:
      'Besin değerini besin botu yazmış, kimsenin düzeltmediği ürünler: gözle kontrol için. Okunduğu yer satırdaki bağlantıda. Değer doğruysa da kaydet: kaydedilen satır bu listeden düşer.',
  },
];

/** Bütün kutucuklar kapalı. */
export function kapaliFiltreler(): Record<UrunFiltresi, boolean> {
  return Object.fromEntries(URUN_FILTRELERI.map((f) => [f, false])) as Record<UrunFiltresi, boolean>;
}

/**
 * Besin botunun kaynak notu: "bot:etiket https://…" → { tur: 'etiket', adres: 'https://…' }.
 * Bot kaynağı değilse null. Adres yalnız http(s) ise verilir: not bir web sayfasından
 * okunan metinle yazılıyor, bağlantıya başka bir şema girmesin.
 */
export function botKaynagi(kaynak: string | null | undefined): { tur: string; adres: string | null } | null {
  const eslesme = /^bot:(\S+)(?:\s+(\S.*))?$/.exec(kaynak?.trim() ?? '');
  if (!eslesme) return null;
  const adres = eslesme[2]?.trim() ?? '';
  return { tur: eslesme[1], adres: /^https?:\/\//i.test(adres) ? adres : null };
}
