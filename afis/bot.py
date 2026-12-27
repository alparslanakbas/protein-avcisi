"""Haftanın Avı botu: salı afiş, cuma video. Sunucuda cron açıyor (scripts/afis.sh), iş bitince kapanıyor.

    hazirla [dk]  ürünleri seçer, çizer, yöneticinin Telegram sohbetine yollar; paylaşım saatine kadar düğmeleri dinler
    paylas        fiyatları yeniden okutur, hâlâ işaretli ürünlerle yeniden çizer, Instagram'da paylaşır
    video [dk]    salı günkü ürünlerin videosunu çizip sohbete yollar; paylaşım saatine kadar düğmeleri dinler
    video-paylas  fiyatları yeniden okutur, değişen varsa videoyu yeniden çizer, Instagram'da paylaşır
    anahtar       Instagram anahtarını sorar (ekrana yazmaz), hesabı gösterir, onaydan sonra saklar

Instagram anahtarı yoksa bot yalnız Telegram'a yollar, paylaşım elle yapılır.
"""
import base64, datetime as dt, getpass, http.client, io, json, os, re, secrets, shutil, signal, sys, tempfile, time, traceback
import urllib.error, urllib.request
from pathlib import Path
from urllib.parse import quote, urlencode

from PIL import Image

import afis, video

VERI = Path(os.environ.get("AFIS_VERI", "/veri"))
YAYIN = Path(os.environ.get("AFIS_YAYIN", "/gorsel"))  # ürün görsellerinin afis/ alt dizini; arka uç herkese açık sunuyor
YAYIN_ADRESI = afis.GENEL_API + "/api/gorsel/afis"
HAFTA = YAYIN / ".hafta.json"  # sitedeki /haftanin-avi sayfasının listesi (arka uç: HaftaninAviServisi)
TELEGRAM = os.environ.get("AFIS_TELEGRAM", "https://api.telegram.org")
GRAPH = os.environ.get("AFIS_GRAPH", "https://graph.facebook.com")
SURUM = "v27.0"
SOHBET = os.environ.get("TELEGRAM_YONETICI_SOHBET", "")
YONETIM = {"X-Admin-Key": os.environ.get("ADMIN_API_KEY", "")}
PAYLASIM = dt.time(9, 0)  # UTC; cron'daki "paylas" saati
VIDEO_PAYLASIM = dt.time(17, 0)  # UTC; cron'daki "video-paylas" saati
ADET = 5
DURUM = {"afis": "durum.json", "video": "video.json"}
YER_UYARISI, EN_AZ_YER = 6, 3  # GB; sunucuda bunun altında boş yer kalırsa: haber verir / video çizmez


class BotHatasi(Exception):
    pass


class Ulasilamadi(BotHatasi):
    """Cevap gelmedi: karşı taraf isteği işlemiş de olabilir."""


class Hazirlanamadi(BotHatasi):
    """Instagram dosyayı aldı ama işleyemedi; belgesi yenisini denemeyi söylüyor."""


class Reddedildi(BotHatasi):
    def __init__(self, kod, govde):
        try:
            j = json.loads(govde)
        except ValueError:
            j = {}
        h = j.get("error") if isinstance(j.get("error"), dict) else {}
        self.kod, self.hata = kod, h.get("code")
        metin = f"{kod}/{h.get('code', '')}/{h.get('error_subcode', '')} {h.get('error_user_msg') or h.get('message') or j.get('description') or ''}".strip()
        super().__init__(re.sub(r"[\w|-]{40,}", "…", metin))  # Meta bozuk bulduğu anahtarı hata metninde geri yazıyor


def iste(adres, govde=None, baslik=None, sure=60):
    """JSON isteği. Hatada adres YAZILMAZ: Telegram anahtarı adresin içinde duruyor."""
    veri = None if govde is None else json.dumps(govde).encode()
    baslik = {"User-Agent": afis.AJAN, **({"Content-Type": "application/json"} if veri else {}), **(baslik or {})}
    try:
        with urllib.request.urlopen(urllib.request.Request(adres, veri, baslik), timeout=sure) as y:
            return json.loads(y.read() or b"null")
    except urllib.error.HTTPError as e:
        raise Reddedildi(e.code, e.read(4000)) from None
    except (OSError, http.client.HTTPException, ValueError) as e:
        raise Ulasilamadi(type(e).__name__) from None


