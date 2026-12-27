"""Haftanın Avı: canlı fiyattan market broşürü biçiminde Instagram afişi (seçim, metin, çizim).

Sunucuda bot.py kullanıyor. Ürünler "Alma zamanı" işaretlilerden seçiliyor; ürünün altındaki raf çizgisi
kendi kaydettiğimiz fiyat geçmişi.
"""
import base64, datetime as dt, html, io, json, os, re, subprocess, sys, urllib.request
from collections import Counter
from pathlib import Path

from PIL import Image

KLASOR = Path(__file__).resolve().parent
GENEL_API = "https://api.proteinavcisi.com.tr"
API = os.environ.get("AFIS_API", GENEL_API)
SITE = "www.proteinavcisi.com.tr"
AJAN = "Mozilla/5.0 (compatible; ProteinAvcisiBot/1.0; +https://www.proteinavcisi.com.tr)"
WINDOWS = sys.platform == "win32"
GIZLI = {"creationflags": 0x08000000} if WINDOWS else {}  # CREATE_NO_WINDOW: pencere açılıp öndeki programın odağını çalmasın
AYLAR = "Ocak Şubat Mart Nisan Mayıs Haziran Temmuz Ağustos Eylül Ekim Kasım Aralık".split()
AYRILMA = "tan tan tan dan tan dan dan tan den den dan tan".split()  # Ocak'tan, Nisan'dan, Eylül'den…

# Instagram, zayıflama ürününü fiyatıyla satan gönderiyi 18 yaş altına göstermiyor; bu ürünler afişe girmiyor.
# Hormon çağrıştıran adlar ve sağlık vaadi taşıyanlar (takviye reklamında yasak) da öyle.
KATEGORI_DISI = {"yag-yakici", "l-carnitine-cla"}
AD_DISI = re.compile(r"yag yak|burner|thermo|termojen|zayifla|slim|carnitin|karnitin|\bcla\b|bagisiklik|detoks|tedavi"
                     r"|tribu|testo|t-man|\bgh\b|libido|cinsel"
                     r"|\bpack\b|paket|\d\s*[x*]\s*\d|\d\s*adet")  # koli ve çoklu kutu: görseli de boyu da yanıltıyor
KISALTMA = {"wpc", "wpi", "bcaa", "eaa", "zma", "htp", "hcl", "nrg", "hiq", "ssn", "xl"}
VITRIN = ("kreatin", "protein-tozu", "pre-workout", "kilo-hacim")  # büyük kutuya bunlardan biri
TEKRAR = 21  # gün
# Instagram en çok beş etiket alıyor ve genel olanın değil gönderiyi anlatanın işe yaradığını söylüyor: ikisi o haftanın
# ürünlerinden (sıra: en çok aranan tür önce), üçü spor yapanların baktığı Türkçe etiketler.
TUR_ETIKETI = {"protein-tozu": "#proteintozu", "kreatin": "#kreatin", "pre-workout": "#preworkout", "kilo-hacim": "#gainer",
               "amino-asitler": "#aminoasit", "vitamin": "#vitamin"}
KITLE_ETIKETI = ["#sporcubeslenmesi", "#fitnessturkiye", "#vücutgeliştirme"]


class AfisHatasi(Exception):
    pass


def sade(s):
    s = s.replace("İ", "i").replace("I", "ı").lower()
    return s.translate(str.maketrans("ığüşöç", "igusoc"))


def cek(yol, ikili=False, baslik=None):
    adres = yol if yol.startswith("http") else f"{API}/{yol.lstrip('/')}"
    if API != GENEL_API:  # sunucunun kendi içinden: Cloudflare'e çıkıp geri dönmeye gerek yok
        adres = adres.replace(GENEL_API, API)
    with urllib.request.urlopen(urllib.request.Request(adres, headers={"User-Agent": AJAN, **(baslik or {})}), timeout=60) as y:
        return y.read() if ikili else json.load(y)


def bugun():
    return (dt.datetime.now(dt.timezone.utc) + dt.timedelta(hours=3)).date()


