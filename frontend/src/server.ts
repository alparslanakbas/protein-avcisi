import {
  AngularNodeAppEngine,
  createNodeRequestHandler,
  isMainModule,
  writeResponseToNodeResponse,
} from '@angular/ssr/node';
import express from 'express';
import { join } from 'node:path';

import { brandSlug } from './app/core/brand-slug';
import { API_BASE_URL } from './app/core/api.config';
import {
  BAGLANTI_YENIDEN_DENEME,
  INTERNAL_API_HEADERS,
  baglantiKurulamadi,
  toInternalApiUrl,
} from './app/core/internal-api';
import { slugify } from './app/core/slugify';
import { ssrOnbellekAnahtari } from './app/core/ssr-cache-key';
import { pageKopyasiHedefi } from './app/core/page-kopyasi';
import { tasinanMarkaHedefi } from './app/core/tasinan-marka';
import { goHedefi } from './app/core/go-yonlendirme';
import { BODY_CALCULATORS } from './app/core/body-calculators';
import { SUPPLEMENT_DOSAGES } from './app/core/supplement-dosages';
import { FINDER_PATH, SUPPLEMENT_GOALS } from './app/core/supplement-goals';

const browserDistFolder = join(import.meta.dirname, '../browser');

// Sitemap ve /go da API'ye iç ağdan gidiyor (bkz. core/internal-api.ts).
const INTERNAL_API_BASE = process.env['API_INTERNAL_URL'] || null;

// Deploy anında backend birkaç saniye bağlantı kabul etmiyor; yalnız istek
// backend'e hiç ulaşmadıysa tekrar deneniyor (bkz. core/internal-api.ts).
const apiFetch = async (path: string, init: RequestInit = {}): Promise<Response> => {
  const url = toInternalApiUrl(`${API_BASE_URL}${path}`, INTERNAL_API_BASE);
  const secenekler: RequestInit = {
    ...init,
    headers: { ...(INTERNAL_API_BASE ? INTERNAL_API_HEADERS : {}), ...(init.headers as Record<string, string> | undefined) },
  };
  for (let deneme = 0; ; deneme++) {
    try {
      return await fetch(url, secenekler);
    } catch (hata) {
      if (deneme >= BAGLANTI_YENIDEN_DENEME.adet || !baglantiKurulamadi(hata)) throw hata;
      await new Promise((bitti) => setTimeout(bitti, BAGLANTI_YENIDEN_DENEME.araMs));
    }
  }
};

// Site iki host'ta erişilebilir: gerçek domain (canonical) + eski
// protein-avcisi.onrender.com (geriye dönük uyumluluk için bilinçli açık
// bırakıldı, bkz. CLAUDE.md). Sitemap/robots ÖNCEDEN isteğin Host header'ından
// origin üretiyordu (`${req.protocol}://${req.get('host')}`) — bu da
// onrender.com'a gidildiğinde o adresin KENDİ sitemap'ini/robots'unu ilan
// etmesine yol açıyordu; Google bu ikinci kopyayı da tarayıp indeksleyebilir
// (canonical <link> tek başına bunu engellemez, botlar sitemap/robots'a
// canonical'dan bağımsız davranabilir). Artık sitemap/robots HER ZAMAN bu
// sabit origin'i kullanıyor, host'tan bağımsız.
const CANONICAL_HOST = 'www.proteinavcisi.com.tr';
const CANONICAL_ORIGIN = `https://${CANONICAL_HOST}`;

const app = express();
// Render'ın edge proxy'si (Cloudflare) TLS'i kendi ucunda sonlandırıp
// bize düz HTTP olarak iletiyor — bu ayar olmadan req.protocol her zaman
// "http" dönüyordu (X-Forwarded-Proto header'ı yok sayılıyordu), bu da
// sitemap.xml/robots.txt'teki tüm URL'lerin yanlışlıkla http:// ile
// üretilmesine yol açıyordu.
app.set('trust proxy', true);

// Vekil başlıkları İSTEMCİDEN GELEBİLİR: Cloudflare X-Forwarded-Host'u olduğu
// gibi taşıyor, Caddy de Cloudflare'i güvenilir vekil saydığı için dokunmuyor.
// trust proxy açıkken req.hostname bu başlıktan okunuyor; sahte bir değer
// robots.txt'ye "Disallow: /", sayfalara noindex bastırıyordu ve yanıt 4 saat
// önbelleğe alınabilir işaretliydi (25 Eylül'de canlıda ölçüldü). Angular'ın
// SSR motoru da istek adresini Forwarded / X-Forwarded-Host / -Port'tan
// kurabiliyor. Zincirimizde bunları meşru olarak üreten yok: Host'un
// kendisi doğru (Cloudflare yalnızca kendi alan adlarımızı iletiyor), bu
// yüzden X-Forwarded-Host Host ile eziliyor, diğer ikisi siliniyor.
app.use((req, _res, next) => {
  const host = req.headers.host;
  if (host) req.headers['x-forwarded-host'] = host;
  else delete req.headers['x-forwarded-host'];
  delete req.headers['forwarded'];
  delete req.headers['x-forwarded-port'];
  next();
});

