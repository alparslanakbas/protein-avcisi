import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CUSTOM_ELEMENTS_SCHEMA, RESPONSE_INIT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';

import { Deal } from '../core/deal.model';
import { SiteHeader } from '../site-header/site-header';
import { HaftaninAviPage } from './haftanin-avi-page';

describe('HaftaninAviPage', () => {
  function cizim(yanitla: (istek: ReturnType<HttpTestingController['expectOne']>) => void) {
    const yanit: ResponseInit = {};
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting(), { provide: RESPONSE_INIT, useValue: yanit }],
    }).overrideComponent(HaftaninAviPage, { remove: { imports: [SiteHeader] }, add: { schemas: [CUSTOM_ELEMENTS_SCHEMA] } });
    const fixture = TestBed.createComponent(HaftaninAviPage);
    fixture.detectChanges();
    yanitla(TestBed.inject(HttpTestingController).expectOne((istek) => istek.url.endsWith('/api/haftanin-avi')));
    fixture.detectChanges();
    return { sayfa: fixture.nativeElement as HTMLElement, yanit };
  }

  const satir = (productId: number, fiyat: number, afisFiyati: number) => ({
    urun: {
      productId, productName: `Ürün ${productId}`, brandName: 'Torq Nutrition', currentPrice: fiyat, referencePrice: 749,
      discountPercent: fiyat < 749 ? 50 : 0, inStock: true, isStale: false, size: '300 Gr', seller: null,
      storeUrl: 'https://magaza.example/x', scrapedAt: new Date().toISOString(), lowestSince: null,
    } as unknown as Deal,
    ad: `Torq Nutrition Ürün ${productId}`,
    afisFiyati,
    gorsel: null,
    rafGunu: 60,
    raf: [{ basla: 0, fiyat: 749 }],
  });

  it('afişteki fiyatı duran ürünle fiyatı yükseleni ayırıyor', () => {
    const { sayfa, yanit } = cizim((istek) =>
      istek.flush({ gun: '2026-12-29', afis: null, urunler: [satir(1, 374.5, 374.5), satir(2, 749, 374.5)] }));
    const [duran, yukselen] = Array.from(sayfa.querySelectorAll('li'));

    expect(sayfa.textContent).toContain('Bir ürün hâlâ afişteki fiyatında, birinin fiyatı yükseldi.');
    expect(sayfa.querySelector('h1')?.nextElementSibling?.textContent).toMatch(/29\s*Aralık/);
    expect(duran.querySelector('h2')?.textContent).toBe('Ürün 1');
    expect(duran.querySelector('.etiket')?.className).toBe('etiket');
    expect(duran.textContent).toContain('Gerçek indirim -%50');
    expect(yukselen.querySelector('.etiket')?.className).toContain('gecersiz');
    expect(yukselen.textContent).toContain('Afişte 374,50 ₺ yazıyordu, fiyatı yükseldi.');
    expect(yukselen.textContent).not.toContain('Gerçek indirim');
    expect(yanit.status).toBeUndefined();
  });

  it('liste henüz yoksa salı gününü söylüyor, sayfa sağlam sayılıyor', () => {
    const { sayfa, yanit } = cizim((istek) => istek.flush(null, { status: 404, statusText: 'Not Found' }));

    expect(sayfa.textContent).toContain('Liste salı günü burada');
    expect(yanit.status).toBeUndefined();
  });

  it('uç hata verirse 503 dönüyor, boş sayfa önbelleğe girmiyor', () => {
    const { sayfa, yanit } = cizim((istek) => istek.flush(null, { status: 500, statusText: 'Hata' }));

    expect(sayfa.textContent).toContain('Liste şu anda yüklenemedi');
    expect(yanit.status).toBe(503);
  });
});
