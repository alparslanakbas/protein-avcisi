import { URUN_FILTRE_KUTULARI, botKaynagi, kapaliFiltreler } from './urun-filtreleri';
import { URUN_FILTRELERI } from './yonetim.service';

describe('ürün listesi kutucukları', () => {
  // Servise eklenip ekrana konmayan filtre görünmez kalırdı; ekranda olup serviste
  // olmayan ise backend'e hiç gitmezdi.
  it('servisteki her filtrenin ekranda tam bir kutusu var', () => {
    expect(URUN_FILTRE_KUTULARI.map((k) => k.ad).sort()).toEqual([...URUN_FILTRELERI].sort());
  });

  it('başlangıçta bütün filtreler kapalı', () => {
    const filtreler = kapaliFiltreler();
    expect(Object.keys(filtreler).sort()).toEqual([...URUN_FILTRELERI].sort());
    expect(Object.values(filtreler).some(Boolean)).toBe(false);
  });
});

describe('besin botu kaynak notu', () => {
  it('türü ve adresi ayırır', () => {
    expect(botKaynagi('bot:etiket https://cdn.example.com/etiket.png')).toEqual({
      tur: 'etiket',
      adres: 'https://cdn.example.com/etiket.png',
    });
    expect(botKaynagi('bot:arastirma http://ornek.com/urun?id=3 ')).toEqual({
      tur: 'arastirma',
      adres: 'http://ornek.com/urun?id=3',
    });
  });

  it('http(s) dışındaki adresi bağlantıya koymaz', () => {
    expect(botKaynagi('bot:metin javascript:alert(1)')).toEqual({ tur: 'metin', adres: null });
    expect(botKaynagi('bot:ekran')).toEqual({ tur: 'ekran', adres: null });
  });

  it('bot kaynağı olmayan notta bir şey göstermez', () => {
    expect(botKaynagi(null)).toBeNull();
    expect(botKaynagi(undefined)).toBeNull();
    expect(botKaynagi('')).toBeNull();
    expect(botKaynagi('elle')).toBeNull();
  });
});