// Canonical host DIŞINDA bir adresten (onrender.com, www'siz kök domain vb.)
// gelen HER isteğe noindex header'ı ekliyoruz — sadece sitemap/robots değil,
// Angular SSR'ın ürettiği TÜM sayfalar (ürün/kategori/marka/rehber) dahil.
// Kök domain zaten Render'da www'ye 301 atıyor (bu middleware'e hiç
// düşmüyor), asıl hedef onrender.com'un kendi kopyasının indekslenmesini
// engellemek.
app.use((req, res, next) => {
  if ((req.hostname || '').toLowerCase() !== CANONICAL_HOST) {
    res.setHeader('X-Robots-Tag', 'noindex, nofollow');
  }
  next();
});

const angularApp = new AngularNodeAppEngine();

interface SitemapEntry {
  id: number;
  name: string;
  // İçeriğin son gerçekten değiştiği an (son tarama DEĞİL) — bkz.
  // Product.ContentUpdatedAt.
  lastModifiedAt: string;
  hasReviewContent: boolean;
}

interface FilterOptions {
  brands: string[];
  categories: string[];
}

interface ArticleSitemapEntry {
  slug: string;
  publishedAt: string;
  updatedAt: string | null;
}

interface BrandCategoryPair {
  brandName: string;
  category: string;
  productCount: number;
}

// Marka × kategori kesişim sayfası, ancak yeterince ürün varsa sitemap'e
// giriyor. 1-2 ürünlük bir sayfa Google için "ince içerik" — tam da
// kaçınmaya çalıştığımız şey (bkz. GSC "Tarandı ama dizine eklenmedi").
// Sayfanın kendisi yine erişilebilir, sadece taranmaya sunulmuyor.
const MIN_PRODUCTS_FOR_SITEMAP = 3;

/** Marka karşılaştırma sayfası için markanın toplam ürün eşiği: kategori
 *  ortalamasının anlamlı olabilmesi için gereken en az ürün sayısı.
 *  Marka sayısı 8'den 37'ye çıkınca 20'lik eşik 91 karşılaştırma sayfası
 *  üretiyordu; küçük markaların kategori ortalaması zaten tek ürüne dayandığı
 *  için eşik yükseltildi. Sayfalar çalışmaya devam ediyor, taranmaya
 *  sunulmuyor. */
const MIN_PRODUCTS_FOR_COMPARISON = 40;

/** Kilogram fiyatının karşılaştırıldığı kategoriler (arka uçtaki KgKarsilastirilabilir ile aynı).
 *  Buralarda ürünü olmayan markanın karşılaştırma sayfasında yalnız ham ortalama kalıyor: yalnız
 *  atıştırmalık satan Gigi's 26 Aralık'ta eşiği geçince 26 böyle sayfa taranmaya sunulacaktı. Tek
 *  ürün de yetmiyor: One Up'ı 53 vitamininin yanındaki bir kutu kafein haritaya geri sokuyordu. */
const KG_COMPARABLE_CATEGORIES = new Set(['protein-tozu', 'kreatin', 'kilo-hacim', 'amino-asitler', 'pre-workout']);
const MIN_KG_PRODUCTS_FOR_COMPARISON = 5;

// sitemap.xml ürün sayısına göre büyüyor, statik dosya olamaz — ham veriyi
// backend'den (/api/products/sitemap) çekip burada XML'e çeviriyoruz. Bu
// sunucu zaten kendi public origin'ini (req üzerinden) bildiği için domain'i
// ayrıca config'lemeye gerek yok.
//
// SAYFA TÜRÜNE GÖRE PARÇALI (7 Ekim). Search Console dizine girme oranını
// site haritası başına gösteriyor; her şey tek dosyadayken "Google hangi
// türü almıyor?" sorusu cevapsızdı (6 Ekim: 3.735 adres "keşfedildi,
// eklenmedi", türü bilinmiyor). /sitemap.xml artık parçaları listeleyen
// dizin: adres aynı kaldığı için Search Console/Bing/Yandex kayıtları ve
// robots.txt değişmeden çalışıyor, parçalardaki adresler de birebir aynı.
// Marka indirim kodu ile marka × kategori ayrı parça: performansları çok
// farklı (6 Ekim GSC: TO %2,3'e karşı %0,4).
const SITEMAP_PARCALARI = ['urunler', 'incelemeler', 'markalar', 'marka-kategori', 'kategoriler', 'karsilastirma', 'rehber', 'sayfalar'] as const;
type SitemapParcasi = (typeof SITEMAP_PARCALARI)[number];

