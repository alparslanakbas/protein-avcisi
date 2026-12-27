import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, RESPONSE_INIT, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';

import { DealsService } from '../core/deals.service';
import { HaftaninAvi, avDurumu, boyVeBirim, durumCumlesi, fiyatParcalari, fiyatYaz, rafCizgisi } from '../core/haftanin-avi';
import { PageMetaService } from '../core/page-meta.service';
import { PriceHistoryService } from '../core/price-history.service';
import { productPath } from '../core/product-link';
import { formatRelativeTime } from '../core/relative-time';
import { takipDibiAciklamasi, takipDibiEtiketi } from '../core/takip-dibi';
import { SiteHeader } from '../site-header/site-header';

/** Olağan fiyatın çizgideki yüksekliği (%); ürün bu yükseklikte duruyor (CSS'teki --tavan ile aynı). */
const TAVAN = 30;

/**
 * Haftalık Instagram afişinin canlı hâli: aynı ürünler, bugünkü fiyatlarıyla. Afişteki fiyat sonradan değişmişse sayfa
 * bunu söylüyor. Dizine kapalı ve site haritasında yok: gelen kişi afişi görüp profildeki bağlantıya basmış oluyor.
 */
@Component({
  selector: 'app-haftanin-avi-page',
  imports: [RouterLink, SiteHeader],
  templateUrl: './haftanin-avi-page.html',
  styleUrl: './haftanin-avi-page.css',
})
export class HaftaninAviPage implements OnInit {
  private readonly dealsService = inject(DealsService);
  private readonly priceHistoryService = inject(PriceHistoryService);
  private readonly pageMeta = inject(PageMetaService);
  private readonly responseInit = inject(RESPONSE_INIT, { optional: true });

  protected readonly durum = signal<'yukleniyor' | 'hazir' | 'yok' | 'hata'>('yukleniyor');
  private readonly liste = signal<HaftaninAvi | null>(null);

  /** Afişin günü, başlıktaki gibi iki parça: "27" ve "Aralık". */
  protected readonly gun = computed(() => {
    const liste = this.liste();
    return liste ? gunAy(liste.gun) : null;
  });

  protected readonly urunler = computed(() =>
    (this.liste()?.urunler ?? []).map((u) => {
      const durum = avDurumu(u);
      return {
        ...u,
        durum,
        // Fiyat hâlâ av değilse etiket sarı kalmıyor, "en düşük" rozeti de yok.
        gecerli: durum === 'ayni' || durum === 'dustu',
        ad: u.ad.startsWith(`${u.urun.brandName} `) ? u.ad.slice(u.urun.brandName.length + 1) : u.ad,
        boy: boyVeBirim(u.urun),
        fiyat: fiyatParcalari(u.urun.currentPrice),
        yuzde: Math.round(u.urun.discountPercent),
        cizgi: u.raf.length ? rafCizgisi(u.raf, u.urun.referencePrice, TAVAN) : null,
        yol: productPath(u.urun),
        magaza: this.priceHistoryService.goToStoreUrl(u.urun.productId, u.urun.storeUrl),
      };
    }),
  );

  protected readonly ozet = computed(() => durumCumlesi(this.urunler().map((u) => u.durum)));

  protected readonly fiyatYaz = fiyatYaz;
  protected readonly formatRelativeTime = formatRelativeTime;
  protected readonly takipDibiEtiketi = takipDibiEtiketi;
  protected readonly takipDibiAciklamasi = takipDibiAciklamasi;

  ngOnInit(): void {
    this.baslikYaz(null);
    this.dealsService.getHaftaninAvi().subscribe({
      next: (liste) => {
        this.liste.set(liste);
        this.durum.set(liste.urunler.length ? 'hazir' : 'yok');
        this.baslikYaz(liste);
      },
      error: (hata: HttpErrorResponse) => {
        this.durum.set(hata.status === 404 ? 'yok' : 'hata');
        // Geçici hata 200 ile dönerse SSR önbelleği boş sayfayı bir dakika boyunca herkese verir.
        if (this.responseInit && hata.status !== 404) this.responseInit.status = 503;
      },
    });
  }

  protected magazaTiklamasi(productId: number): void {
    this.priceHistoryService.trackStoreClick(productId);
  }

  private baslikYaz(liste: HaftaninAvi | null): void {
    const { gun, ay } = liste ? gunAy(liste.gun) : { gun: '', ay: '' };
    this.pageMeta.set({
      title: 'Haftanın Avı: Gerçekten Ucuzlayan Takviyeler | Protein Avcısı',
      ogTitle: liste ? `Haftanın Avı, ${gun} ${ay}` : undefined,
      description: 'Her salı, fiyatı son 60 günün en düşüğüne inen birkaç takviye. Fiyatlar bu sayfada güncel kalıyor.',
      canonicalPath: '/haftanin-avi',
      ogImage: liste?.afis ?? undefined,
      noIndex: true,
    });
  }
}

function gunAy(iso: string): { gun: string; ay: string } {
  const [gun, ay] = new Intl.DateTimeFormat('tr-TR', { day: 'numeric', month: 'long', timeZone: 'UTC' })
    .format(new Date(`${iso}T00:00:00Z`))
    .split(' ');
  return { gun, ay };
}
