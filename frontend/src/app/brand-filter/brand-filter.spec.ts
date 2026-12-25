import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';

import { BrandFilter } from './brand-filter';

@Component({
  imports: [BrandFilter],
  template: `<app-brand-filter [brands]="['BigJoy', 'HIQ', 'SSN']" [selected]="secili()" (selectedChange)="secili.set($event)" />`,
})
class Sayfa {
  readonly secili = signal(new Set<string>());
}

describe('BrandFilter', () => {
  let sayfa: ComponentFixture<Sayfa>;
  const kutu = () => sayfa.nativeElement.querySelector('select') as HTMLSelectElement;
  const secenekler = () => [...kutu().options].map((o) => o.text);
  const etiketler = () => [...sayfa.nativeElement.querySelectorAll('button')] as HTMLButtonElement[];

  async function sec(deger: string): Promise<void> {
    kutu().value = deger;
    kutu().dispatchEvent(new Event('change'));
    await sayfa.whenStable();
  }

  beforeEach(async () => {
    sayfa = TestBed.createComponent(Sayfa);
    await sayfa.whenStable();
  });

  it('seçilen markayı ekler, listeden çıkarır ve etiketini gösterir', async () => {
    expect(secenekler()).toEqual(['Tüm markalar', 'BigJoy', 'HIQ', 'SSN']);

    await sec('HIQ');
    expect([...sayfa.componentInstance.secili()]).toEqual(['HIQ']);
    expect(secenekler()).toEqual(['Tüm markalar', 'HIQ', 'BigJoy', 'SSN']);
    expect(kutu().selectedOptions[0].text).toBe('HIQ');

    await sec('SSN');
    expect(kutu().selectedOptions[0].text).toBe('2 marka seçili');
    expect(etiketler().map((e) => e.textContent!.trim())).toEqual(['HIQ', 'SSN']);
  });

  it('etiket o markayı, "Tüm markalar" hepsini kaldırır', async () => {
    await sec('HIQ');
    await sec('SSN');

    etiketler()[0].click();
    await sayfa.whenStable();
    expect([...sayfa.componentInstance.secili()]).toEqual(['SSN']);

    await sec('');
    expect(sayfa.componentInstance.secili().size).toBe(0);
    expect(etiketler()).toHaveLength(0);
    expect(kutu().selectedOptions[0].text).toBe('Tüm markalar');
  });
});
