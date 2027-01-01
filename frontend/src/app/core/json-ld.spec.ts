import { upsertJsonLdScript } from './page-meta.service';

describe('upsertJsonLdScript', () => {
  // Her testin kendi belgesi var: test dosyaları aynı işçide tek bir `document` paylaşıyor ve başka bir dosyanın
  // bıraktığı blok buradaki sayımı bozuyordu (2 Ocak: değişiklikle ilgisiz bir yayın bu yüzden kırmızı oldu).
  let belge: Document;
  beforeEach(() => (belge = document.implementation.createHTMLDocument('')));

  // Mağazadan kazınan bir ürün adı "</script>" içerirse SSR etiketi kapatıp
  // sonrasını sayfada çalıştırıyordu; yönetim paneli aynı origin'de olduğu
  // için yöneticinin oturumuyla (güvenlik incelemesi, 25 Eylül).
  it('ürün adındaki </script> etiketi kapatamaz', () => {
    const ad = 'X </script><script>alert(1)</script>';

    const el = upsertJsonLdScript(belge, null, { name: ad });

    expect(belge.head.innerHTML).not.toContain('</script><script>');
    expect(el.textContent).not.toContain('<');
    expect(JSON.parse(el.textContent!).name).toBe(ad);
  });

  // Hidrasyon (7 Ekim): bileşen istemcide referanssız yeniden kuruluyor; sunucunun yazdığı bloğun yanına ikincisi
  // ekleniyordu (canlıda her blok iki kez). İlk çağrı sunucu, ikincisi istemci.
  describe('aynı türden blok', () => {
    const bloklar = () => [...belge.head.querySelectorAll('script[type="application/ld+json"]')];

    it('referans olmadan da tekrar eklenmiyor, var olan güncelleniyor', () => {
      const sunucu = upsertJsonLdScript(belge, null, { '@type': 'BreadcrumbList', ad: 'eski' });
      const istemci = upsertJsonLdScript(belge, null, { '@type': 'BreadcrumbList', ad: 'yeni' });

      expect(istemci).toBe(sunucu);
      expect(bloklar()).toHaveLength(1);
      expect(JSON.parse(istemci.textContent!).ad).toBe('yeni');
    });

    it('farklı türler ayrı blok', () => {
      upsertJsonLdScript(belge, null, { '@type': 'BreadcrumbList' });
      upsertJsonLdScript(belge, null, { '@type': 'FAQPage' });

      expect(bloklar().map((b) => b.getAttribute('data-ld'))).toEqual(['BreadcrumbList', 'FAQPage']);
    });

    it('türü olmayan veri eskisi gibi her çağrıda yeni blok', () => {
      upsertJsonLdScript(belge, null, [{ '@type': 'Product' }]);
      upsertJsonLdScript(belge, null, [{ '@type': 'Product' }]);

      expect(bloklar()).toHaveLength(2);
    });

    it('kaldırılan bloğun yerine yenisi açılıyor', () => {
      upsertJsonLdScript(belge, null, { '@type': 'Product' }).remove();

      const yeni = upsertJsonLdScript(belge, null, { '@type': 'Product' });

      expect(yeni.isConnected).toBe(true);
      expect(bloklar()).toHaveLength(1);
    });
  });
});