def isaretliler():
    hepsi, sayfa = [], 1
    while True:
        parca = cek(f"api/deals?onlyDiscounted=true&pageSize=100&page={sayfa}")["items"]
        hepsi += parca
        if len(parca) < 100:
            break
        sayfa += 1
    if hepsi and "isGoodTimeToBuy" not in hepsi[0]:
        raise AfisHatasi("API'de isGoodTimeToBuy alanı yok")
    uygun = [d for d in hepsi if d["isGoodTimeToBuy"] and d["inStock"] is not False and not d["isStale"] and d["imageUrl"]
             and d["category"] and d["category"] not in KATEGORI_DISI and not AD_DISI.search(sade(d["productName"])) and boyu_belli(d)]
    # Eşit indirimde kilosu ucuz olan önce: aynı kampanyadaki on üründen herkesin aradığı büyük paket çıksın.
    return sorted(uygun, key=lambda d: (-round(d["discountPercent"]), kilo_fiyati(d) or 1e9, d["currentPrice"] - d["referencePrice"]))


def gorsel(veri):
    """Ürün görseli, kenar boşluğu kırpılmış. Zemini beyaz ya da saydam değilse (yaşam fotoğrafı) None."""
    try:
        im = Image.open(io.BytesIO(veri)).convert("RGBA")
    except (OSError, ValueError):
        return None
    zemin = Image.new("RGBA", im.size, "white")
    zemin.alpha_composite(im)
    im = zemin.convert("RGB")
    g, y = im.size
    if any(min(im.getpixel(k)) < 244 for k in ((2, 2), (g - 3, 2), (2, y - 3), (g - 3, y - 3))):
        return None
    kutu = im.convert("L").point(lambda p: 255 if p < 244 else 0).getbbox()
    if not kutu:
        return None
    im = im.crop(kutu)
    im.thumbnail((1100, 1100), Image.LANCZOS)
    b = io.BytesIO()
    im.save(b, "PNG")
    return "data:image/png;base64," + base64.b64encode(b.getvalue()).decode()


def sec(adaylar, adet, gecmis, gun, haric=()):
    """Marka başına bir, önce kategori başına bir ürün; büyük kutu VITRIN'deki en büyük düşüş.

    Afiş haftadan haftaya aynı görünmesin: bir markanın aynı türden ürünü TEKRAR gün boyunca yeniden girmiyor. Geçen haftanın
    markalarından ve aynı bayiden en çok ikişer ürün var; afiş bu iki sınırla dolmazsa ikisi de kalkıyor."""
    gecen = lambda e: (gun - dt.date.fromisoformat(e["gun"])).days
    ayni_tur = {(e["marka"], e["tur"]) for e in gecmis.values() if gecen(e) < TEKRAR}
    gecen_hafta = {e["marka"] for e in gecmis.values() if gecen(e) < 10}
    secilen, sayac = [], Counter()

    def al(d, kategori_siniri, kaynak_siniri):
        marka, tur, bayi = d["brandName"], d["category"], d["seller"] or ""
        if (sayac[marka] or d["productId"] in haric or (marka, tur) in ayni_tur or sayac[tur] >= kategori_siniri
                or (bayi and sayac[bayi] >= kaynak_siniri) or (marka in gecen_hafta and sayac["geçen hafta"] >= kaynak_siniri)):
            return
        if "gorsel" not in d:
            d["gorsel"] = gorsel(cek(d["imageUrl"], ikili=True))
        if d["gorsel"]:
            secilen.append(d)
            sayac.update([marka, tur, bayi] + ["geçen hafta"] * (marka in gecen_hafta))

    buyukler = [d for d in adaylar if d["category"] in VITRIN and miktar(d)[0] >= (240 if miktar(d)[1] == "g" else 60)]
    for kaynak_siniri in (2, 99):
        for kategori_siniri in (1, 2, 99):
            for d in buyukler:
                if not secilen:
                    al(d, kategori_siniri, kaynak_siniri)
            for d in adaylar:
                if secilen and len(secilen) < adet:
                    al(d, kategori_siniri, kaynak_siniri)
    return tek_sayi(secilen[:1] + sorted(secilen[1:], key=lambda d: -d["discountPercent"]))


def tek_sayi(urunler):
    """Bir büyük kutu + ikişerli sıralar: çift sayı boş kutu bırakır."""
    return urunler if len(urunler) % 2 else urunler[:-1]


def hazirla(urunler, adlar, buyuk):
    """Ad, 90 günlük fiyat ve büyük görsel. `buyuk(d)` bayt ya da None döndürür; olmazsa 400 piksellik kopyayla çizilir."""
    for d in urunler:
        d["ad"], d["seri"] = kisa_ad(d, adlar), gunluk(d, 90)
        veri = buyuk(d)
        d["gorsel"] = (veri and gorsel(veri)) or d.get("gorsel") or gorsel(cek(d["imageUrl"], ikili=True))
        if d["gorsel"] is None:
            raise AfisHatasi(f"görselin zemini temiz değil: {d['productId']}")