def oku(ad):
    yol = VERI / ad
    return json.loads(yol.read_text(encoding="utf-8")) if yol.exists() else {}


def yaz(ad, veri):
    gecici = VERI / f".{ad}"
    gecici.write_text(json.dumps(veri, ensure_ascii=False, indent=1), encoding="utf-8")
    gecici.chmod(0o600)
    gecici.replace(VERI / ad)


def kaydet(durum):
    yaz(DURUM[durum["tur"]], durum)


def simdi():
    return dt.datetime.now(dt.timezone.utc)


def bos_yer():
    """Sunucunun diskindeki boş yer, GB."""
    return shutil.disk_usage(YAYIN).free / 1e9


# --- Telegram ----------------------------------------------------------------------------------
def telegram(yontem, sure=60, **alan):
    return iste(f"{TELEGRAM}/bot{os.environ['TELEGRAM_BOT_TOKEN']}/{yontem}", alan, sure=sure)["result"]


def yolla(metin, dugmeler=None):
    ek = {"reply_markup": {"inline_keyboard": [[{"text": yazi, "callback_data": veri}] for yazi, veri in dugmeler]}} if dugmeler else {}
    return telegram("sendMessage", chat_id=SOHBET, text=metin, link_preview_options={"is_disabled": True}, **ek)["message_id"]


def kontrol_mesaji(durum):
    """Afişin ya da videonun altındaki mesaj ve düğmeleri, durumun son hâliyle."""
    if durum["tur"] == "video":
        return video_mesaji(durum)
    gun = durum["gun"]
    if durum["asama"] == "gecildi":
        return "Bu hafta paylaşılmayacak.", [("Yine de paylaş", f"geri|{gun}")]
    yeniden = ("Başka ürünlerle çiz", f"yeniden|{gun}")
    if not durum["otomatik"]:
        neden = durum["uyari"] or "Instagram anahtarı eklenmediği için kendim paylaşamıyorum"
        return (f"Bu haftanın afişi. {neden}; görselleri kaydedip üstteki metinle paylaşabilirsin. "
                "Profildeki bağlantının açtığı sayfada artık bu ürünler var."), [yeniden]
    return ("Bu haftanın afişi. Saat 12.00'de fiyatları yeniden okuyup Instagram'da paylaşacağım; o saate kadar fiyatı yükselen "
            "ürün olursa çıkarırım."), [("Bu hafta geç", f"gec|{gun}"), yeniden]


def kontrolu_tazele(durum):
    metin, dugmeler = kontrol_mesaji(durum)
    telegram("editMessageText", chat_id=SOHBET, message_id=durum["kontrol"], text=metin, link_preview_options={"is_disabled": True},
             reply_markup={"inline_keyboard": [[{"text": yazi, "callback_data": veri}] for yazi, veri in dugmeler]})


def dinleme_sonu(paylasim, dakika):
    return time.time() + dakika * 60 if dakika is not None else dt.datetime.combine(simdi().date(), paylasim, dt.timezone.utc).timestamp() - 180


def dinle(durum, bitis):
    """Düğme basışlarını `bitis` anına kadar işler; bir kez de beklemeden bakar."""
    while True:
        kalan = max(0, int(bitis - time.time()))
        try:
            gelenler = telegram("getUpdates", sure=70, offset=durum["sira"], timeout=min(50, kalan), allowed_updates=["message", "callback_query"])
        except (Ulasilamadi, Reddedildi) as e:
            print("getUpdates:", e)
            gelenler = []
            time.sleep(min(20, kalan))
        for g in gelenler:
            durum["sira"] = g["update_id"] + 1
            kaydet(durum)
            if "callback_query" in g:
                dugme(g["callback_query"], durum)
        if not kalan and not gelenler:
            return


