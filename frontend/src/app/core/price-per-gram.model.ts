// Takviye dozu sayfalarının tablosu (backend PricePerGramDto). Bir takviyenin bütün ürünleri tek yanıtta geldiği
// için yalnız tablonun kullandığı alanlar var.
export interface PricePerGramItem {
  productId: number;
  productName: string;
  brandName: string;
  imageUrl: string | null;
  packageGrams: number;
  currentPrice: number;
  // null = kaynak stok bilgisi vermiyor (bkz. Deal.inStock).
  inStock: boolean | null;
}
