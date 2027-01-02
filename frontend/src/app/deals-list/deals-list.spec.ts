import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { ThemeService } from '../core/theme.service';
import { DealsList } from './deals-list';

function sayfayiAc() {
  TestBed.configureTestingModule({
    imports: [DealsList],
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      // Gerçeği kurulurken window.matchMedia çağırıyor, jsdom'da yok.
      { provide: ThemeService, useValue: { preference: signal('system') } },
    ],
  });
  const ekran = TestBed.createComponent(DealsList);
  ekran.detectChanges(); // sayfa açılıyor: adresteki durum yazmaya başlamadan önce okunmuş oluyor
  return ekran;
}

// Ana sayfa mağaza kampanyaları sekmesiyle açılıyor. Kutuya yazılan arama da yalnız orada yapılıyordu: sitede 319 ürünü
// bulunan "proteinocean" iki ziyaretçiye boş sayfa göstermişti (erişim kaydı, 27 Aralık).
describe('DealsList - arama kutusu', () => {
  let sayfa: any;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    sayfa = sayfayiAc().componentInstance;
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => vi.useRealTimers());

  // Her adımdan sonra yazma gecikmesi ve adres güncellemesi bitiyor.
  const yap = async (adim: () => void) => {
    adim();
    await vi.advanceTimersByTimeAsync(1000);
  };
  const ara = (metin: string) => yap(() => sayfa.onSearchChange(metin));
  const sonIstek = () => {
    const istek = http.match((i) => /\/api\/(products|deals|store-deals)$/.test(i.url)).at(-1)!.request;
    return { liste: istek.url.split('/').at(-1), arama: istek.params.get('search'), markalar: istek.params.getAll('brands') };
  };

  it('varsayılan sekmede başlayan arama bütün ürünlere bakar', async () => {
    await ara('proteinocean');

    expect(sonIstek()).toEqual({ liste: 'products', arama: 'proteinocean', markalar: null });
  });

  it('aramadan sonra seçilen sekme yazmaya devam edince korunur', async () => {
    await ara('whey');
    await yap(() => sayfa.setViewMode('store'));
    await ara('whey protein');

    expect(sonIstek().liste).toBe('store-deals');
  });

  it('"Gerçek düşüşler" sekmesini seçmiş kişi orada arar', async () => {
    await yap(() => sayfa.setViewMode('deals'));
    await ara('whey');

    expect(sonIstek().liste).toBe('deals');
  });

  it('"Tüm ürünlerde ara" filtreleri kaldırır, yazılanı bırakır', async () => {
    await yap(() => sayfa.setViewMode('deals'));
    await yap(() => sayfa.toggleBrand('BigJoy'));
    await ara('proteinocean');
    expect(sonIstek().markalar).toEqual(['BigJoy']);

    await yap(() => sayfa.clearFilters(true));

    expect(sonIstek()).toEqual({ liste: 'products', arama: 'proteinocean', markalar: null });
  });
});

// Listelenen ürünlerin yarıdan çoğu bayiden okunuyor (2 Ocak 2027: 5.041'in 3.011'i). Kutu hepsinde markanın adını ve
// "Markanın resmi sitesi" yazıyordu, düğme ise bayiye gidiyordu.
describe('DealsList - mağaza kutusu', () => {
  it('ürünün satıldığı yeri söyler', () => {
    const ekran = sayfayiAc();
    const sayfa: any = ekran.componentInstance;
    const urun = (productId: number, seller: string | null) => ({
      productId,
      productName: 'Whey',
      productUrl: 'https://example.com/whey',
      brandName: 'BigJoy',
      seller,
      currentPrice: 100,
      referencePrice: 100,
      discountPercent: 0,
      scrapedAt: new Date().toISOString(),
    });

    sayfa.deals.set([urun(1, 'protein7.com'), urun(2, null)]);
    sayfa.loading.set(false);
    ekran.detectChanges();

    const kutular = [...(ekran.nativeElement as HTMLElement).querySelectorAll('.pa-product-store')].map((kutu) =>
      [...kutu.children].slice(0, 2).map((satir) => satir.textContent!.trim()),
    );
    expect(kutular).toEqual([
      ['protein7.com', 'Bayi'],
      ['BigJoy', 'Markanın resmi sitesi'],
    ]);
  });
});