# --- metin -------------------------------------------------------------------------------------
def tl(x):
    lira, kurus = f"{x:,.2f}".split(".")
    lira = lira.replace(",", ".")
    return lira, "" if kurus == "00" else kurus


def tl_duz(x):
    lira, kurus = tl(x)
    return lira + ("," + kurus if kurus else "") + " TL"


def istanbul(iso):
    return (dt.datetime.fromisoformat(re.sub(r"\.\d+", "", iso)) + dt.timedelta(hours=3)).date()


def gun_ay(g):
    return f"{g.day} {AYLAR[g.month - 1]}"


def dip(d):
    if d.get("lowestSince"):
        g = istanbul(d["lowestSince"])
        return f"{gun_ay(g)}’{AYRILMA[g.month - 1]} beri en düşük"
    return "60 günün en düşüğü"


def harf_duzeni(k):
    """Sitedeki displayName kuralı: Türkçe harf taşımayan büyük harfli kelime İngilizce sayılır."""
    if re.search(r".[-+]|[-+].", k):
        return "".join(p if p in "-+" else harf_duzeni(p) for p in re.split(r"([-+])", k))
    if k.lower() in KISALTMA:
        return k.upper()
    if len(k) < 3 or k != k.upper() or not k.isalpha():
        return k
    return k[0] + (k[1:].replace("I", "ı").replace("İ", "i") if set(k) & set("ÇĞİÖŞÜ") else k[1:]).lower()


def kisa_ad(d, adlar):
    if str(d["productId"]) in adlar:
        return adlar[str(d["productId"])]
    ad = re.sub(r"\s+", " ", d["productName"].split("|")[0].split(" - ")[0]).strip()
    ad = re.sub(r"(?i)^" + re.escape(d["brandName"]) + r"\s*", "", ad)
    if d["seller"] == "protein7.com":  # boydan sonrası kategori + marka + "Yenilenen Fiyatlar" eki
        ad = re.split(r"(?i)\s*-?\s*\b\d+([.,]\d+)?\s*(?:gr|g|kg|ml|mg|kaps[üu]l|tablet|adet|amp[üu]l)\b", ad)[0]
    ad = re.sub(r"(?i)\byenilenen fiyatlar\b|\b\d+([.,]\d+)?\s*(gr|g|gram|kg|ml|kaps[üu]l|caps|tablet|servis|saşe|softjel|softgel)\b", "", ad)
    ad = re.sub(r" \+(?=\w)", " + ", ad)
    kelime = [harf_duzeni(k) for k in ad.replace('"', "").replace("İsolate", "Isolate").replace("Unflavored", "Aromasız").split()]
    if kelime and kelime[-1] in kelime[:-1]:
        kelime.pop()  # "BCAA Powder 4:1:1 Powder"
    return re.sub(r"(\s+[-+*.,]+|[-,\s]+)$", "", " ".join(kelime))


def boy(d):
    b = re.sub(r"(\d)\.(\d)", r"\1,\2", re.sub(r"(?i)\bgr\b", "g", d["size"] or ""))
    return re.sub(r"Kg|Ml|Kapsül|Tablet|Saşe|Softjel", lambda e: e[0].lower(), b)


def miktar(d):
    m = re.fullmatch(r"([\d,]+) (g|kg|kapsül|tablet|saşe|softjel)", boy(d))
    n = float(m[1].replace(",", ".")) if m else 0
    return (n * 1000, "g") if m and m[2] == "kg" else (n, m[2] if m else "")


def boyu_belli(d):
    """Boyu yazmayan ürünün fiyatı afişte bir şey söylemiyor; 120 gramın altı tek kullanımlık paket."""
    n, tur = miktar(d)
    return n >= 120 if tur == "g" else n > 0


def kilo_fiyati(d):
    n, tur = miktar(d)
    return d["currentPrice"] / n * 1000 if tur == "g" and n >= 100 else None


def boy_yaz(d):
    n, tur = miktar(d)
    return f"{n / 1000:g} kg".replace(".", ",") if tur == "g" and n >= 1000 else boy(d)


def birim(d):
    n, tur = miktar(d)
    if n == 1000 and tur == "g":
        return ""  # fiyatın kendisi zaten kilo fiyatı
    if tur == "g":
        return f"kilosu {tl_duz(round(kilo_fiyati(d)))}" if kilo_fiyati(d) else ""
    return f"tanesi {tl_duz(round(d['currentPrice'] / n, 2))}" if n else ""