interface SitemapParcasiIcerigi {
  urls: string;
  // Dizindeki <lastmod>: parçadaki en yeni içerik değişikliği; bilinmiyorsa yok.
  lastmod: number | null;
}

function enYeniTarih(tarihler: string[]): number | null {
  let enYeni: number | null = null;
  for (const tarih of tarihler) {
    const ms = new Date(tarih).getTime();
    if (!Number.isNaN(ms) && (enYeni === null || ms > enYeni)) enYeni = ms;
  }
  return enYeni;
}

async function sitemapParcalari(origin: string): Promise<Record<SitemapParcasi, SitemapParcasiIcerigi>> {
  const [productsResponse, filtersResponse, articlesResponse, pairsResponse, countsResponse, couponsResponse] = await Promise.all([
    apiFetch('/api/products/sitemap'),
    apiFetch('/api/filters'),
    apiFetch('/api/articles'),
    apiFetch('/api/brand-category-pairs'),
    apiFetch('/api/brand-product-counts'),
    apiFetch('/api/coupons'),
  ]);
  const products = (await productsResponse.json()) as SitemapEntry[];
  const filters = (await filtersResponse.json()) as FilterOptions;
  const articles = (await articlesResponse.json()) as ArticleSitemapEntry[];
  const brandCategoryPairs = (await pairsResponse.json()) as BrandCategoryPair[];
  const brandCounts = (await countsResponse.json()) as { brandName: string; productCount: number }[];
  const activeCoupons = (await couponsResponse.json()) as { brandName: string }[];
  // Görünür ürünü ya da aktif kuponu olan markalar. Gerisinin sayfası noindex (brand-page.ts,
  // aramaDisiMarka); haritada kalsaydı Google'a çelişkili iki sinyal giderdi (24 Kasım).
  const aramadakiMarkalar = new Set([
    ...brandCounts.filter((b) => b.productCount > 0).map((b) => b.brandName),
    ...activeCoupons.map((c) => c.brandName),
  ]);

  const productUrls = products
    .map(
      (p) =>
        `<url><loc>${origin}/urun/${p.id}/${slugify(p.name)}</loc><lastmod>${new Date(p.lastModifiedAt).toISOString()}</lastmod><changefreq>daily</changefreq><priority>0.8</priority></url>`,
    )
    .join('');

  // Ürün incelemesi sayfaları — sadece gerçek bir içerik kaynağı (marka
  // açıklaması veya besin değeri tablosu) olan ürünler için (bkz. backend
  // HasReviewContent). Sayfa veri olmayan ürünler için de açık ama
  // sitemap'e "ince içerik" olarak sunulmuyor.
  const reviewUrls = products
    .filter((p) => p.hasReviewContent)
    .map(
      (p) =>
        `<url><loc>${origin}/urun-inceleme/${p.id}/${slugify(p.name)}</loc><lastmod>${new Date(p.lastModifiedAt).toISOString()}</lastmod><changefreq>weekly</changefreq><priority>0.6</priority></url>`,
    )
    .join('');

  // Marka indirim kodu sayfaları — "[Marka] indirim kodu" araması için
  // hedeflenen SEO içerik sayfaları.
  const brandUrls = filters.brands
    .filter((brand) => aramadakiMarkalar.has(brand))
    .map(
      (brand) =>
        `<url><loc>${origin}/marka/${brandSlug(brand)}/indirim-kodu</loc><changefreq>daily</changefreq><priority>0.9</priority></url>`,
    )
    .join('');

  // Marka × kategori kesişimleri — "hardline protein tozu fiyatları"
  // tarzı aramalar için. Yalnızca ürünü olan (ve yeterince ürünü olan)
  // çiftler; liste backend'den geliyor, elle bakım gerektirmiyor.
  const brandCategoryUrls = brandCategoryPairs
    .filter((pair) => pair.productCount >= MIN_PRODUCTS_FOR_SITEMAP)
    .map(
      (pair) =>
        `<url><loc>${origin}/marka/${brandSlug(pair.brandName)}/${pair.category}</loc><changefreq>daily</changefreq><priority>0.7</priority></url>`,
    )
    .join('');

  // Kategori sayfaları — "[kategori] fiyatları" gibi aramalar için.
  // /kategoriler, tüm kategorileri tek bir yerde listeleyen indeks sayfası.
  const categoryUrls =
    `<url><loc>${origin}/kategoriler</loc><changefreq>weekly</changefreq><priority>0.6</priority></url>` +
    filters.categories
      .map(
        (category) =>
          `<url><loc>${origin}/kategori/${category}</loc><changefreq>daily</changefreq><priority>0.8</priority></url>`,
      )
      .join('');

  const legalUrls =
    // Sezon sayfası: listesi her taramada değişiyor.
    `<url><loc>${origin}/efsane-kasim</loc><changefreq>daily</changefreq><priority>0.8</priority></url>` +
    // Aylık fiyat endeksi: içinde bulunulan ay her taramada yeniden hesaplanıyor.
    `<url><loc>${origin}/fiyat-endeksi</loc><changefreq>weekly</changefreq><priority>0.7</priority></url>` +
    `<url><loc>${origin}/en-ucuz-kreatin</loc><changefreq>daily</changefreq><priority>0.8</priority></url>` +
    `<url><loc>${origin}/gizlilik-politikasi</loc><changefreq>monthly</changefreq><priority>0.3</priority></url>` +
    `<url><loc>${origin}/cerez-politikasi</loc><changefreq>monthly</changefreq><priority>0.3</priority></url>` +
    `<url><loc>${origin}/nasil-calisiyoruz</loc><changefreq>monthly</changefreq><priority>0.5</priority></url>` +
    `<url><loc>${origin}/hakkimizda</loc><changefreq>monthly</changefreq><priority>0.5</priority></url>` +
    `<url><loc>${origin}/iletisim</loc><changefreq>monthly</changefreq><priority>0.4</priority></url>` +
    `<url><loc>${origin}/sozluk</loc><changefreq>monthly</changefreq><priority>0.6</priority></url>` +
    // Hesaplama araçları — her biri kendi aramasını hedefliyor
    // ("kreatin dozu hesaplama" gibi), index sayfası da dahil.
    `<url><loc>${origin}/hesaplama</loc><changefreq>weekly</changefreq><priority>0.6</priority></url>` +
    `<url><loc>${origin}/hesaplama/protein-ihtiyaci</loc><changefreq>weekly</changefreq><priority>0.7</priority></url>` +
    SUPPLEMENT_DOSAGES.map(
      (s) => `<url><loc>${origin}/hesaplama/${s.slug}</loc><changefreq>weekly</changefreq><priority>0.7</priority></url>`,
    ).join('') +
    BODY_CALCULATORS.map(
      (c) => `<url><loc>${origin}/hesaplama/${c.slug}</loc><changefreq>monthly</changefreq><priority>0.7</priority></url>`,
    ).join('') +
    // "Hangi takviye?" testi ve hedef sayfaları. Hedef sayfalarındaki ürün
    // listesi her taramada değişebildiği için haftalık.
    `<url><loc>${origin}${FINDER_PATH}</loc><changefreq>monthly</changefreq><priority>0.7</priority></url>` +
    SUPPLEMENT_GOALS.map(
      (g) => `<url><loc>${origin}${FINDER_PATH}/${g.slug}</loc><changefreq>weekly</changefreq><priority>0.7</priority></url>`,
    ).join('');

  // Marka karşılaştırma sayfaları — tüm marka ikilileri, alfabetik
  // sırayla (brand-comparison-page.ts'teki canonical URL mantığıyla
  // aynı) tek bir kanonik URL üretiliyor.
  //
  // Yalnızca yeterince ürünü olan markalar: bu sayfalar kategori bazında
  // ORTALAMA fiyat karşılaştırıyor ve bir markanın o kategoride tek ürünü
  // varsa, o tek ürünün fiyatı "marka ortalaması" diye sunulur — istatistik
  // gibi görünen ama istatistik olmayan bir sayı. Eşiğin altındaki markanın
  // sayfası yine çalışıyor, sadece taranmaya sunulmuyor (ürün incelemesi
  // sayfalarındaki "ince içeriği sitemap'e koyma" kararıyla aynı mantık).
  const productCountByBrand = new Map<string, number>();
  const kgProductCountByBrand = new Map<string, number>();
  for (const pair of brandCategoryPairs) {
    const key = brandSlug(pair.brandName);
    productCountByBrand.set(key, (productCountByBrand.get(key) ?? 0) + pair.productCount);
    if (KG_COMPARABLE_CATEGORIES.has(pair.category)) {
      kgProductCountByBrand.set(key, (kgProductCountByBrand.get(key) ?? 0) + pair.productCount);
    }
  }

  const comparisonPairs: string[] = [];
  const sortedBrands = [...filters.brands]
    .map((b) => brandSlug(b))
    .filter(
      (b) =>
        (productCountByBrand.get(b) ?? 0) >= MIN_PRODUCTS_FOR_COMPARISON &&
        (kgProductCountByBrand.get(b) ?? 0) >= MIN_KG_PRODUCTS_FOR_COMPARISON,
    )
    .sort();
  for (let i = 0; i < sortedBrands.length; i++) {
    for (let j = i + 1; j < sortedBrands.length; j++) {
      comparisonPairs.push(`${sortedBrands[i]}-vs-${sortedBrands[j]}`);
    }
  }
  const comparisonUrls = comparisonPairs
    .map((pair) => `<url><loc>${origin}/karsilastir/${pair}</loc><changefreq>weekly</changefreq><priority>0.6</priority></url>`)
    .join('');

  // Rehber yazıları — bilgi amaçlı SEO içerikleri, ürün/kategori
  // sayfalarıyla aynı önem seviyesinde (0.7).
  const articleUrls =
    `<url><loc>${origin}/rehber</loc><changefreq>weekly</changefreq><priority>0.6</priority></url>` +
    articles
      .map(
        (a) =>
          `<url><loc>${origin}/rehber/${a.slug}</loc><lastmod>${new Date(a.updatedAt ?? a.publishedAt).toISOString()}</lastmod><changefreq>monthly</changefreq><priority>0.7</priority></url>`,
      )
      .join('');

  return {
    urunler: { urls: productUrls, lastmod: enYeniTarih(products.map((p) => p.lastModifiedAt)) },
    incelemeler: { urls: reviewUrls, lastmod: enYeniTarih(products.filter((p) => p.hasReviewContent).map((p) => p.lastModifiedAt)) },
    markalar: { urls: brandUrls, lastmod: null },
    'marka-kategori': { urls: brandCategoryUrls, lastmod: null },
    kategoriler: { urls: categoryUrls, lastmod: null },
    karsilastirma: { urls: comparisonUrls, lastmod: null },
    rehber: { urls: articleUrls, lastmod: enYeniTarih(articles.map((a) => a.updatedAt ?? a.publishedAt)) },
    sayfalar: { urls: `<url><loc>${origin}/</loc><changefreq>hourly</changefreq><priority>1.0</priority></url>` + legalUrls, lastmod: null },
  };
}