def dugme(basis, durum):
    if str(basis["from"]["id"]) != SOHBET:
        return
    is_, _, kimlik = basis.get("data", "").partition("|")
    gecerli = kimlik == durum["gun"] + ("-video" if durum["tur"] == "video" else "") and durum["asama"] in ("hazir", "gecildi")
    try:
        telegram("answerCallbackQuery", callback_query_id=basis["id"], **({} if gecerli else {"text": "Bu düğme geçmişte kaldı."}))
    except Reddedildi:
        pass  # eski basışa cevap verilemiyor, işin kendisine engel değil
    if not gecerli:
        return
    if is_ in ("gec", "geri"):
        durum["asama"] = "gecildi" if is_ == "gec" else "hazir"
        kaydet(durum)
        kontrolu_tazele(durum)
    elif is_ == "yeniden" and durum["asama"] == "hazir":
        telegram("editMessageText", chat_id=SOHBET, message_id=durum["kontrol"], text="Başka ürünlerle çiziyorum, bir iki dakika sürer.")
        if not sec_ve_gonder(durum):
            yolla("Başka uygun ürün kalmadı, üstteki afiş geçerli.")
            durum["kontrol"] = yolla(*kontrol_mesaji(durum))
            kaydet(durum)


# --- afiş --------------------------------------------------------------------------------------
def buyuk_gorsel(d):
    """Mağazadaki büyük görsel. İsteği imzalı bot kimliğiyle arka uç yapıyor, konteyner mağazaya gitmiyor."""
    try:
        return afis.cek(f"api/dev/products/{d['productId']}/buyuk-gorsel", ikili=True, baslik=YONETIM)
    except OSError as e:
        print("büyük görsel yok:", d["productId"], e)
        return None


def ciz_ve_yayina_koy(urunler, gun):
    """Afişi çizip JPEG'leri herkese açık dizine koyar, adresleri döndürür (Telegram ve Instagram görseli adresten alıyor).
    Klasör adı tahmin edilemiyor; dizinin listesi de yok."""
    afis.hazirla(urunler, json.loads((afis.KLASOR / "adlar.json").read_text(encoding="utf-8")), buyuk_gorsel)
    klasor = f"{gun}-{secrets.token_hex(4)}"
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as gecici:
        pngler = afis.hepsini_ciz(urunler, gun, Path(gecici), gecici)
        (YAYIN / klasor).mkdir()
        for p in pngler:
            Image.open(p).convert("RGB").save(YAYIN / klasor / f"{p.stem}.jpg", "JPEG", quality=92, subsampling=0, optimize=True)
    for d in urunler:
        im = Image.open(io.BytesIO(base64.b64decode(d["gorsel"].partition(",")[2])))
        im.thumbnail((640, 640), Image.LANCZOS)
        im.save(YAYIN / klasor / f"{d['productId']}.webp", "WEBP", quality=86, method=6)
    return [f"{YAYIN_ADRESI}/{klasor}/{p.stem}.jpg" for p in pngler]


def siteye_koy(durum):
    """Sayfa, gönderi çıkarken bu haftanın ürünlerine geçiyor. Fiyatı arka uç kendisi okuyor; buradaki, afişte yazan fiyat.
    Ürün görseli de veriliyor: sitedeki kopyaların kenarı boş, ürün çizginin üstünde durmuyor."""
    klasor = durum["afis"].rsplit("/", 1)[0]
    veri = {"gun": durum["gun"], "afis": durum["afis"],
            "urunler": [{"id": u["id"], "ad": u["ad"], "fiyat": u["fiyat"], "gorsel": f"{klasor}/{u['id']}.webp"} for u in durum["urunler"]]}
    gecici = HAFTA.with_suffix(".yeni")
    gecici.write_text(json.dumps(veri, ensure_ascii=False), encoding="utf-8")
    gecici.replace(HAFTA)


