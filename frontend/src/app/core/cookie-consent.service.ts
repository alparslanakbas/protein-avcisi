import { isPlatformBrowser } from '@angular/common';
import { Injectable, PLATFORM_ID, inject, signal } from '@angular/core';

export type CookieConsentStatus = 'accepted' | 'rejected' | null;

const STORAGE_KEY = 'cookie-consent';

// Bu tercih henüz hiçbir şeyi durdurmuyor: AdSense betiği (adsense-script.ts)
// sunucunun HTML'inde geliyor, Google'a bağlanıp bir deneme çerezi koyuyor
// (27 Aralık 2026'da ölçüldü; politika sayfaları da böyle yazıyor). AdSense
// incelemesi bitince betiğin yüklenmesi `status() === 'accepted'` koşuluna
// bağlanacak; inceleme sürerken kod sayfadan kalkarsa başvuru reddedilebilir.
@Injectable({ providedIn: 'root' })
export class CookieConsentService {
  private readonly isBrowser = isPlatformBrowser(inject(PLATFORM_ID));

  readonly status = signal<CookieConsentStatus>(this.readStoredStatus());

  accept(): void {
    this.setStatus('accepted');
  }

  reject(): void {
    this.setStatus('rejected');
  }

  private setStatus(status: 'accepted' | 'rejected'): void {
    this.status.set(status);
    if (this.isBrowser) {
      localStorage.setItem(STORAGE_KEY, status);
    }
  }

  private readStoredStatus(): CookieConsentStatus {
    if (!this.isBrowser) return null;
    const stored = localStorage.getItem(STORAGE_KEY);
    return stored === 'accepted' || stored === 'rejected' ? stored : null;
  }
}