const XML_BASI = `<?xml version="1.0" encoding="UTF-8"?>`;
const SITEMAP_ISIM_ALANI = `xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"`;

app.get('/sitemap.xml', async (req, res) => {
  try {
    const parcalar = await sitemapParcalari(CANONICAL_ORIGIN);
    const girdiler = SITEMAP_PARCALARI.filter((ad) => parcalar[ad].urls.length > 0)
      .map((ad) => {
        const lastmod = parcalar[ad].lastmod;
        const tarih = lastmod !== null ? `<lastmod>${new Date(lastmod).toISOString()}</lastmod>` : '';
        return `<sitemap><loc>${CANONICAL_ORIGIN}/sitemap-${ad}.xml</loc>${tarih}</sitemap>`;
      })
      .join('');
    res.set('Content-Type', 'application/xml');
    res.send(`${XML_BASI}<sitemapindex ${SITEMAP_ISIM_ALANI}>${girdiler}</sitemapindex>`);
  } catch (error) {
    console.error('sitemap.xml üretilemedi:', error);
    res.status(502).send('Sitemap şu anda üretilemiyor.');
  }
});

for (const ad of SITEMAP_PARCALARI) {
  app.get(`/sitemap-${ad}.xml`, async (req, res) => {
    try {
      const parca = (await sitemapParcalari(CANONICAL_ORIGIN))[ad];
      res.set('Content-Type', 'application/xml');
      res.send(`${XML_BASI}<urlset ${SITEMAP_ISIM_ALANI}>${parca.urls}</urlset>`);
    } catch (error) {
      console.error(`sitemap-${ad}.xml üretilemedi:`, error);
      res.status(502).send('Sitemap şu anda üretilemiyor.');
    }
  });
}