def eskileri_sil(gun):
    kullanilan = HAFTA.read_text(encoding="utf-8") if HAFTA.exists() else ""  # haftalarca afiş çıkmazsa sayfa eskisini gösteriyor
    for k in YAYIN.iterdir():
        if (re.fullmatch(r"\d{4}-\d\d-\d\d-[0-9a-f]{8}", k.name) and (gun - dt.date.fromisoformat(k.name[:10])).days > 30
                and k.name not in kullanilan):
            shutil.rmtree(k)


def beklerek_oku(liste):
    """Arka uç o sırada bir yayınla yeniden açılıyor olabilir: hafta boş geçmesin, birkaç dakika sonra yeniden deneniyor."""
    for bekle in (60, 240, 0):
        try:
            return liste()
        except (OSError, ValueError) as e:
            if not bekle:
                raise
            print("ürünler okunamadı, yeniden denenecek:", type(e).__name__)
            time.sleep(bekle)


def sec_ve_gonder(durum):
    gun = dt.date.fromisoformat(durum["gun"])
    adaylar = beklerek_oku(afis.isaretliler)
    urunler = afis.sec(adaylar, ADET, oku("gecmis.json"), gun, durum["denenen"])
    print(len(adaylar), "adaydan", len(urunler), "ürün seçildi")
    if len(urunler) < 3:
        return False
    adresler = ciz_ve_yayina_koy(urunler, gun)
    metin = afis.aciklama(urunler, gun)
    elle = not durum["otomatik"]  # hikâyeyi yalnız bot paylaşıyor; elle paylaşana fazladan iş çıkarmasın
    telegram("sendMediaGroup", sure=120, chat_id=SOHBET, media=[{"type": "photo", "media": a} for a in (adresler[:-1] if elle else adresler)])
    yolla(metin)
    durum["denenen"] += [d["productId"] for d in urunler]
    durum["urunler"] = [{"id": d["productId"], "ad": f"{d['brandName']} {d['ad']}", "marka": d["brandName"], "tur": d["category"],
                         "fiyat": d["currentPrice"], "bayi": bool(d["seller"])} for d in urunler]
    durum.update(asama="hazir", afis=adresler[0])
    if elle:
        siteye_koy(durum)
    durum["kontrol"] = yolla(*kontrol_mesaji(durum))
    kaydet(durum)
    return True


def yeni_durum(tur, **alan):
    eskileri_sil(afis.bugun())
    if (yer := bos_yer()) < YER_UYARISI:
        yolla(f"Sunucuda {yer:.1f} GB boş yer kaldı, temizlik gerekiyor.".replace(".", ",", 1))
    kayit, uyari = anahtari_dene()
    bekleyen = telegram("getUpdates", offset=-1)  # önceki haftadan kalan basışlar atlansın
    durum = {"tur": tur, "gun": str(afis.bugun()), "asama": "yok", "otomatik": bool(kayit), "uyari": uyari,
             "sira": bekleyen[-1]["update_id"] + 1 if bekleyen else 0, **alan}
    kaydet(durum)
    return durum


def hazirla(dakika=None):
    if (eski := oku("durum.json")).get("gun") == str(afis.bugun()) and eski["asama"].startswith("paylas"):
        sys.exit("Bugünün afişi zaten paylaşıldı.")
    durum = yeni_durum("afis", denenen=[], urunler=[])
    if not sec_ve_gonder(durum):
        yolla("Bu hafta afişe yetecek ürün yok: gerçekten indirimde olan ürünler üç markayı bulmuyor. Haftaya yeniden bakacağım.")
        return
    dinle(durum, dinleme_sonu(PAYLASIM, dakika))


