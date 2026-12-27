import { INSTAGRAM, KANALLAR } from './kanallar';

describe('KANALLAR', () => {
  // Bağlantılar bütün sayfalarda ve yapısal veride duruyor: yer tutucu ya da
  // yanlış yapıştırılmış bir adres yayına çıkmasın.
  it.each(KANALLAR.map((kanal) => [kanal.ad, kanal.adres]))('%s adresi gerçek bir kanal adresi', (_ad, adres) => {
    expect(adres).toMatch(/^https:\/\/(t\.me\/[A-Za-z0-9_]{5,32}|(www\.)?whatsapp\.com\/channel\/0029[A-Za-z0-9]{16,30})$/);
  });

  it('Instagram adresi bir profil adresi', () => {
    expect(INSTAGRAM.adres).toMatch(/^https:\/\/www\.instagram\.com\/[a-z0-9._]{1,30}\/$/);
  });
});