// Eski "Mağazaya git" adresi (/go/:id). Bağlantılar Eylül başından beri doğrudan
// mağazaya gidiyor (DealDto.StoreUrl, sayaç beacon'la). Bu uç önce backend'in
// /go/{id}'sine vekillik edip 302 + noindex ile mağazaya atıyordu; artık ürünün
// kanonik sayfasına KALICI (301) yönlendiriyor. Neden ve ölçüm: core/go-yonlendirme.ts.
// Ziyaretçi için de aynı davranış (bota ayrı yanıt vermek yönlendirme gizleme
// sayılır); 36 günde /go/'a gelen insan isteği zaten yoktu. Backend'in api.
// alanındaki /go/{id}'si ayrıca duruyor, ön yüz onu artık çağırmıyor.
app.get('/go/:id', async (req, res, next) => {
  const id = req.params.id;
  if (goHedefi(id, null) === null) return next();

  let urunAdi: string | null = null;
  try {
    const yanit = await apiFetch(`/api/products/${id}`);
    if (yanit.ok) urunAdi = ((await yanit.json()) as { productName?: string }).productName ?? null;
  } catch (hata) {
    // Ad okunamazsa slug'sız adrese gidiliyor; sayfa kanonik adrese kendisi götürüyor.
    console.error('/go/:id ürün adı okunamadı:', hata);
  }
  res.redirect(301, goHedefi(id, urunAdi) ?? '/');
});

