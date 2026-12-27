import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, catchError, of, shareReplay, throwError } from 'rxjs';

import { API_BASE_URL } from './api.config';
import { BrandStats } from './brand-stats.model';
import { BrandInsights } from './brand-insights.model';
import { CategoryPriceStats } from './category-price-stats.model';
import { Deal } from './deal.model';
import { HomepageStats } from './homepage-stats.model';
import { FiyatEndeksi } from './fiyat-endeksi';
import { HaftaninAvi } from './haftanin-avi';
import { KampanyaOzeti, KampanyaSayilari } from './kampanya';
import { FilterOptions, PagedResult } from './paged-result.model';
import { PricePerGramItem } from './price-per-gram.model';
import { ProductSparkline } from './product-sparkline.model';
import { ValuePicks } from './value-pick.model';

// Marka × kategori kesişimi — hangi markanın hangi kategoride kaç ürünü var.
export interface BrandCategoryPair {
  brandName: string;
  category: string;
  productCount: number;
}

// Markalar dizinindeki ürün sayısı. Marka × kategori çiftlerini TOPLAMAK
// yanlış sonuç veriyor (o liste yalnızca kategorisi olan ürünleri sayıyor),
// bu yüzden ayrı bir uç var — marka sayfasıyla aynı tanım.
export interface BrandProductCount {
  brandName: string;
  productCount: number;
}

export interface DealsQuery {
  brands?: string[];
  sellers?: string[];
  categories?: string[];
  search?: string;
  minPrice?: number | null;
  maxPrice?: number | null;
  sortBy?: string;
  page?: number;
  pageSize?: number;
  // Belirli bir bileşeni arayan sayfalar için false gönderilir — eşanlamlı
  // genişletme orada kategorinin tamamını getiriyor (bkz. backend'deki
  // expandSearchSynonyms açıklaması).
  expandSynonyms?: boolean;
  // Marka SAYFASI true gönderiyor: markanın kendi sitesinden ürünü varsa
  // yalnızca onlar listelenir, bayideki kopyası aynı sayfada yan yana durup
  // ürünü iki kez göstermez. Markanın hiç doğrudan ürünü yoksa süzgeç
  // uygulanmaz — yoksa yalnızca bayiden gelen markaların sayfaları boşalırdı.
  // Ana sayfadaki marka filtresi bunu KULLANMIYOR; orada marka ve satıcı
  // filtreleri birbirinden bağımsız kalmalı.
  preferBrandStore?: boolean;
}

@Injectable({ providedIn: 'root' })
export class DealsService {
  constructor(private readonly http: HttpClient) {}

  getDeals(query: DealsQuery): Observable<PagedResult<Deal>> {
    return this.http.get<PagedResult<Deal>>(`${API_BASE_URL}/api/deals`, { params: this.buildParams(query) });
  }

  getAllProducts(query: DealsQuery): Observable<PagedResult<Deal>> {
    return this.http.get<PagedResult<Deal>>(`${API_BASE_URL}/api/products`, { params: this.buildParams(query) });
  }

  // Sezon sayfası: mağazanın indirim dediği ürünler yönetmelik ölçütüyle (backend KampanyaIndirimServisi).
  getKampanyaOzeti(): Observable<KampanyaOzeti> {
    return this.http.get<KampanyaOzeti>(`${API_BASE_URL}/api/kampanya/ozet`);
  }

  // Ana sayfa şeridi: aynı ölçümün yalnız sayıları. Listeyi indirmiyor ve ana sayfanın HTML'ine gömmüyor.
  getKampanyaSayilari(): Observable<KampanyaSayilari> {
    return this.http.get<KampanyaSayilari>(`${API_BASE_URL}/api/kampanya/sayilar`);
  }

  // Aylık fiyat endeksi (backend FiyatEndeksiServisi).
  getFiyatEndeksi(): Observable<FiyatEndeksi> {
    return this.http.get<FiyatEndeksi>(`${API_BASE_URL}/api/fiyat-endeksi`);
  }

  // Haftalık Instagram afişinin ürünleri (backend HaftaninAviServisi); liste henüz yoksa 404.
  getHaftaninAvi(): Observable<HaftaninAvi> {
    return this.http.get<HaftaninAvi>(`${API_BASE_URL}/api/haftanin-avi`);
  }

  getStoreDeals(query: DealsQuery): Observable<PagedResult<Deal>> {
    return this.http.get<PagedResult<Deal>>(`${API_BASE_URL}/api/store-deals`, { params: this.buildParams(query) });
  }

