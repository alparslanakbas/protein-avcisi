import { Component, input } from '@angular/core';

import { INSTAGRAM, KANALLAR } from '../core/kanallar';

/**
 * Telegram ve WhatsApp kanallarına, bantta Instagram'a da davet.
 *
 * - "bant": altbilginin en üstünde, bütün sayfalarda. Kanalın kendi mesajı gibi yazılı.
 * - "satir": ana sayfanın girişinde ve ürün penceresinde, yalnız her sabah yazan kanallar. Ürün penceresi telefonda ekranı
 *   kaplıyor, aramadan gelenlerin dörtte biri (28 günde 1.136 inişin 257'si) oraya iniyor
 *   ve altbilgiyi hiç görmüyor.
 */
@Component({
  selector: 'app-kanal-daveti',
  templateUrl: './kanal-daveti.html',
})
export class KanalDaveti {
  readonly bicim = input<'bant' | 'satir'>('bant');

  protected readonly kanallar = KANALLAR;
  protected readonly banttakiler = [
    ...KANALLAR.map((kanal) => ({ ...kanal, yazi: `${kanal.ad} kanalını aç` })),
    { ...INSTAGRAM, yazi: 'Instagram’da Haftanın Avı' },
  ];
}