def nerede(d):
    s = d["seller"]
    return "markanın sitesinde" if not s else s + ("’de" if s.endswith(".tr") else "’da")


# --- çizim -------------------------------------------------------------------------------------
def gunluk(d, gun):
    """Günün en düşük fiyatı; kayıt olmayan güne önceki günün fiyatı."""
    seri = {}
    for p in cek(f"api/products/{d['productId']}/price-history?days=90")["points"]:
        g = istanbul(p["scrapedAt"])
        seri[g] = min(seri.get(g, 1e12), p["price"])
    bugun = max(seri)
    gunler = [bugun - dt.timedelta(days=k) for k in range(gun - 1, -1, -1)]
    dolu, son = [], None
    for g in gunler:
        son = seri.get(g, son)
        if son is not None:
            dolu.append((g, son))
    return dolu


def raf(d, seri, genislik, yukseklik, tavan, bitis):
    """Sıfırdan başlayan alan: olağan fiyat `tavan` piksel yüksekte. Son fiyat etiketin altında sürer."""
    olcek = tavan / d["referencePrice"]
    n = len(seri)
    x = lambda k: bitis * k / n
    yol, onceki = [], None
    for k, (_, f) in enumerate(seri):
        y = yukseklik - min(f * olcek, yukseklik - 4)
        if y != onceki:
            yol.append(f"{x(k):.1f},{onceki if onceki is not None else y:.1f} {x(k):.1f},{y:.1f}")
            onceki = y
    yol.append(f"{genislik},{onceki:.1f}")
    cizgi = " ".join(yol)
    return (f'<svg class="fiyat" width="{genislik}" height="{yukseklik}" viewBox="0 0 {genislik} {yukseklik}">'
            f'<polygon points="0,{yukseklik} {cizgi} {genislik},{yukseklik}" fill="var(--raf)"/>'
            f'<polyline points="{cizgi}" fill="none" stroke="var(--mor)" stroke-width="5" stroke-linejoin="round"/></svg>')


def raf_yazisi(yazi, sinif, seri, olagan, tavan, bitis, sol, alt, punto):
    """Çizginin altına yazılan yazı: çizgi yazının üstünde alçalıyorsa yazı da iner."""
    n, sag = len(seri), sol + len(yazi) * punto * .39
    ustunde = [f for k, (_, f) in enumerate(seri) if bitis * (k + 1) / n > sol and bitis * k / n < sag]
    dip_y = tavan * min(ustunde + ([seri[-1][1]] if sag > bitis else [])) / olagan
    return f'<p class="{sinif}" style="left:{sol:.0f}px;bottom:{max(5, min(alt, dip_y - punto - 9)):.0f}px">{yazi}</p>'


def olagan_yazisi(d, seri, tavan, bitis, sol):
    """Olağan fiyatı, çizginin o düzeyde yeterince uzun sürdüğü ilk yerin altına yazar."""
    yazi, n, bas = f'olağan fiyatı {tl_duz(d["referencePrice"])}', len(seri), None
    for k, f in enumerate([f for _, f in seri] + [0]):
        if f >= d["referencePrice"] * .97:
            bas = k if bas is None else bas
        elif bas is not None:
            x = max(sol, bitis * bas / n + 9)
            if x + len(yazi) * 29 * .39 <= bitis * k / n - 5:
                return raf_yazisi(yazi, "duzey", seri, d["referencePrice"], tavan, bitis, x, tavan - 48, 29)
            bas = None
    return ""


def yildiz(yuzde):
    from math import cos, sin, pi
    nokta = " ".join(f"{50 + r * cos(a):.1f},{50 + r * sin(a):.1f}" for i in range(32)
                     for a, r in [(i * pi / 16, 49 if i % 2 == 0 else 41)])
    return f'<div class="yildiz"><svg viewBox="0 0 100 100"><polygon points="{nokta}"/></svg><span>%{round(yuzde)}</span></div>'


def etiket(d):
    lira, kurus = tl(d["currentPrice"])
    return (f'<div class="etiket"><p class="eski"><s>{tl_duz(d["referencePrice"])}</s></p>'
            f'<p class="yeni"><span class="lira">{lira}</span><span class="kurus">{"," + kurus if kurus else ""}<i>TL</i></span></p>'
            f'<p class="yer">{html.escape(nerede(d))}</p></div>')


