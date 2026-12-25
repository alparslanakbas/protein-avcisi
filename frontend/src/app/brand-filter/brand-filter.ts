import { Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';

import { filterSelectValue, readFilterSelection, tekSecimEtiketi } from '../core/filter-select';

/**
 * Hesaplama sayfalarındaki tabloların marka süzgeci: ana sayfadaki gibi bir seçme kutusu ve silinebilir etiketler.
 *
 * Eskiden her marka bir düğmeydi. Tablolar kategorinin tamamını listeleyince kreatin 56 markaya çıktı ve düğmeler
 * telefonda tabloyu yaklaşık 480 piksel aşağı itti (25 Aralık 2026).
 */
@Component({
  selector: 'app-brand-filter',
  imports: [FormsModule],
  templateUrl: './brand-filter.html',
  // Kutu ve etiketler, arama kutusuyla aynı satırda akıyor.
  host: { class: 'contents' },
})
export class BrandFilter {
  readonly brands = input.required<readonly string[]>();
  readonly selected = input.required<ReadonlySet<string>>();
  readonly selectedChange = output<Set<string>>();

  protected readonly value = computed(() => filterSelectValue(this.selected().size));
  protected readonly label = computed(() => tekSecimEtiketi(this.selected(), (ad) => ad, (n) => `${n} marka seçili`));

  protected onSelect(value: string): void {
    const selection = readFilterSelection(value);
    if (selection.kind === 'clear') this.selectedChange.emit(new Set());
    if (selection.kind === 'toggle') this.toggle(selection.value);
  }

  protected toggle(brand: string): void {
    const next = new Set(this.selected());
    if (!next.delete(brand)) next.add(brand);
    this.selectedChange.emit(next);
  }
}
