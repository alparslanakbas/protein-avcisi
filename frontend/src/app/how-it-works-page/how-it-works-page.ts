import { Component, OnInit, inject } from '@angular/core';
import { RouterLink } from '@angular/router';

import { PageMetaService } from '../core/page-meta.service';
import { SiteHeader } from '../site-header/site-header';

@Component({
  selector: 'app-how-it-works-page',
  imports: [RouterLink, SiteHeader],
  templateUrl: './how-it-works-page.html',
  styleUrl: './how-it-works-page.css',
})
export class HowItWorksPage implements OnInit {
  private readonly pageMeta = inject(PageMetaService);

  protected readonly almaKosullari = [
    'Fiyat, ürünün olağan fiyatından en az %7 düşük.',
    'Fiyat, son 60 günde gördüğümüz en düşük fiyat.',
    'Ürünü en az 60 gündür takip ediyoruz ve tükenmiş görünmüyor.',
  ];

  ngOnInit(): void {
    this.pageMeta.set({
      title: 'Nasıl Çalışıyoruz? | Protein Avcısı',
      description: 'Protein Avcısı fiyatları nasıl topluyor, "gerçek indirim" nasıl hesaplanıyor, gelir modelimiz sıralamayı etkiliyor mu — açıkça anlatıyoruz.',
      canonicalPath: '/nasil-calisiyoruz',
    });
  }
}
