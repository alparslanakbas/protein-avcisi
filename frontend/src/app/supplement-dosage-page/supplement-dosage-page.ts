import { DOCUMENT, DecimalPipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';

import { BrandFilter } from '../brand-filter/brand-filter';
import { ComparisonService } from '../core/comparison.service';
import { DealsService } from '../core/deals.service';
import { displayName } from '../core/display-name';
import { dosageRows, examplePairs } from '../core/dosage-rows';
import { LatestRequest } from '../core/latest-request';
import { PageMetaService, upsertJsonLdScript } from '../core/page-meta.service';
import { PricePerGramItem } from '../core/price-per-gram.model';
import { slugify } from '../core/slugify';
import { SupplementDosage, findSupplementDosage } from '../core/supplement-dosages';
import { SiteHeader } from '../site-header/site-header';

// Ana sayfa/protein hesaplayıcısındaki aynı desen — tablo satır listesi
// olduğu için 12 makul bir sayfa boyutu.
const PAGE_SIZE = 12;
const SEARCH_DEBOUNCE_MS = 350;

// Kreatin/beta-alanine/sitrülin/betain/EAA için TEK bileşen, konfigürasyonla
// (supplement-dosages.ts) beş ayrı sayfa üretiyor. Her birine ayrı bileşen
// yazmak yüzlerce satır kod tekrarı olurdu; BrandPage'in iki modlu
// çalışmasıyla aynı yaklaşım.
//
// ÖNEMLİ TASARIM KARARI: bu takviyelerin dozu KİLOYA GÖRE ÖLÇEKLENMEZ —
// literatürde ve pratikte sabit aralıklar kullanılır. "Kilonu gir, dozunu
// hesaplayalım" tarzı bir araç uydurma olurdu. Bunun yerine dürüst bir doz
// aralığı gösterilip, asıl hesap bizim gerçek veri avantajımız üzerinden
// yapılıyor: seçilen paket kaç gün yeter, günlük maliyeti ne kadar.
@Component({
  selector: 'app-supplement-dosage-page',
  imports: [BrandFilter, DecimalPipe, FormsModule, RouterLink, SiteHeader],
  templateUrl: './supplement-dosage-page.html',
})
export class SupplementDosagePage implements OnInit {
  protected readonly displayName = displayName;
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly dealsService = inject(DealsService);
  private readonly pageMeta = inject(PageMetaService);
  private readonly document = inject(DOCUMENT);
  private structuredDataEl: HTMLScriptElement | null = null;

  protected readonly config = signal<SupplementDosage | null>(null);
  protected readonly dailyGrams = signal<number>(0);
  protected readonly loading = signal(true);
  protected readonly loadError = signal(false);
  private readonly products = signal<PricePerGramItem[]>([]);
  private readonly productsRequest = new LatestRequest();

  // Takviyenin bütün ürünleri tek istekte geliyor (kreatinde ~300 küçük
  // satır), bu yüzden arama/marka filtresi ve sayfalama CLIENT-SIDE: doz
  // değişince maliyet anında yeniden hesaplanıyor, sunucuya gitmeden.
  protected readonly searchQuery = signal('');
  protected readonly selectedBrands = signal<Set<string>>(new Set());
  protected readonly currentPage = signal(1);
  private searchDebounceHandle: ReturnType<typeof setTimeout> | null = null;

  protected readonly availableBrands = computed(() =>
    [...new Set(this.products().map((p) => p.brandName))].sort((a, b) => a.localeCompare(b, 'tr')),
  );

  protected readonly hasActiveFilters = computed(
    () => this.searchQuery().trim().length > 0 || this.selectedBrands().size > 0,
  );

  // Sayfanın önerdiği dozla kuruluyor, kullanıcının seçtiğiyle değil: doz
  // değişince örnekler yerinden oynamasın.
  protected readonly examplePairs = computed(() =>
    examplePairs(this.products(), this.config()?.defaultDailyGrams ?? 0).map((items) => ({
      items,
      slug: ComparisonService.pairSlug(items[0].productId, items[1].productId),
    })),
  );

  protected readonly dosageProducts = computed(() =>
    dosageRows(this.products(), this.dailyGrams(), this.searchQuery(), this.selectedBrands()),
  );

  protected readonly totalPages = computed(() => Math.max(1, Math.ceil(this.dosageProducts().length / PAGE_SIZE)));

  protected readonly pagedDosageProducts = computed(() => {
    const all = this.dosageProducts();
    const page = Math.min(this.currentPage(), this.totalPages());
    const start = (page - 1) * PAGE_SIZE;
    return all.slice(start, start + PAGE_SIZE);
  });

  protected onDailyGramsChange(value: number): void {
    this.dailyGrams.set(value);
    this.currentPage.set(1);
  }

  protected onSearchChange(value: string): void {
    this.searchQuery.set(value);
    if (this.searchDebounceHandle) clearTimeout(this.searchDebounceHandle);
    this.searchDebounceHandle = setTimeout(() => this.currentPage.set(1), SEARCH_DEBOUNCE_MS);
  }

  protected onBrandsChange(brands: Set<string>): void {
    this.selectedBrands.set(brands);
    this.currentPage.set(1);
  }

  protected clearFilters(): void {
    this.searchQuery.set('');
    this.selectedBrands.set(new Set());
    this.currentPage.set(1);
  }

  protected goToPage(page: number): void {
    if (page < 1 || page > this.totalPages() || page === this.currentPage()) return;
    this.currentPage.set(page);
  }

  protected productLink(product: PricePerGramItem): string[] {
    return ['/urun', String(product.productId), slugify(product.productName)];
  }

  ngOnInit(): void {
    this.route.paramMap.subscribe((params) => {
      const slug = params.get('slug') ?? '';
      const config = findSupplementDosage(slug);

      if (!config) {
        // Soft-404 yerine gerçek yönlendirme — projedeki yerleşik desen.
        this.router.navigate(['/hesaplama']);
        return;
      }

      this.config.set(config);
      this.dailyGrams.set(config.defaultDailyGrams);
      // Bileşen aynı örnek üzerinden bir doz sayfasından diğerine (ör.
      // kreatin-dozu → beta-alanine-dozu) yeniden kullanılıyor — eski
      // sayfanın filtre/sayfa durumu yeni sayfaya sızmasın.
      this.searchQuery.set('');
      this.selectedBrands.set(new Set());
      this.currentPage.set(1);
      this.setMeta(config);
      this.loadProducts(config);
    });
  }

  private setMeta(config: SupplementDosage): void {
    this.pageMeta.set({
      title: config.title,
      description: config.description,
      canonicalPath: `/hesaplama/${config.slug}`,
    });

    this.structuredDataEl = upsertJsonLdScript(this.document, this.structuredDataEl, {
      '@context': 'https://schema.org',
      '@type': 'WebApplication',
      name: config.h1,
      applicationCategory: 'HealthApplication',
      operatingSystem: 'Web',
      offers: { '@type': 'Offer', price: '0', priceCurrency: 'TRY' },
    });
  }

  private loadProducts(config: SupplementDosage): void {
    this.loading.set(true);
    this.loadError.set(false);

    // Bir doz sayfasından diğerine geçilince geç gelen eski yanıt yenisinin üstüne yazmasın.
    this.productsRequest.run(this.dealsService.getPricePerGram(config.category, config.searchTerms), {
      next: (products) => {
        this.products.set(products);
        this.loading.set(false);
      },
      error: () => {
        this.loadError.set(true);
        this.loading.set(false);
      },
    });
  }
}