// Başka kayıtla birleşen markanın eski adresleri (gerekçe: core/tasinan-marka.ts). Aşağıdakinden önce: iki yönlendirme
// zincir olmasın.
app.use((req, res, next) => {
  if (req.method !== 'GET' && req.method !== 'HEAD') return next();
  const hedef = tasinanMarkaHedefi(req.path, req.originalUrl);
  if (hedef === null) return next();
  res.redirect(301, hedef);
});

// /marka/{slug} kökünde sayfa yok, marka sayfası /marka/{slug}/indirim-kodu; adresi kısaltan
// ziyaretçi 404 görüyordu (SEO denetimi, 6. madde). Markanın varlığına bakılmıyor: yoksa hedef
// adres zaten 404 veriyor. Yalnız tek segment eşleşiyor, /marka/{slug}/{kategori} etkilenmez.
app.get('/marka/:slug', (req, res) => {
  res.redirect(301, `/marka/${encodeURIComponent(req.params.slug)}/indirim-kodu`);
});

// Ürün ve inceleme sayfasının ?page= kopyaları temiz adrese 301 (gerekçe: core/page-kopyasi.ts).
app.use((req, res, next) => {
  if (req.method !== 'GET' && req.method !== 'HEAD') return next();
  const hedef = pageKopyasiHedefi(req.path, req.originalUrl);
  if (hedef === null) return next();
  res.redirect(301, hedef);
});

app.get('/robots.txt', (req, res) => {
  res.set('Content-Type', 'text/plain');
  // Canonical host DIŞINDaki bir adresten (onrender.com vb.) istek gelirse
  // tamamen farklı bir robots.txt — o kopyayı hiç taramaya açmıyoruz, kendi
  // sitemap'ini de ilan etmiyor. Yukarıdaki X-Robots-Tag header'ıyla birlikte
  // iki bağımsız sinyal (biri crawl'ı, biri index'i engelliyor).
  if ((req.hostname || '').toLowerCase() !== CANONICAL_HOST) {
    res.send('User-agent: *\nDisallow: /\n');
    return;
  }
  // /go/{id} için BİLİNÇLİ olarak Disallow YOK. Disallow yalnızca içeriğin
  // okunmasını engelliyordu, adresin dizine girmesini değil — sonuçta marka
  // aramasında ana sayfamızın yerini "açıklama gösterilemiyor" diyen bir
  // yönlendirme adresi aldı. O uç önce noindex'li 302 veriyordu, 27 Kasım'dan
  // beri ürün sayfasına 301 veriyor; botun bunu görebilmesi için adresi
  // çekebilmesi gerekiyor, dolayısıyla taramayı engellememek DOĞRU davranış.
  // /cdn-cgi/ Cloudflare'in kendi enjekte ettiği yol. Sayfadaki mailto:
  // bağlantıları Cloudflare'in e-posta gizleme özelliğiyle
  // /cdn-cgi/l/email-protection adresine çevriliyor; bot JavaScript
  // çalıştırmadan bunu takip edince 404 alıyor — Bing Site Scan
  // raporundaki tek 4xx hatası buydu.
  //
  // Burada Disallow DOĞRU araç, yukarıdaki /go/{id} durumundan farklı
  // olarak: orada adres zaten dizine girmişti ve amaç onu düşürmekti
  // (Disallow bunu yapamaz). Burada amaç botun bu yolu hiç istememesi,
  // Disallow tam olarak bunu sağlıyor. Yol bizim içeriğimiz değil.
  res.send(
    `User-agent: *\nAllow: /\nDisallow: /cdn-cgi/\n\nSitemap: ${CANONICAL_ORIGIN}/sitemap.xml\n`,
  );
});

