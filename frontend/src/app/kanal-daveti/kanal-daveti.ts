import { Component, input } from '@angular/core';

import { KANALLAR } from '../core/kanallar';

/**
 * Telegram ve WhatsApp kanallarına davet.
 *
 * - "bant": altbilginin en üstünde, bütün sayfalarda. Kanalın kendi mesajı gibi yazılı.
 * - "satir": ana sayfanın girişinde ve ürün penceresinde. Ürün penceresi telefonda ekranı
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
}