def ad(d):
    alt = ", ".join(p for p in (boy_yaz(d), birim(d)) if p)
    return f'<div class="ad"><small>{html.escape(d["brandName"])}</small><strong>{html.escape(d["ad"])}</strong><em>{html.escape(alt)}</em></div>'


def hucre(d, buyuk=False):
    g, y, tavan, bitis = (1000, 416, 104, 500) if buyuk else (494, 274, 72, 262)
    return (f'<div class="hucre{" buyuk" if buyuk else ""}">{raf(d, d["seri"][-60:], g, y, tavan, bitis)}'
            f'<div class="urun"><img src="{d["gorsel"]}" alt=""></div>{yildiz(d["discountPercent"])}{ad(d)}{etiket(d)}'
            f'{raf_yazisi(dip(d), "raf-yazi", d["seri"][-60:], d["referencePrice"], tavan, bitis, *((40, 24, 38) if buyuk else (18, 16, 22)))}</div>')


A_HARFI = ('<svg viewBox="173 237 733 604"><path d="M487 237H620Q632 239 640 255L903 795Q908 822 875 840H740Q722 838 712 820L661 716 '
           '745 575Q752 520 715 512L597 498Q592 496 590 490L553 417Q546 409 539 417L420 648 573 580 554 542Q552 531 563 530L705 545'
           'Q711 548 709 555L638 679Q631 685 625 679L604 638 370 777 347 820Q337 838 320 840H200Q172 838 173 800L465 255Q473 239 487 237Z"/></svg>')


# Uzun ürün adı fiyat etiketinin altında, raf yazısı arkasında kalmasın: sığana kadar küçült.
SIGDIR = """<script>document.fonts.ready.then(() => { for (const h of document.querySelectorAll(".hucre")) {
  const ad = h.querySelector(".ad"), s = ad.querySelector("strong"), sinir = h.querySelector(".etiket").offsetTop - 8;
  let b = parseFloat(getComputedStyle(s).fontSize);
  while (ad.offsetTop + ad.offsetHeight > sinir && b > 20) s.style.fontSize = --b + "px";
  const y = h.querySelector(".raf-yazi"), sag = h.querySelector(".etiket").offsetLeft - 12;
  let p = parseFloat(getComputedStyle(y).fontSize);
  while (y.offsetLeft + y.offsetWidth > sag && p > 16) y.style.fontSize = (p -= .5) + "px";
}})</script>"""


YAZI = (("BarlowSemiCondensed-Regular", 400, "87.5%"), ("BarlowSemiCondensed-SemiBold", 600, "87.5%"),
        ("BarlowCondensed-SemiBold", 600, "75%"), ("BarlowCondensed-Bold", 700, "75%"))
LOGO = next(p for p in (KLASOR / "logo-2@3x.png", KLASOR.parent / "frontend/public/brand/logo-2@3x.png") if p.exists())
b64 = lambda yol: base64.b64encode(yol.read_bytes()).decode()


def belge(govde, sinif, y):
    css = "".join(f'@font-face{{font-family:Afis;src:url(data:font/ttf;base64,{b64(KLASOR / "yazi" / f"{ad}.ttf")});font-weight:{agirlik};font-stretch:{en}}}'
                  for ad, agirlik, en in YAZI) + (KLASOR / "afis.css").read_text(encoding="utf-8")
    return (f'<!doctype html><html lang="tr"><meta charset="utf-8"><style>{css}\nbody{{height:{y}px}}</style>'
            f'<body class="{sinif}"><div class="isin"></div>{govde}{SIGDIR}</body></html>')


def son(gun, pencere=60):
    return (f'<div class="son"><div><img src="data:image/png;base64,{b64(LOGO)}" alt=""><b>{SITE}</b></div><p>Raf çizgisi, ürünün son {pencere} günlük fiyatıdır.<br>'
            f'Fiyatlar {gun_ay(gun)} {gun.year} tarihli, mağaza değiştirebilir.</p></div>')


def afis(urunler, gun, sinif, y):
    bas = (f'<div class="bas"><h1>HAFTANIN{A_HARFI}<span class="avi">VI</span></h1>'
           f'<div class="tarih"><b>{gun.day}</b><span>{AYLAR[gun.month - 1]}</span></div></div>'
           f'<p class="alt">{"Beş markadan beş ürün, hepsi" if len({d["brandName"] for d in urunler}) == len(urunler) == 5 else "Hepsi"}'
           f' son 60 günün en düşük fiyatında</p>')
    hucreler = hucre(urunler[0], True) + "".join(hucre(d) for d in urunler[1:])
    return belge(f'<div class="sayfa">{bas}<div class="hucreler">{hucreler}</div>{son(gun)}</div>', sinif, y)


