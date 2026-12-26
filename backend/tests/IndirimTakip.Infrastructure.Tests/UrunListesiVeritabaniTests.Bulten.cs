using System.Text.RegularExpressions;
using IndirimTakip.Core.Entities;
using IndirimTakip.Infrastructure.Deals;
using IndirimTakip.Infrastructure.Subscribers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace IndirimTakip.Infrastructure.Tests;

/// <summary>
/// Haftalık bülten uçtan uca: gerçek PostgreSQL'den seçim, gövde ve abone damgası. Bültenin önizleme ucu yok;
/// bu test olmadan bir hata ilk kez abonelere giden e-postada görünürdü.
/// </summary>
public partial class UrunListesiVeritabaniTests
{
    private sealed class PostaKutusu : IEmailSender
    {
        public List<(string Kime, string Govde)> Gidenler { get; } = [];

        public Task SendAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            Gidenler.Add((toEmail, htmlBody));
            return Task.CompletedTask;
        }
    }

    [VeritabaniFact]
    public async Task Haftalik_bultende_bir_markadan_en_cok_iki_urun_var()
    {
        await using var db = veri.Baglam();
        db.Subscribers.AddRange(
            new Subscriber { Email = "onayli@bulten.example", Token = "bulten-onayli", IsConfirmed = true, SubscribedAt = DateTimeOffset.UtcNow },
            new Subscriber { Email = "onaysiz@bulten.example", Token = "bulten-onaysiz", SubscribedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        var kutu = new PostaKutusu();
        var bulten = new DigestService(db, Servis(db), kutu, new ConfigurationBuilder().Build());

        // Kontrol: sıranın ilk altısında bir marka sınırı aşıyor, yani bu veri kuralı gerçekten sınıyor.
        var ilkAlti = await Getir(Servis(db), null, null, null, indirimli: true, sayfa: 1, boyut: 6);
        Assert.Contains(ilkAlti.Items.GroupBy(d => d.BrandName), g => g.Count() > OneCikanIndirimler.MarkaBasinaEnFazla);

        var sonuc = await bulten.SendDigestAsync("https://api.example");

        // Bu veritabanında başka testlerin aboneleri de olabiliyor; ölçülen bu testin iki abonesi.
        Assert.Equal(6, sonuc.DealCount);
        var (_, govde) = Assert.Single(kutu.Gidenler, g => g.Kime == "onayli@bulten.example");
        Assert.DoesNotContain(kutu.Gidenler, g => g.Kime == "onaysiz@bulten.example");
        var kimlikler = Regex.Matches(govde, @"/urun/(\d+)").Select(m => int.Parse(m.Groups[1].Value)).Distinct().ToList();
        Assert.Equal(6, kimlikler.Count);
        var markalar = await db.Products.Where(p => kimlikler.Contains(p.Id)).Select(p => p.Brand.Name).ToListAsync();
        Assert.All(markalar.GroupBy(m => m), g => Assert.InRange(g.Count(), 1, OneCikanIndirimler.MarkaBasinaEnFazla));

        // Damga atıldı: aynı hafta ikinci kez gitmiyor.
        var gidenSayisi = kutu.Gidenler.Count;
        Assert.Equal(new DigestResult(0, 0), await bulten.SendDigestAsync("https://api.example"));
        Assert.Equal(gidenSayisi, kutu.Gidenler.Count);
    }
}