def fiyatlari_tazele(urunler):
    """Kendi mağazasından okunan markalar paylaşımdan hemen önce yeniden taranıyor. Bayi ürünü son turdaki fiyatıyla
    kalıyor: o kaynakların taraması uzun sürüyor ya da ev tünelinden geçiyor."""
    baslangic, bekleyen = simdi(), {}
    for u in urunler:
        if not u["bayi"] and u["marka"] not in bekleyen:
            try:
                iste(f"{afis.API}/api/dev/ingest/{quote(u['marka'])}", {}, YONETIM)
                bekleyen[u["marka"]] = u["id"]
            except BotHatasi as e:
                print("yeniden okunamadı:", u["marka"], e)
    son = time.time() + 600
    while bekleyen and time.time() < son:
        time.sleep(15)
        for marka, no in list(bekleyen.items()):
            try:
                okundu = dt.datetime.fromisoformat(re.sub(r"\.\d+", "", iste(f"{afis.API}/api/products/{no}")["scrapedAt"]))
            except BotHatasi:
                continue
            if okundu >= baslangic.replace(microsecond=0):
                del bekleyen[marka]
    print("yeniden okunmayan markalar:", list(bekleyen) or "yok")
    time.sleep(20)  # ürün listesinin önbelleği taramadan bir iki saniye sonra düşüyor


# --- Instagram ---------------------------------------------------------------------------------
def instagram(kayit, yontem, yol, **alan):
    baslik = {"Authorization": f"Bearer {kayit['anahtar']}"}
    if yontem == "GET":
        return iste(f"{GRAPH}/{SURUM}/{yol}?{urlencode(alan)}", None, baslik)
    return iste(f"{GRAPH}/{SURUM}/{yol}", alan, baslik, sure=120)


def anlik(e):
    """Meta'nın o anki sorunu, istek sınırı ya da dosyayı o an alamaması (9004: bizim taraf yayınla yeniden açılıyor olabilir); beklemek yetiyor."""
    return isinstance(e, (Ulasilamadi, Hazirlanamadi)) or isinstance(e, Reddedildi) and (e.kod >= 500 or e.hata in (-2, 1, 2, 4, 17, 9004))


def izni_dene(kayit):
    """Bu uç ancak paylaşma izni olan anahtara cevap veriyor."""
    instagram(kayit, "GET", f"{kayit['hesap']}/content_publishing_limit", fields="quota_usage")


def anahtari_dene():
    """Anahtarın süresi dolmuyor ama izni Instagram'dan ya da Meta'dan kaldırılabilir; sabah denenince elle paylaşmaya vakit kalıyor.
    (kayıt, kendisinin neden paylaşamadığı) döner."""
    kayit = oku("instagram.json")
    if not kayit:
        return None, ""
    try:
        izni_dene(kayit)
    except BotHatasi as e:
        print("Instagram anahtarı denenemedi:", e)
        if not anlik(e):
            return None, "Instagram anahtarı artık geçmiyor, yenisi eklenene kadar kendim paylaşamıyorum"
    return kayit, ""


def kapsayici(kayit, **alan):
    """Instagram'ın görseli ya da videoyu çekip hazırlaması; paylaşım değil, tekrarı zararsız."""
    for deneme in (1, 2, 3):
        try:
            kap = instagram(kayit, "POST", f"{kayit['hesap']}/media", **alan)["id"]
            for _ in range(40):  # video birkaç dakika sürüyor
                d = instagram(kayit, "GET", kap, fields="status_code,status")
                if d["status_code"] == "FINISHED":
                    return kap
                if d["status_code"] in ("ERROR", "EXPIRED"):
                    raise Hazirlanamadi(f"Instagram dosyayı hazırlayamadı: {d.get('status', d['status_code'])}")
                time.sleep(15)
            raise BotHatasi("Instagram dosyayı on dakikada hazırlamadı")
        except (Ulasilamadi, Reddedildi, Hazirlanamadi) as e:
            if deneme == 3 or not anlik(e):
                raise
            print("hazırlanamadı, yeniden denenecek:", e)
            time.sleep(30)