def tek(d, gun):
    seri = d["seri"]
    return belge(f'<div class="sayfa"><div class="tek">{raf(d, seri, 1000, 1194, 300, 600)}{ad(d)}'
                 f'<div class="urun"><img src="{d["gorsel"]}" alt=""></div>{yildiz(d["discountPercent"])}{etiket(d)}'
                 f'{olagan_yazisi(d, seri, 300, 600, 44)}'
                 f'<p class="duzey" style="right:34px;bottom:{300 * d["currentPrice"] / d["referencePrice"] - 48:.0f}px">bugün {tl_duz(d["currentPrice"])}</p>'
                 f'{raf_yazisi(dip(d), "raf-yazi", seri, d["referencePrice"], 300, 600, 44, 128, 50)}<p class="eksen" style="left:44px">{gun_ay(seri[0][0])}</p>'
                 f'<p class="eksen" style="right:34px">{gun_ay(seri[-1][0])}</p></div>{son(gun, 90)}</div>', "", 1350)


def tarayici_bul():
    for p in ("/usr/bin/chromium-headless-shell", r"C:\Program Files\Google\Chrome\Application\chrome.exe",
              r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"):
        if os.path.exists(p):
            return p
    raise AfisHatasi("tarayıcı bulunamadı")


def ciz(tarayici, sayfa, hedef, y, gecici):
    kaynak = Path(gecici) / (hedef.stem + ".html")
    kaynak.write_text(sayfa, encoding="utf-8")
    # Konteynerde kum havuzu kurulamıyor (yetkiler kapalı); çizilen sayfa bizim, dışarıdan hiçbir şey yüklemiyor.
    ek = ["--headless=new"] if WINDOWS else ["--no-sandbox", "--disable-dev-shm-usage"]
    subprocess.run([tarayici, *ek, "--disable-gpu", "--hide-scrollbars", "--no-first-run", "--virtual-time-budget=2000", f"--user-data-dir={gecici}/profil",
                    "--force-device-scale-factor=1", f"--window-size=1080,{y}", f"--screenshot={hedef}", kaynak.as_uri()],
                   capture_output=True, timeout=90, **GIZLI)
    if hedef.exists():
        with Image.open(hedef) as im:
            if im.size == (1080, y):
                return
    raise AfisHatasi(f"çizilemedi: {hedef.name}")


def hepsini_ciz(urunler, gun, hedef, gecici):
    """1-afis, 2…n tek ürün sayfaları ve hikaye (PNG). Kaydırmalı gönderinin sırasıyla döner, hikâye sonda."""
    tarayici = tarayici_bul()
    sayfalar = [("1-afis", afis(urunler, gun, "", 1350), 1350)]
    sayfalar += [(f"{k}-urun-{d['productId']}", tek(d, gun), 1350) for k, d in enumerate(urunler, 2)]
    sayfalar.append(("hikaye", afis(urunler, gun, "hikaye", 1920), 1920))
    for ad, sayfa, y in sayfalar:
        ciz(tarayici, sayfa, hedef / f"{ad}.png", y, gecici)
    return [hedef / f"{ad}.png" for ad, _, _ in sayfalar]


def satir(d):
    return (f"{d['brandName']} {d['ad']}{' ' + boy_yaz(d) if boy(d) else ''}: {tl_duz(d['currentPrice'])}"
            f" (olağan fiyatı {tl_duz(d['referencePrice'])}, {nerede(d)})")


def etiketler(urunler):
    turler = {d["category"] for d in urunler}
    return " ".join([e for tur, e in TUR_ETIKETI.items() if tur in turler][:2] + KITLE_ETIKETI)


def aciklama(urunler, gun):
    hepsi = {3: "Üçü de", 5: "Beşi de", 7: "Yedisi de"}.get(len(urunler), "Hepsi")
    return "\n".join([f"Haftanın avı, {gun_ay(gun)}. {hepsi} son 60 günün en düşük fiyatında.", "", *map(satir, urunler), "",
                      "Ürünün altındaki çizgi kendi kaydettiğimiz fiyat geçmişi; mağazanın yazdığı eski fiyat değil.",
                      "Mağaza bağlantısı sitede: profildeki bağlantıya gir, ürünün adını arat. Fiyatı mağaza değiştirebilir, almadan önce bak.", "",
                      etiketler(urunler)])
