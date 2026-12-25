namespace IndirimTakip.Infrastructure.Deals;

/// <summary>
/// Takviye dozu sayfalarının satırı. Sayfa kategorinin tamamını alıp dozu, aramayı ve markayı tarayıcıda uyguluyor;
/// bu yüzden yalnız tablonun okuduğu alanlar var (DealDto açıklama ve besin tablosu da taşıyor).
/// </summary>
public sealed record PricePerGramDto(
    int ProductId,
    string ProductName,
    string BrandName,
    string? ImageUrl,
    decimal PackageGrams,
    decimal CurrentPrice,
    // null = kaynak stok bilgisi vermiyor (bkz. DealDto.InStock).
    bool? InStock);