/**
 * Serve static files from /browser
 */
//
// 1 yıllık önbellek YALNIZCA adında içerik özeti olan dosyalara verilir
// (chunk-BEZsFLJK.js, styles-….css, Phosphor-….woff2): içerik değişince ad da
// değişir, eski kopyanın önbellekte kalması zararsızdır. Önceden bu süre
// manifest, ikon ve logo gibi SABİT adlı dosyalara da uygulanıyordu; logo
// değiştiğinde kullanıcılar eski ikonu uygulamayı silip yeniden kurduktan
// sonra bile görmeye devam etti. Sabit adlı dosyalar artık 1 gün önbellekte.
const HASHED_ASSET = /-[A-Za-z0-9_-]{8}\.(?:js|css|woff2?)$/;
app.use(
  express.static(browserDistFolder, {
    maxAge: '1d',
    index: false,
    redirect: false,
    setHeaders: (res, filePath) => {
      if (HASHED_ASSET.test(filePath)) {
        res.setHeader('Cache-Control', 'public, max-age=31536000, immutable');
      }
    },
  }),
);

/**
 * Sunucuda render edilen sayfalar için kısa ömürlü bellek içi önbellek.
 *
 * Ana sayfanın ilk bayta kadar geçen süresi ~1,8 saniyeydi ve bunun büyük
 * kısmı backend'i beklemek değil, Angular'ın render işiydi (24 ürün kartı,
 * grafikler, sık sorulanlar). Backend uçlarındaki 60 saniyelik çıktı
 * önbelleğiyle aynı süre kullanılıyor: aynı anda iki katmandan farklı
 * tazelikte veri dönmesin.
 *
 * Kasıtlı sınırlar:
 * - Yalnızca GET ve yalnızca 200 dönen HTML. Yönlendirmeler (eski ürün
 *   adresleri, kanonik slug) ve hata yanıtları hiç önbelleğe girmiyor;
 *   geçici bir 503'ün bir dakika boyunca herkese servis edilmesi
 *   arama motorlarına yanlış sinyal verirdi.
 * - Kişiye özel hiçbir şey girmiyor: takip listesi sayfası ve kurtarma
 *   bağlantısı taşıyan istekler dışarıda.
 * - Çerez yazan bir yanıt önbelleğe alınmıyor.
 */
const SSR_CACHE_TTL_MS = 60_000;
// Sayfalar ~0,5 MB olduğu için tavan bilinçli olarak düşük: bu sayı
// yaklaşık 70 MB'lık bir üst sınır demek. Ömür zaten 60 saniye, bu
// yüzden daha büyük bir tavanın isabet oranına katkısı olmazdı;
// asıl işlevi, dakikalar içinde binlerce adres gezen bir tarayıcının
// belleği doldurmasını engellemek.
const SSR_CACHE_MAX_ENTRIES = 120;
/** Tek bir dev sayfa önbelleği doldurmasın; bu boyutun üstü hiç saklanmıyor. */
const SSR_CACHE_MAX_BYTES = 1_000_000;

interface SsrCacheEntry {
  expiresAt: number;
  status: number;
  headers: [string, string][];
  body: string;
}

/** Ekleme sırası korunduğu için en eski giriş her zaman ilk anahtar. */
const ssrCache = new Map<string, SsrCacheEntry>();

// Tanınmayan sorgu parametreli istekler de dışarıda (26 Eylül); gerekçe ve
// "neden anahtardan atılmıyor" ssr-cache-key.ts'te.
function ssrCacheKey(req: express.Request): string | null {
  return ssrOnbellekAnahtari(req.method, req.originalUrl);
}

