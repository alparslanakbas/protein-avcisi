export interface ArticleSummary {
  id: number;
  title: string;
  slug: string;
  summary: string;
  coverImageUrl: string | null;
  publishedAt: string;
  /** İçerik yenilendiyse (ör. yeni ölçüm) o tarih; hiç yenilenmediyse null. */
  updatedAt: string | null;
}

export interface Article extends ArticleSummary {
  body: string;
}