def yayinla(kayit, kap):
    """Tek deneme: cevap gelmezse gönderi çıkmış olabilir, körlemesine tekrarlamak iki kez paylaşmak olur."""
    try:
        return instagram(kayit, "POST", f"{kayit['hesap']}/media_publish", creation_id=kap)["id"]
    except Reddedildi as e:
        if e.kod < 500:
            raise
    except Ulasilamadi:
        pass
    for _ in range(6):
        time.sleep(20)
        try:
            if instagram(kayit, "GET", kap, fields="status_code")["status_code"] == "PUBLISHED":
                return instagram(kayit, "GET", f"{kayit['hesap']}/media", fields="id", limit=1)["data"][0]["id"]
        except BotHatasi as e:
            print("durum okunamadı:", e)
    raise BotHatasi("Instagram paylaşım isteğine cevap vermedi. Gönderi çıkmış olabilir, hesaba bak; ben yeniden denemeyeceğim")


def baglanti(kayit, medya):
    try:
        return instagram(kayit, "GET", medya, fields="permalink")["permalink"]
    except (BotHatasi, KeyError):
        return "gönderi yayında, bağlantısı okunamadı"


def gecmise_ekle(durum):
    gecmis = oku("gecmis.json")
    gecmis.update({str(u["id"]): {"gun": durum["gun"], "fiyat": u["fiyat"], "marka": u["marka"], "tur": u["tur"]} for u in durum["urunler"]})
    yaz("gecmis.json", gecmis)


def paylas():
    durum = oku("durum.json")
    if durum.get("gun") != str(afis.bugun()):
        raise BotHatasi("bugün hazırlanmış afiş yok")
    dinle(durum, time.time())  # dinleme erken kesildiyse bekleyen basışlar
    if durum["asama"] != "hazir":
        print("paylaşılmadı, durum:", durum["asama"])
        return
    kayit = oku("instagram.json")
    if not durum["otomatik"] or not kayit:
        gecmise_ekle(durum)  # elle paylaşıldığı varsayılıyor: ürünler haftaya yinelenmesin
        durum["asama"] = "elle"
        kaydet(durum)
        return

    fiyatlari_tazele(durum["urunler"])
    isaretli = {d["productId"]: d for d in beklerek_oku(afis.isaretliler)}
    cikan = [u["ad"] for u in durum["urunler"] if u["id"] not in isaretli]
    urunler = afis.tek_sayi([isaretli[u["id"]] for u in durum["urunler"] if u["id"] in isaretli])
    if len(urunler) < 3:
        durum["asama"] = "iptal"
        kaydet(durum)
        yolla("Bu hafta paylaşmadım: sabah seçtiğim ürünlerin çoğunun fiyatı yükselmiş (" + ", ".join(cikan) + ").")
        return
    adresler = ciz_ve_yayina_koy(urunler, afis.bugun())
    secilen = {d["productId"] for d in urunler}
    durum["urunler"] = [{**u, "fiyat": isaretli[u["id"]]["currentPrice"]} for u in durum["urunler"] if u["id"] in secilen]
    durum.update(asama="paylasiliyor", afis=adresler[0])
    kaydet(durum)
    siteye_koy(durum)

    *gonderi, hikaye = adresler
    alt = [f"Haftanın Avı afişi: {len(urunler)} ürün ve bugünkü fiyatları."] + [afis.satir(d) for d in urunler]
    parcalar = [kapsayici(kayit, image_url=a, is_carousel_item=True, alt_text=m) for a, m in zip(gonderi, alt)]
    medya = yayinla(kayit, kapsayici(kayit, media_type="CAROUSEL", children=",".join(parcalar), caption=afis.aciklama(urunler, afis.bugun())))
    durum.update(asama="paylasildi", medya=medya)
    kaydet(durum)
    gecmise_ekle(durum)

    notlar = [f"Fiyatı yükseldiği için çıkardım: {', '.join(cikan)}."] if cikan else []
    try:
        yayinla(kayit, kapsayici(kayit, media_type="STORIES", image_url=hikaye))
    except BotHatasi as e:
        notlar.append(f"Hikâye paylaşılamadı ({e}).")
    yolla("\n".join([f"Instagram'da paylaşıldı: {baglanti(kayit, medya)}", *notlar]))


