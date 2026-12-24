using IndirimTakip.Infrastructure.Articles;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Rehber yazısının "Güncellendi" tarihi, gerçek PostgreSQL'de: yalnız istenince değişmeli. Her küçük
/// düzeltmede ilerleseydi okura ve arama motoruna olmayan bir yenilik bildirirdi.
/// </summary>
public class YaziGuncellemeTests(YaziVeritabani vt) : IClassFixture<YaziVeritabani>
{
    [VeritabaniFact]
    public async Task Guncellendi_tarihi_yalniz_istenince_yaziliyor()
    {
        await using var db = vt.Baglam();
        var servis = new ArticleService(db);
        var ilk = await servis.CreateAsync(new CreateArticleRequest("Ekim ölçümü", "olcum", "Özet", "<p>Ekim</p>", null));
        Assert.Null(ilk!.UpdatedAt);

        var duzeltme = await servis.UpdateAsync("olcum", new UpdateArticleRequest(null, "Düzeltilmiş özet", null, null));
        Assert.Equal("Düzeltilmiş özet", duzeltme!.Summary);
        Assert.Null(duzeltme.UpdatedAt);

        var once = DateTimeOffset.UtcNow.AddSeconds(-5);
        await servis.UpdateAsync("olcum", new UpdateArticleRequest("Kasım ölçümü", null, "<p>Kasım</p>", null, MarkUpdated: true));

        // Taze bağlamla okunuyor: bellekteki nesne değil, veritabanına yazılan değer.
        await using var kontrol = vt.Baglam();
        var yazi = await new ArticleService(kontrol).GetBySlugAsync("olcum");
        var satir = Assert.Single(await new ArticleService(kontrol).GetPublishedArticlesAsync());
        Assert.Equal("Kasım ölçümü", yazi!.Title);
        Assert.Equal("Düzeltilmiş özet", yazi.Summary);
        Assert.True(yazi.UpdatedAt >= once);
        Assert.Equal(yazi.UpdatedAt, satir.UpdatedAt);
        Assert.True(yazi.PublishedAt < yazi.UpdatedAt, "ilk yayın tarihi değişmemeli");
    }
}

public sealed class YaziVeritabani : IAsyncLifetime
{
    public string? Baglanti { get; } = Turet(Environment.GetEnvironmentVariable("TEST_DB"));

    private static string? Turet(string? testDb)
    {
        if (string.IsNullOrEmpty(testDb))
            return null;
        var builder = new NpgsqlConnectionStringBuilder(testDb);
        builder.Database += "_yazi";
        return builder.ConnectionString;
    }

    public AppDbContext Baglam() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Baglanti).Options);

    public async Task InitializeAsync()
    {
        if (string.IsNullOrEmpty(Baglanti))
            return;

        var ad = new NpgsqlConnectionStringBuilder(Baglanti).Database ?? string.Empty;
        if (!ad.Contains("test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"TEST_DB '{ad}' veritabanını gösteriyor; adında 'test' geçmeli.");

        await using var db = Baglam();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
