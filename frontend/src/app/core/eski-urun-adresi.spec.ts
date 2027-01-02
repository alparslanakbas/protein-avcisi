import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';

import { DealsList } from '../deals-list/deals-list';
import { ProductReviewPage } from '../product-review-page/product-review-page';
import { Deal } from './deal.model';
import { ThemeService } from './theme.service';

const urun = (productId: number): Deal => ({
  productId,
  productName: 'Collagen 300g',
  productUrl: 'https://example.com/collagen',
  imageUrl: null,
  category: null,
  size: null,
  flavor: null,
  inStock: null,
  seller: null,
  storeUrl: 'https://example.com/collagen',
  canonicalProductId: null,
  servingSizeGrams: null,
  servingsPerPackage: null,
  description: null,
  nutritionJson: null,
  proteinPerServingGrams: null,
  brandName: 'HIQ',
  currentPrice: 100,
  referencePrice: 100,
  discountPercent: 0,
  storeOldPrice: null,
  storeDiscountPercent: null,
  scrapedAt: new Date().toISOString(),
  isAtThirtyDayLow: false,
  ratingValue: null,
  ratingCount: null,
});

// Mağaza ürünün adresini değiştirince eski kayıt donuyor, yenisi başka bir kimlikle açılıyor. Sunucu eski kimlik
// istenince güncel kaydı döndürüyor; iki sayfa da oraya taşınmalı (2 Ocak 2027: eskiler bir ay sonra 404 veriyordu).
describe.each<[string, Type<unknown>]>([
  ['/urun', DealsList],
  ['/urun-inceleme', ProductReviewPage],
])('eski ürün adresi: %s', (kok, sayfa) => {
  async function ac(istenen: number, donen: number) {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([{ path: `${kok.slice(1)}/:id/:slug`, component: sayfa }]),
        // Gerçeği kurulurken window.matchMedia çağırıyor, jsdom'da yok.
        { provide: ThemeService, useValue: { preference: signal('system') } },
      ],
    });
    const ekran = await RouterTestingHarness.create(`${kok}/${istenen}/collagen-300g`);
    const http = TestBed.inject(HttpTestingController);
    http.match((i) => i.url.endsWith(`/api/products/${istenen}/price-history`)).forEach((i) => i.flush({ points: [] }));
    http.expectOne((i) => i.url.endsWith(`/api/products/${istenen}`)).flush(urun(donen));
    await ekran.fixture.whenStable();
    return TestBed.inject(Router).url;
  }

  it('güncel kayda taşınıyor', async () => {
    expect(await ac(108, 5228)).toBe(`${kok}/5228/collagen-300g`);
  });

  it('adres zaten güncelse yerinde kalıyor', async () => {
    expect(await ac(5228, 5228)).toBe(`${kok}/5228/collagen-300g`);
  });
});
