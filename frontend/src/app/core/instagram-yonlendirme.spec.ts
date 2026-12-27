import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, convertToParamMap, provideRouter } from '@angular/router';

import { instagramdanGeleniAvaGotur } from './instagram-yonlendirme';

describe('instagramdanGeleniAvaGotur', () => {
  const git = (sorgu: Record<string, string | string[]>) => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const rota = { queryParams: sorgu, queryParamMap: convertToParamMap(sorgu) } as unknown as ActivatedRouteSnapshot;
    const sonuc = TestBed.runInInjectionContext(() => instagramdanGeleniAvaGotur(rota, {} as RouterStateSnapshot));
    return sonuc instanceof UrlTree ? TestBed.inject(Router).serializeUrl(sonuc) : sonuc;
  };

  it('Instagram bağlantısını etiketleriyle birlikte yönlendirir', () => {
    expect(git({ utm_source: 'instagram', utm_medium: 'profil' })).toBe('/haftanin-avi?utm_source=instagram&utm_medium=profil');
  });

  it('Instagram kendi etiketini eklese de tanır', () => {
    expect(git({ utm_source: ['x', 'ig'] })).toBe('/haftanin-avi?utm_source=x&utm_source=ig');
  });

  it.each([[{}], [{ utm_source: 'telegram' }], [{ page: '2' }]])('başka ziyaretçi ana sayfada kalır: %s', (sorgu) => {
    expect(git(sorgu as Record<string, string>)).toBe(true);
  });
});