# --- cuma videosu ------------------------------------------------------------------------------
def video_mesaji(durum):
    kimlik = durum["gun"] + "-video"
    if durum["asama"] == "gecildi":
        return "Videoyu bu hafta paylaşmayacağım.", [("Yine de paylaş", f"geri|{kimlik}")]
    if not durum["otomatik"]:
        neden = durum["uyari"] or "Instagram anahtarı eklenmediği için kendim paylaşamıyorum"
        return f"Bu haftanın videosu. {neden}; kaydedip üstteki metinle paylaşabilirsin.", []
    return ("Bu haftanın videosu, salı günkü ürünler ve bugünkü fiyatları. Saat 20.00'de fiyatları yeniden okuyup Instagram'da paylaşacağım; "
            "değişen olursa videoyu yeniden çizerim."), [("Bu hafta geç", f"gec|{kimlik}")]


def videoyu_ciz(durum, urunler):
    """Video da kapağı da afişle aynı herkese açık dizine gidiyor, onlar gibi bir ay sonra siliniyor."""
    if (yer := bos_yer()) < EN_AZ_YER:
        raise BotHatasi(f"sunucuda {yer:.1f} GB boş yer var, önce temizlik gerekiyor".replace(".", ",", 1))
    gun = dt.date.fromisoformat(durum["gun"])
    klasor = f"{gun}-{secrets.token_hex(4)}"
    (YAYIN / klasor).mkdir()
    basla = time.time()
    video.uret(urunler, gun, YAYIN / klasor)
    print(f"video çizildi: {len(urunler)} ürün, {(YAYIN / klasor / 'video.mp4').stat().st_size / 1e6:.1f} MB, {time.time() - basla:.0f} sn")
    durum.update(urunler=urunler, metin=video.metin(urunler, gun), video=f"{YAYIN_ADRESI}/{klasor}/video.mp4", kapak=f"{YAYIN_ADRESI}/{klasor}/video-kapak.jpg")


def video_hazirla(dakika=None):
    if (eski := oku("video.json")).get("gun") == str(afis.bugun()) and eski["asama"].startswith("paylas"):
        sys.exit("Bugünün videosu zaten paylaşıldı.")
    durum = yeni_durum("video")
    liste_gunu, urunler, cikan = beklerek_oku(video.haftanin_urunleri)
    if (afis.bugun() - liste_gunu).days > 6:
        yolla("Bu hafta video yok: salı günü yeni afiş çıkmadı.")
        return
    if len(urunler) < 3:
        yolla(f"Bu hafta video yok: salı günkü ürünlerin çoğunun fiyatı yükselmiş ({', '.join(cikan)}).")
        return
    videoyu_ciz(durum, urunler)
    telegram("sendVideo", sure=180, chat_id=SOHBET, video=durum["video"], width=1080, height=1920, supports_streaming=True)
    yolla(durum["metin"])
    durum["asama"] = "hazir"
    durum["kontrol"] = yolla(*kontrol_mesaji(durum))
    kaydet(durum)
    dinle(durum, dinleme_sonu(VIDEO_PAYLASIM, dakika))


def video_paylas():
    durum = oku("video.json")
    if durum.get("gun") != str(afis.bugun()):
        raise BotHatasi("bugün hazırlanmış video yok")
    dinle(durum, time.time())  # dinleme erken kesildiyse bekleyen basışlar
    if durum["asama"] != "hazir":
        print("video paylaşılmadı, durum:", durum["asama"])
        return
    kayit = oku("instagram.json")
    if not durum["otomatik"] or not kayit:
        durum["asama"] = "elle"
        kaydet(durum)
        return

    fiyatlari_tazele(durum["urunler"])
    _, urunler, cikan = beklerek_oku(video.haftanin_urunleri)
    if len(urunler) < 3:
        durum["asama"] = "iptal"
        kaydet(durum)
        yolla(f"Videoyu paylaşmadım: ürünlerin çoğunun fiyatı yükselmiş ({', '.join(cikan)}).")
        return
    notlar = []
    if urunler != durum["urunler"]:
        cikan = [u["ad"] for u in durum["urunler"] if u["id"] not in {y["id"] for y in urunler}]
        videoyu_ciz(durum, urunler)
        notlar = ["Fiyatlar değiştiği için videoyu yeniden çizdim." + (f" Çıkardığım ürün: {', '.join(cikan)}." if cikan else "")]
    durum["asama"] = "paylasiliyor"
    kaydet(durum)
    medya = yayinla(kayit, kapsayici(kayit, media_type="REELS", video_url=durum["video"], cover_url=durum["kapak"], caption=durum["metin"], share_to_feed=True))
    durum.update(asama="paylasildi", medya=medya)
    kaydet(durum)
    yolla("\n".join([f"Video Instagram'da paylaşıldı: {baglanti(kayit, medya)}", *notlar]))