  getProductById(id: number): Observable<Deal> {
    return this.http.get<Deal>(`${API_BASE_URL}/api/products/${id}`);
  }

  // İnceleme sayfası: aynı kategoride, başka markalardan, fiyatı en yakın ürünler (marka başına bir tane).
  getAlternatives(id: number): Observable<Deal[]> {
    return this.http.get<Deal[]>(`${API_BASE_URL}/api/products/${id}/alternatives`);
  }

  // Takviye dozu sayfalarının tablosu: bir takviyenin bütün ürünleri, gram fiyatına göre.
  getPricePerGram(category: string | null, terms: string[]): Observable<PricePerGramItem[]> {
    let params = new HttpParams();
    if (category) params = params.set('category', category);
    for (const term of terms) params = params.append('search', term);
    return this.http.get<PricePerGramItem[]>(`${API_BASE_URL}/api/price-per-gram`, { params });
  }

  // Ana sayfadaki "canlı tarama şeridi" için — her sayfa yüklemesinde bir kez.
  getStats(): Observable<HomepageStats> {
    return this.http.get<HomepageStats>(`${API_BASE_URL}/api/stats`);
  }

  // Ana sayfadaki "Kullanıcıların tercih ettikleri" bandı. Sıralama
  // sunucuda gerçek favori ve tıklama sayaçlarından hesaplanıyor; istemci
  // bu sırayı olduğu gibi koruyor.
  getPreferredProducts(count = 60): Observable<Deal[]> {
    return this.http.get<Deal[]>(`${API_BASE_URL}/api/preferred-products`, {
      params: new HttpParams().set('count', count),
    });
  }

  // Marka sayfasındaki "bu markaya genel bakış" bölümü için — kendi
  // verimize dayanan özgün istatistik, markanın kopyalanmış tarihçesi
  // yerine (bkz. CLAUDE.md "marka sayfaları" tartışması).
  // category verilirse istatistikler markanın yalnızca o kategorideki
  // ürünlerinden hesaplanır — marka × kategori sayfalarının kendi verisi.
  // Marka sayfasına özgün veri: 30 günlük fiyat hareketi ve toz kategorilerde kilogram
  // fiyatının sitedeki bütün markalara göre konumu (backend GetBrandInsightsAsync).
  getBrandInsights(brand: string): Observable<BrandInsights> {
    return this.http.get<BrandInsights>(`${API_BASE_URL}/api/brand-insights`, { params: new HttpParams().set('brand', brand) });
  }

  getBrandStats(brand: string, category?: string): Observable<BrandStats> {
    let params = new HttpParams().set('brand', brand);
    if (category) params = params.set('category', category);
    return this.http.get<BrandStats>(`${API_BASE_URL}/api/brand-stats`, { params });
  }

  // Ürün incelemesi sayfasındaki "kategorisinde nasıl konumlanıyor" bölümü
  // için. Kategoride hiç aktif ürün yoksa backend 404 dönüyor — component
  // bu durumda bölümü hiç göstermemeli, hata olarak ele almıyoruz.
  getCategoryPriceStats(category: string): Observable<CategoryPriceStats | null> {
    const params = new HttpParams().set('category', category);
    return this.http
      .get<CategoryPriceStats>(`${API_BASE_URL}/api/category-price-stats`, { params })
      .pipe(catchError(() => of(null)));
  }

  // Protein hesaplayıcısının "servis başı en uygun ürünler" tablosu için.
  // Hesap backend'de yapılıyor ve yalnızca ilk N ürün dönüyor — sayfanın
  // tüm kategoriyi (100 ürün) çekmesi SSR çıktısını 451 KB'a çıkarıyordu.
  getBestValuePerServing(query: {
    category: string;
    brands?: string[];
    search?: string;
    page?: number;
    pageSize?: number;
  }): Observable<PagedResult<Deal>> {
    let params = new HttpParams().set('category', query.category);
    for (const brand of query.brands ?? []) params = params.append('brands', brand);
    if (query.search) params = params.set('search', query.search);
    if (query.page) params = params.set('page', query.page);
    if (query.pageSize) params = params.set('pageSize', query.pageSize);
    return this.http.get<PagedResult<Deal>>(`${API_BASE_URL}/api/best-value-per-serving`, { params });
  }

  // Hesaplayıcı tablosunun marka süzgeci — genel /api/filters listesi
  // yanıltıcı olurdu: bir markanın o kategoride ürünü olsa bile porsiyon
  // verisi yoksa marka seçildiğinde tablo boş gelirdi.
  getBestValueBrands(category: string): Observable<string[]> {
    const params = new HttpParams().set('category', category);
    return this.http.get<string[]>(`${API_BASE_URL}/api/best-value-brands`, { params });
  }