app.use((req, res, next) => {
  const key = ssrCacheKey(req);

  if (key) {
    const hit = ssrCache.get(key);
    if (hit && hit.expiresAt > Date.now()) {
      // En son kullanılanı sona taşı ki eleme sırası doğru kalsın.
      ssrCache.delete(key);
      ssrCache.set(key, hit);
      for (const [name, value] of hit.headers) res.setHeader(name, value);
      res.setHeader('X-SSR-Cache', 'HIT');
      res.status(hit.status).send(hit.body);
      return;
    }
    if (hit) ssrCache.delete(key);
  }

  // Angular, vekil başlıklarını (Forwarded, X-Forwarded-*) trustProxyHeaders
  // verilmedikçe zaten kullanmıyor ama her istekte uyarı yazıyordu (canlıda
  // 2 saatte 3×506 satır, 12 Ekim). Express'in onlarla işi yukarıda bitti;
  // burada silinince render değişmiyor, yalnızca uyarı kesiliyor. Güven
  // bilerek genişletilmedi: kanonik adres istekten değil ortam ayarından.
  for (const ad of Object.keys(req.headers)) {
    if (ad === 'forwarded' || ad.startsWith('x-forwarded-')) delete req.headers[ad];
  }

  angularApp
    .handle(req)
    .then(async (response) => {
      if (!response) return next();

      // Angular, render sırasındaki router.navigate() çağrılarını 302
      // (geçici) yönlendirmeye çeviriyor. Kanonik yönlendirmelerimiz ise
      // KALICI: bir ürünün doğru adresi her zaman slug'lı hâli, donmuş bir
      // kayıt da kalıcı olarak yerine geçen kayda işaret ediyor. 302,
      // Google'a "eski adresi dizinde tut, kontrol etmeye devam et" dediği
      // için bu sayfalar "Yönlendirmeli sayfa" kutusunda birikiyor ve
      // doğrulama tekrar tekrar başarısız oluyordu.
      //
      // Yalnızca ürün ve inceleme adresine giden yönlendirmeler 301'e
      // çevriliyor (inceleme 6 Ekim'de eklendi: slug'sız/yanlış slug'lı
      // inceleme adresi artık kanonik adrese gidiyor).
      // Ana sayfaya düşenler KAPSAM DIŞI: onlar "böyle bir ürün yok"
      // durumunun karşılığı, kalıcı bir taşınma değil — 301 demek
      // Google'a "bu ürün artık ana sayfadır" demek olurdu.
      const location = response.headers.get('location');
      const hedef = location ? new URL(location, 'https://x').pathname : '';
      if (response.status === 302 && (hedef.startsWith('/urun/') || hedef.startsWith('/urun-inceleme/'))) {
        response = new Response(response.body, {
          status: 301,
          statusText: 'Moved Permanently',
          headers: response.headers,
        });
      }

      const contentType = response.headers.get('content-type') ?? '';
      const setsCookie = response.headers.has('set-cookie');
      const cacheable =
        key !== null && response.status === 200 && contentType.includes('text/html') && !setsCookie;

      if (!cacheable) {
        return writeResponseToNodeResponse(response, res);
      }

      // Gövdeyi kendimiz okuduğumuz için yanıtı da elle yazıyoruz;
      // writeResponseToNodeResponse akışı tüketip bize bir şey bırakmıyor.
      const body = await response.text();
      const headers: [string, string][] = [];
      response.headers.forEach((value, name) => {
        // Uzunluk ve kodlama başlıkları gövdeyi kendimiz yazdığımız an
        // geçersizleşiyor; olduğu gibi kopyalamak gövdeyle uyuşmayan bir
        // Content-Length'e yol açıyordu. Express doğrusunu kendi hesaplıyor.
        const lower = name.toLowerCase();
        if (lower === 'content-length' || lower === 'content-encoding' || lower === 'transfer-encoding') {
          return;
        }
        headers.push([name, value]);
      });

      if (Buffer.byteLength(body) <= SSR_CACHE_MAX_BYTES) {
        if (ssrCache.size >= SSR_CACHE_MAX_ENTRIES) {
          const oldest = ssrCache.keys().next().value;
          if (oldest !== undefined) ssrCache.delete(oldest);
        }
        ssrCache.set(key, {
          expiresAt: Date.now() + SSR_CACHE_TTL_MS,
          status: response.status,
          headers,
          body,
        });
      }

      for (const [name, value] of headers) res.setHeader(name, value);
      res.setHeader('X-SSR-Cache', 'MISS');
      res.status(response.status).send(body);
      return;
    })
    .catch(next);
});

/**
 * Start the server if this module is the main entry point, or it is ran via PM2.
 * The server listens on the port defined by the `PORT` environment variable, or defaults to 4000.
 */
if (isMainModule(import.meta.url) || process.env['pm_id']) {
  const port = process.env['PORT'] || 4000;
  app.listen(port, (error) => {
    if (error) {
      throw error;
    }

    console.log(`Node Express server listening on http://localhost:${port}`);
  });
}

/**
 * Request handler used by the Angular CLI (for dev-server and during build) or Firebase Cloud Functions.
 */
export const reqHandler = createNodeRequestHandler(app);
