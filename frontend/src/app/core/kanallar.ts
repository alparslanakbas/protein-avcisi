/** Her gün bir mesajla gerçek indirimleri paylaşan resmî kanallar. */
export interface Kanal {
  readonly ad: string;
  readonly adres: string;
  /** Phosphor sınıfı; "ph-fill" ile YAN YANA yazılı kalmalı, ikon alt kümesi betiği böyle buluyor. */
  readonly ikon: string;
  /** Kanalın kendi logo rengi (yalnızca ikonda, paylaş menüsündeki gibi). */
  readonly renk: string;
}

/** Altbilgideki bant, ana sayfanın girişi, ürün penceresi ve Organization.sameAs bu listeden besleniyor. */
export const KANALLAR: readonly Kanal[] = [
  { ad: 'Telegram', adres: 'https://t.me/proteinavcisi', ikon: 'ph-fill ph-telegram-logo', renk: '#2aabee' },
  { ad: 'WhatsApp', adres: 'https://whatsapp.com/channel/0029VbEYbct9Bb5ySYw7Tc0q', ikon: 'ph-fill ph-whatsapp-logo', renk: '#25d366' },
];