  // "Hangi takviye?" sayfalarının ürün listesi: kategoride kilogram fiyatına
  // göre, her markadan bir ürün. `type` protein tozunda izole/bitkisel,
  // kilo-hacimde gainer/karbonhidrat.
  getValuePicks(category: string, type: string | null, count: number): Observable<ValuePicks> {
    let params = new HttpParams().set('category', category).set('count', count);
    if (type) params = params.set('type', type);
    return this.http.get<ValuePicks>(`${API_BASE_URL}/api/value-picks`, { params });
  }

  // Marka × kategori kesişim sayfaları — yalnızca gerçekten ürünü olan
  // çiftler. Hem sitemap hem sayfa içi linkler bunu kullanıyor, boş bir
  // kombinasyona sayfa/link üretilmiyor.
  getBrandCategoryPairs(): Observable<BrandCategoryPair[]> {
    return this.http.get<BrandCategoryPair[]>(`${API_BASE_URL}/api/brand-category-pairs`);
  }

  // Markalar dizinindeki ürün sayıları — marka sayfasındaki rakamla aynı
  // tanım (aktif marka + bayat olmayan ürün).
  getBrandProductCounts(): Observable<BrandProductCount[]> {
    return this.http.get<BrandProductCount[]>(`${API_BASE_URL}/api/brand-product-counts`);
  }

  /** Kategori kodu → ürün sayısı, tek istekte (kategoriler sayfası). */
  getCategoryProductCounts(): Observable<Record<string, number>> {
    return this.http.get<Record<string, number>>(`${API_BASE_URL}/api/category-product-counts`);
  }

  // Ürün kartlarındaki mini sparkline'lar için toplu istek — bir sayfa
  // (24 kart) için tek çağrı, kart başına ayrı istek (N+1) yerine.
  getSparklines(ids: number[], days = 30): Observable<ProductSparkline[]> {
    if (ids.length === 0) return of([]);
    let params = new HttpParams().set('days', days);
    for (const id of ids) params = params.append('ids', id);
    return this.http.get<ProductSparkline[]>(`${API_BASE_URL}/api/products/sparklines`, { params });
  }

  // Header, ana sayfa, marka ve kategori sayfaları hepsi kendi başlangıcında
  // bunu ayrı ayrı çağırıyordu (aynı sayfa yüklemesinde 4 ayrı /api/filters
  // isteği) — marka/kategori listesi neredeyse hiç değişmediği için tek
  // istek paylaşılıp önbelleğe alınıyor. Hata durumunda önbellek sıfırlanıp
  // sonraki çağrı gerçekten yeniden dener (shareReplay hatayı da sonsuza
  // kadar tekrar oynatır, bu istemiyoruz).
  private filterOptions$: Observable<FilterOptions> | null = null;

  getFilterOptions(): Observable<FilterOptions> {
    if (!this.filterOptions$) {
      this.filterOptions$ = this.http.get<FilterOptions>(`${API_BASE_URL}/api/filters`).pipe(
        catchError((err) => {
          this.filterOptions$ = null;
          return throwError(() => err);
        }),
        shareReplay(1),
      );
    }
    return this.filterOptions$;
  }

  private buildParams(query: DealsQuery): HttpParams {
    let params = new HttpParams();

    for (const brand of query.brands ?? []) {
      params = params.append('brands', brand);
    }
    for (const seller of query.sellers ?? []) {
      params = params.append('sellers', seller);
    }
    for (const category of query.categories ?? []) {
      params = params.append('categories', category);
    }
    if (query.search) params = params.set('search', query.search);
    if (query.minPrice != null) params = params.set('minPrice', query.minPrice);
    if (query.maxPrice != null) params = params.set('maxPrice', query.maxPrice);
    if (query.sortBy) params = params.set('sortBy', query.sortBy);
    if (query.page) params = params.set('page', query.page);
    if (query.pageSize) params = params.set('pageSize', query.pageSize);
    // Yalnızca açıkça false verilince gönderiliyor — backend varsayılanı true.
    if (query.expandSynonyms === false) params = params.set('expandSynonyms', 'false');
    // Yalnızca açıkça istenince gönderiliyor — backend varsayılanı false.
    if (query.preferBrandStore) params = params.set('preferBrandStore', 'true');

    return params;
  }
}