def anahtar():
    """Yöneticinin kendi terminalinde çalışır; anahtar ekrana ve kayda yazılmıyor."""
    if hasattr(signal, "alarm"):
        signal.alarm(900)  # pencere yarıda kapatılırsa konteyner sonsuza dek beklemesin
    kayit = {"anahtar": getpass.getpass("Instagram anahtarını yapıştırıp Enter'a bas (yazarken görünmez): ").strip()}
    try:
        # /me burada Instagram hesabı değil, Meta'nın sistem kullanıcısı.
        hesaplar = instagram(kayit, "GET", "me/assigned_instagram_accounts", fields="id,username")["data"]
        for h in hesaplar:
            kayit.update(hesap=h["id"], ad=h["username"])
            izni_dene(kayit)
            if input(f"Hesap: @{h['username']}, paylaşma izni var. Bu hesap mı? (e/h): ").strip().lower() == "e":
                break
        else:
            sys.exit("Kaydedilmedi." if hesaplar else "Kaydedilmedi: bu anahtar hiçbir Instagram hesabını açmıyor.")
    except BotHatasi as e:
        sys.exit(f"Instagram bu anahtarı kabul etmedi, bir şey kaydedilmedi: {e}")
    # Süresi okunmuyor: Meta debug_token'da bu anahtarı kabul etmiyor (400/100). Süresiz olduğu giriş ayarında yazıyor, her salı deneniyor.
    kayit["alindi"] = simdi().isoformat()
    yaz("instagram.json", kayit)
    print("Kaydedildi. Bir sonraki salı ilk paylaşımı bot yapacak.")
    yolla(f"Instagram bağlandı: @{kayit['ad']}. Salı günü afişi 10.00'da buraya yollayıp 12.00'de paylaşacağım. Anahtar geçmez olursa o sabah yazarım.")


def main():
    komut, *ek = sys.argv[1:] or [""]
    if komut not in ("hazirla", "paylas", "video", "video-paylas", "anahtar"):
        sys.exit(__doc__)
    print(f"--- {simdi():%Y-%m-%d %H:%M} UTC, {komut}", flush=True)
    try:
        if komut in ("hazirla", "video"):
            (hazirla if komut == "hazirla" else video_hazirla)(int(ek[0]) if ek else None)
        else:
            {"paylas": paylas, "video-paylas": video_paylas, "anahtar": anahtar}[komut]()
    except Exception as e:
        traceback.print_exc()
        tur = "video" if komut.startswith("video") else "afis"
        if komut in ("hazirla", "video"):  # aşağıdaki söz tutulsun: paylaşım saatinde eskisiyle paylaşmaya kalkmasın
            kaydet({"sira": 0, **oku(DURUM[tur]), "tur": tur, "gun": str(afis.bugun()), "asama": "hata"})
        ozet = str(e) if isinstance(e, (BotHatasi, afis.AfisHatasi)) else type(e).__name__
        yolla(f"Bu haftanın videosunda sorun çıktı ({komut}): {ozet}." if tur == "video" else f"Afiş botu durdu ({komut}): {ozet}. Bu hafta kendiliğinden paylaşım yok.")
        sys.exit(1)


if __name__ == "__main__":
    main()
