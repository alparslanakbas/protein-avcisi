import { Component, input } from '@angular/core';

/**
 * "Alma zamanı" işareti (Deal.isGoodTimeToBuy; kuralı ve ölçümü backend AlmaZamani'da).
 *
 * Adı bilerek "Şimdi al" değil: mağazalarda o yazı satın alma düğmesinin adı, rozet düğme sanılırdı.
 *
 * - "rozet": kartlarda ürün görselinin sol alt köşesinde, tablo ve listelerde satır içinde.
 * - "kutu": ürün penceresinde ve inceleme sayfasında, işaretin nedeniyle birlikte.
 */
@Component({
  selector: 'app-alma-zamani',
  templateUrl: './alma-zamani.html',
})
export class AlmaZamani {
  readonly bicim = input<'rozet' | 'kutu'>('rozet');
}
