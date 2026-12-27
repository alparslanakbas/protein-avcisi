import { TestBed } from '@angular/core/testing';

import { AlmaZamani } from './alma-zamani';

describe('AlmaZamani', () => {
  function cizim(bicim: 'rozet' | 'kutu'): HTMLElement {
    const fixture = TestBed.createComponent(AlmaZamani);
    fixture.componentRef.setInput('bicim', bicim);
    fixture.detectChanges();
    return fixture.nativeElement;
  }

  // Tıklanan bir şey değil: "Şimdi al" düğmesi sanılmasın diye ne düğme ne bağlantı.
  it('rozet yalnızca yazı, nedeni ipucunda', () => {
    const rozet = cizim('rozet');

    expect(rozet.textContent?.trim()).toBe('Alma zamanı');
    expect(rozet.querySelector('span')?.title).toContain('son 60 günün en düşük fiyatı');
    expect(rozet.querySelector('a, button')).toBeNull();
  });

  it('kutu nedeni söylüyor ve yöntem sayfasının bölümüne bağlanıyor', () => {
    const kutu = cizim('kutu');

    expect(kutu.textContent).toContain('en az %7 düşük');
    expect(kutu.querySelector('a')?.getAttribute('href')).toBe('/nasil-calisiyoruz#alma-zamani');
  });
});
