"""Botun akışı sahte arka uç, Telegram ve Instagram'la. Ağa çıkmaz; imaj derlenirken de koşuyor (Dockerfile).

    python -m unittest        (afis/ klasöründen)
"""
import contextlib, datetime as dt, io, json, os, re, shutil, subprocess, sys, tempfile, threading, unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from unittest import mock

from PIL import Image

GECICI = tempfile.TemporaryDirectory()
VERI, YAYIN = Path(GECICI.name, "veri"), Path(GECICI.name, "gorsel")
ANAHTAR, BOT = "EAA" + "GIZLIANAHTAR" * 5, "123:GIZLI-BOT-ANAHTARI"


def resim(renk="white"):
    im = Image.new("RGB", (300, 400), renk)
    im.paste("navy", (60, 80, 240, 400))
    b = io.BytesIO()
    im.save(b, "PNG")
    return b.getvalue()


class Sahte(BaseHTTPRequestHandler):
    """Bütün karşı taraflar tek sunucuda; istekler `istekler` listesinde birikiyor."""

    def log_message(self, *_):
        pass

    def yanit(self, veri, kod=200, tur="application/json"):
        govde = veri if isinstance(veri, bytes) else json.dumps(veri).encode()
        self.send_response(kod)
        self.send_header("Content-Type", tur)
        self.send_header("Content-Length", str(len(govde)))
        self.end_headers()
        self.wfile.write(govde)

    def do_GET(self):
        self.karsila(None)

    def do_POST(self):
        self.karsila(json.loads(self.rfile.read(int(self.headers.get("Content-Length") or 0)) or b"null"))

    def karsila(self, govde):
        d, yol = self.server.dunya, self.path
        d.istekler.append((self.command, yol, govde, dict(self.headers)))
        if yol.startswith("/bot"):
            return self.telegram(d, yol.rsplit("/", 1)[1], govde)
        if yol.startswith("/v27.0/"):
            return self.instagram(d, yol, govde)
        if yol.startswith("/api/deals"):
            return self.yanit({"items": [u for u in d.urunler if u["productId"] not in d.zamlanan]})
        if yol.startswith("/api/haftanin-avi"):
            return self.yanit({"gun": str(afis.bugun() - dt.timedelta(days=d.liste_yasi)), "urunler": [
                {"urun": {**u, "isGoodTimeToBuy": u["productId"] not in d.zamlanan, "currentPrice": d.fiyat.get(u["productId"], u["currentPrice"]),
                          "scrapedAt": dt.datetime.now(dt.timezone.utc).isoformat()},
                 "ad": f"{u['brandName']} Deneme Ürünü", "gorsel": f"{KOK}/g/{u['productId']}.webp", "rafGunu": 60,
                 "raf": [{"basla": 0, "fiyat": 1000.0}, {"basla": .95, "fiyat": u["currentPrice"]}]} for u in d.urunler[:5]]})
        if yol.startswith("/api/dev/ingest/"):
            d.okundu = dt.datetime.now(dt.timezone.utc) + dt.timedelta(seconds=5)
            return self.yanit({}, 202)
        if yol.endswith("/price-history?days=90"):
            u = next(u for u in d.urunler if f"/{u['productId']}/" in yol)
            gun = lambda n: (dt.datetime.now(dt.timezone.utc) - dt.timedelta(days=n)).isoformat()
            return self.yanit({"points": [{"scrapedAt": gun(n), "price": u["currentPrice"] if n < 5 else u["referencePrice"]} for n in range(89, -1, -1)]})
        if yol.endswith("/buyuk-gorsel"):
            return self.yanit(resim(), tur="image/png") if self.headers["X-Admin-Key"] == "yonetim" else self.yanit({}, 401)
        if yol.startswith("/api/products/"):
            return self.yanit({"scrapedAt": d.okundu.isoformat()})
        return self.yanit(resim(), tur="image/png")

    def telegram(self, d, yontem, govde):
        if d.telegram_yok:
            return self.connection.close()
        if yontem == "getUpdates":
            if govde.get("offset", 0) < 0:
                return self.yanit({"ok": True, "result": d.basislar[-1:]})
            return self.yanit({"ok": True, "result": [b for b in d.basislar if b["update_id"] >= govde["offset"]]})
        d.sira += 1
        return self.yanit({"ok": True, "result": [] if yontem == "sendMediaGroup" else {"message_id": d.sira}})

    def instagram(self, d, yol, govde):
        if self.headers["Authorization"] != f"Bearer {d.beklenen_anahtar}":
            return self.yanit({"error": {"message": f"Malformed access token {ANAHTAR}", "code": 190}}, 401)
        if "/17/content_publishing_limit?" in yol or "/16/content_publishing_limit?" in yol:
            return self.yanit(*d.izin)
        if "/me/assigned_instagram_accounts?" in yol:
            return self.yanit({"data": d.hesaplar})
        if yol.endswith("/media") and self.command == "POST":
            if d.red:
                return self.yanit({"error": {"message": "x", "code": 9004, "error_subcode": 2207052, "error_user_msg": "Görsel alınamadı"}}, 400)
            d.sira += 1
            return self.yanit({"id": f"kap{d.sira}"})
        if yol.endswith("/media_publish"):
            d.yayinlanan.append(govde["creation_id"])
            if d.cevapsiz:
                return self.connection.close()
            return self.yanit({"id": f"medya{len(d.yayinlanan)}"})
        if "/kap" in yol and d.hazirlanamayan:
            d.hazirlanamayan -= 1
            return self.yanit({"status_code": "ERROR", "status": "Error: Media upload has failed with error code 2207053"})
        if "/kap" in yol:
            return self.yanit({"status_code": "PUBLISHED" if yol.split("/kap")[1].split("?")[0] in "".join(d.yayinlanan) else "FINISHED"})
        if "/media?" in yol:
            return self.yanit({"data": [{"id": "medya1"}]})
        if "permalink" in yol:
            return self.yanit({"permalink": "https://www.instagram.com/p/deneme/"})
        return self.yanit({"error": {"message": "bilinmeyen adres", "code": 100}}, 400)


def urun(no, marka, tur, yuzde, bayi=None, ad="Deneme Ürünü 500 Gr", boy="500 Gr"):
    return {"productId": no, "productName": f"{marka} {ad}", "brandName": marka, "category": tur, "size": boy, "seller": bayi, "currentPrice": 1000.0 - yuzde * 10,
            "referencePrice": 1000.0, "discountPercent": yuzde, "isGoodTimeToBuy": True, "inStock": True, "isStale": False,
            "imageUrl": f"{os.environ['AFIS_API']}/api/gorsel/{no}.webp", "lowestSince": "2026-09-02T10:00:00.123+00:00"}


SUNUCU = ThreadingHTTPServer(("127.0.0.1", 0), Sahte)
SUNUCU.daemon_threads = True
threading.Thread(target=SUNUCU.serve_forever, daemon=True).start()
KOK = f"http://127.0.0.1:{SUNUCU.server_port}"
os.environ.update(AFIS_API=KOK, AFIS_TELEGRAM=KOK, AFIS_GRAPH=KOK, AFIS_VERI=str(VERI), AFIS_YAYIN=str(YAYIN), TELEGRAM_BOT_TOKEN=BOT,
                  TELEGRAM_YONETICI_SOHBET="42", ADMIN_API_KEY="yonetim")
sys.path.insert(0, str(Path(__file__).resolve().parent))
import afis, bot, video  # noqa: E402  (ortam değişkenlerinden sonra)


def sahte_cizim(urunler, gun, hedef, gecici):
    adlar = ["1-afis"] + [f"{k}-urun-{d['productId']}" for k, d in enumerate(urunler, 2)] + ["hikaye"]
    for ad in adlar:
        Image.new("RGB", (108, 135)).save(hedef / f"{ad}.png")
    return [hedef / f"{ad}.png" for ad in adlar]


class SahteDunya(unittest.TestCase):
    def setUp(self):
        for k in (VERI, YAYIN):
            bot.shutil.rmtree(k, ignore_errors=True)
            k.mkdir(parents=True)
        self.d = SUNUCU.dunya = mock.Mock(
            istekler=[], basislar=[], yayinlanan=[], zamlanan=set(), fiyat={}, liste_yasi=3, hazirlanamayan=0, sira=100, red=False, cevapsiz=False, telegram_yok=False, beklenen_anahtar=ANAHTAR,
            okundu=dt.datetime(2026, 1, 1, tzinfo=dt.timezone.utc), izin=({"data": [{"quota_usage": 0}]}, 200), hesaplar=[{"id": "17", "username": "deneme.hesap"}],
            urunler=[urun(1, "Alfa", "kreatin", 50), urun(2, "Beta", "vitamin", 40), urun(3, "Gama", "protein-tozu", 30), urun(4, "Delta", "amino-asitler", 20, "protein7.com"),
                     urun(5, "Epsilon", "pre-workout", 15), urun(6, "Zeta", "kilo-hacim", 14), urun(7, "Eta", "kreatin", 12), urun(8, "Teta", "protein-tozu", 11)])
        self.anahtar_yaz()
        self.cikti = io.StringIO()
        for y in (mock.patch.object(bot.time, "sleep"), mock.patch.object(afis, "hepsini_ciz", sahte_cizim), mock.patch.object(bot, "bos_yer", lambda: 20.0),
                  contextlib.redirect_stdout(self.cikti), contextlib.redirect_stderr(self.cikti)):
            y.__enter__()
            self.addCleanup(y.__exit__, None, None, None)

    def tearDown(self):
        """Hiçbir akış anahtarları günlüğe ya da mesaja yazmamalı."""
        yazilan = self.cikti.getvalue() + json.dumps([i[2] for i in self.d.istekler])
        for sir in (ANAHTAR, BOT.split(":")[1]):
            self.assertNotIn(sir, yazilan)

    def anahtar_yaz(self):
        bot.yaz("instagram.json", {"anahtar": ANAHTAR, "hesap": "17", "ad": "deneme.hesap"})

    def bas(self, veri, kim=42, ek=""):
        self.d.basislar.append({"update_id": 900 + len(self.d.basislar), "callback_query": {"id": "c", "from": {"id": kim}, "data": f"{veri}|{afis.bugun()}{ek}"}})

    def mesajlar(self):
        return [i[2]["text"] for i in self.d.istekler if i[1].endswith(("/sendMessage", "/editMessageText"))]

    def kaplar(self):
        return [i[2] for i in self.d.istekler if i[0] == "POST" and i[1].endswith("/17/media")]

    def durum(self):
        return bot.oku("durum.json")


class BotTesti(SahteDunya):
    def siteyi_dogrula(self, beklenen):
        """Sayfanın listesi son çizimden ve bütün görseller herkese açık dizinde."""
        h = json.loads(bot.HAFTA.read_text(encoding="utf-8"))
        self.assertEqual((str(afis.bugun()), beklenen), (h["gun"], [u["id"] for u in h["urunler"]]))
        for adres in [h["afis"]] + [u["gorsel"] for u in h["urunler"]]:
            yol = YAYIN / adres.removeprefix(bot.YAYIN_ADRESI + "/")
            self.assertTrue(yol.exists(), adres)
        with Image.open(yol) as im:
            self.assertEqual((180, 320), im.size)  # 300x400'lük görselin kenar boşluğu kırpılmış
        return h

    def test_hazirlar_paylasir_ikinci_kez_paylasmaz(self):
        bot.hazirla(0)
        album = next(i[2]["media"] for i in self.d.istekler if i[1].endswith("/sendMediaGroup"))
        self.assertEqual(7, len(album))
        self.assertRegex(album[0]["media"], r"^https://api\.proteinavcisi\.com\.tr/api/gorsel/afis/\d{4}-\d\d-\d\d-[0-9a-f]{8}/1-afis\.jpg$")
        self.assertIn("12.00'de", self.mesajlar()[-1])
        self.assertEqual(self.durum()["asama"], "hazir")

        self.assertFalse(bot.HAFTA.exists())  # site, gönderiden önce yeni listeye geçmiyor
        bot.paylas()
        kaplar = self.kaplar()
        self.assertEqual(kaplar[0]["image_url"], self.siteyi_dogrula([1, 2, 3, 4, 5])["afis"])  # sabahki değil, paylaşılan çizim
        self.assertEqual([True] * 6, [k.get("is_carousel_item") for k in kaplar[:6]])
        self.assertTrue(kaplar[0]["image_url"].endswith("/1-afis.jpg"))
        self.assertEqual("CAROUSEL", kaplar[6]["media_type"])
        self.assertEqual(6, len(kaplar[6]["children"].split(",")))
        self.assertIn("Beşi de son 60 günün", kaplar[6]["caption"])
        self.assertEqual("STORIES", kaplar[7]["media_type"])
        self.assertEqual(2, len(self.d.yayinlanan))
        self.assertIn("https://www.instagram.com/p/deneme/", self.mesajlar()[-1])
        self.assertEqual({"gun": str(afis.bugun()), "fiyat": 500.0, "marka": "Alfa", "tur": "kreatin"}, bot.oku("gecmis.json")["1"])
        # Bayi ürünü yeniden okutulmuyor, markaların kendi siteleri okutuluyor.
        self.assertEqual(["Alfa", "Beta", "Epsilon", "Gama"], sorted(i[1].rsplit("/", 1)[1] for i in self.d.istekler if "/ingest/" in i[1]))

        bot.paylas()
        self.assertEqual(2, len(self.d.yayinlanan))
        with self.assertRaises(SystemExit):
            bot.hazirla(0)
        self.assertEqual("paylasildi", self.durum()["asama"])

    def test_gec_dugmesi_ve_geri_alma(self):
        bot.hazirla(0)
        self.bas("gec")
        bot.paylas()
        self.assertEqual("gecildi", self.durum()["asama"])
        self.assertEqual([], self.kaplar())
        self.bas("geri")
        bot.paylas()
        self.assertEqual("paylasildi", self.durum()["asama"])

    def test_baskasinin_basisi_sayilmaz(self):
        bot.hazirla(0)
        self.bas("gec", kim=7)
        bot.paylas()
        self.assertEqual("paylasildi", self.durum()["asama"])

    def test_baska_urunlerle_cizer(self):
        self.d.urunler += [urun(9 + k, f"Marka{k}", t, 10) for k, t in enumerate(("kreatin", "vitamin", "amino-asitler"))]
        bot.hazirla(0)
        ilk = {u["id"] for u in self.durum()["urunler"]}
        self.bas("yeniden")
        bot.dinle(self.durum() | {}, 0)
        ikinci = {u["id"] for u in self.durum()["urunler"]}
        self.assertTrue(ikinci and not ilk & ikinci, (ilk, ikinci))
        bot.paylas()
        self.assertEqual(ikinci, {int(i) for i in bot.oku("gecmis.json")})

    def test_yeniden_cizim_bozulursa_begenilmeyen_afis_paylasilmaz(self):
        gercek, sayac = bot.ciz_ve_yayina_koy, []

        def ikincide_boz(*a):
            sayac.append(1)
            if len(sayac) > 1:
                raise afis.AfisHatasi("çizilemedi")
            self.bas("yeniden")
            return gercek(*a)

        with mock.patch.object(sys, "argv", ["bot.py", "hazirla", "0"]), mock.patch.object(bot, "ciz_ve_yayina_koy", ikincide_boz), self.assertRaises(SystemExit):
            bot.main()
        self.assertEqual("Afiş botu durdu (hazirla): çizilemedi. Bu hafta kendiliğinden paylaşım yok.", self.mesajlar()[-1])
        bot.paylas()
        self.assertEqual([], self.kaplar())

    def test_arka_uc_yeniden_acilirken_bekler(self):
        gercek, sayac = afis.isaretliler, []
        with mock.patch.object(afis, "isaretliler", side_effect=lambda: sayac.append(1) or (gercek() if len(sayac) > 2 else (_ for _ in ()).throw(ConnectionRefusedError()))):
            bot.hazirla(0)
        self.assertEqual("hazir", self.durum()["asama"])

    def test_zamlanan_urun_cikar(self):
        bot.hazirla(0)
        self.d.zamlanan = {2}
        bot.paylas()
        self.assertEqual(4, len(self.kaplar()[-2]["children"].split(",")))  # afiş + üç ürün: çift sayı kutu boş bırakır
        self.siteyi_dogrula([1, 3, 4])
        self.assertIn("Üçü de son 60 günün", self.kaplar()[-2]["caption"])
        self.assertIn("çıkardım: Beta Deneme Ürünü.", self.mesajlar()[-1])

    def test_cogu_zamlanirsa_paylasmaz(self):
        bot.hazirla(0)
        self.d.zamlanan = {1, 2, 3}
        bot.paylas()
        self.assertEqual([], self.kaplar())
        self.assertFalse(bot.HAFTA.exists())
        self.assertIn("Bu hafta paylaşmadım", self.mesajlar()[-1])

    def test_cevapsiz_kalan_paylasim_yinelenmez(self):
        bot.hazirla(0)
        self.d.cevapsiz = True
        bot.paylas()
        self.assertEqual(2, len(self.d.yayinlanan))  # gönderi ve hikâye, birer kez
        self.assertEqual("paylasildi", self.durum()["asama"])

    def test_telegram_cevap_vermezse_anahtar_gunluge_dusmez(self):
        self.d.telegram_yok = True  # bot anahtarı adresin içinde; tearDown günlükte arıyor
        with mock.patch.object(sys, "argv", ["bot.py", "hazirla", "0"]), self.assertRaises(bot.Ulasilamadi):
            bot.main()
        self.assertIn("Ulasilamadi", self.cikti.getvalue())

    def test_instagram_reddederse_haber_verir(self):
        bot.hazirla(0)
        self.d.red = True
        with mock.patch.object(sys, "argv", ["bot.py", "paylas"]), self.assertRaises(SystemExit):
            bot.main()
        self.assertEqual([], self.d.yayinlanan)
        self.assertIn("Görsel alınamadı", self.mesajlar()[-1])

    def test_anahtar_yokken_elle_paylasim(self):
        (VERI / "instagram.json").unlink()
        bot.hazirla(0)
        self.assertIn("kendim paylaşamıyorum", self.mesajlar()[-1])
        album = next(i[2]["media"] for i in self.d.istekler if i[1].endswith("/sendMediaGroup"))
        self.assertEqual((6, False), (len(album), any("hikaye" in m["media"] for m in album)))
        ilk = self.siteyi_dogrula([1, 2, 3, 4, 5])
        self.assertEqual({"id": 1, "ad": "Alfa Deneme Ürünü", "fiyat": 500.0}, {k: ilk["urunler"][0][k] for k in ("id", "ad", "fiyat")})
        self.d.urunler += [urun(9 + k, f"Marka{k}", t, 10) for k, t in enumerate(("kreatin", "vitamin", "amino-asitler"))]
        self.bas("yeniden")
        bot.dinle(self.durum(), 0)
        self.siteyi_dogrula([u["id"] for u in self.durum()["urunler"]])
        self.assertNotIn(1, [u["id"] for u in self.durum()["urunler"]])
        self.anahtar_yaz()  # sabah mesajından sonra eklenen anahtar o gün paylaştırmıyor: elle paylaşılmış olabilir
        bot.paylas()
        self.assertEqual([], self.kaplar())
        self.assertEqual(5, len(bot.oku("gecmis.json")))

    def test_bir_aydan_eski_afis_silinir_sitedeki_kalir(self):
        gun = afis.bugun()
        eski, sitede, yeni = (f"{gun - dt.timedelta(days=n)}-{ek * 8}" for n, ek in ((40, "a"), (35, "b"), (7, "c")))
        for k in (eski, sitede, yeni):
            (YAYIN / k).mkdir()
        bot.HAFTA.write_text(json.dumps({"afis": f"{bot.YAYIN_ADRESI}/{sitede}/1-afis.jpg"}), encoding="utf-8")
        bot.eskileri_sil(gun)
        self.assertEqual(sorted([sitede, yeni]), sorted(k.name for k in YAYIN.iterdir() if k.is_dir()))

    def test_gecmeyen_anahtar_sabah_soylenir(self):
        for bozan in ({"beklenen_anahtar": "BASKA"}, {"izin": ({"error": {"message": "izin yok", "code": 10}}, 403)}):
            with mock.patch.multiple(self.d, **bozan):
                bot.hazirla(0)
                self.assertIn("anahtarı artık geçmiyor", self.mesajlar()[-1])
                self.assertFalse(self.durum()["otomatik"])
                bot.paylas()
            self.assertEqual([], self.kaplar())

    def test_metanin_anlik_sorunu_anahtari_bozuk_saydirmaz(self):
        for izin in (({"error": {"message": "x", "code": 2}}, 400), ({}, 503)):
            self.d.izin = izin
            bot.hazirla(0)
            self.assertIn("12.00'de", self.mesajlar()[-1])
            self.assertTrue(self.durum()["otomatik"])

    def test_yeterli_urun_yoksa_soyler(self):
        self.d.zamlanan = set(range(3, 9))
        bot.hazirla(0)
        self.assertIn("yetecek ürün yok", self.mesajlar()[-1])
        bot.paylas()
        self.assertEqual([], self.kaplar())

    def anahtar_komutu(self, *cevaplar):
        with mock.patch.object(bot.getpass, "getpass", return_value=f" {ANAHTAR} "), mock.patch("builtins.input", side_effect=cevaplar):
            bot.anahtar()

    def test_kabul_edilmeyen_anahtar_kaydedilmez(self):
        (VERI / "instagram.json").unlink()
        for cevaplar, ayar, beklenen in ((["h"], {"red": False}, "Kaydedilmedi."), ([], {"hesaplar": []}, "hiçbir Instagram hesabını"),
                                         ([], {"izin": ({"error": {"message": "izin yok", "code": 10}}, 403)}, "izin yok"), ([], {"beklenen_anahtar": "BASKA"}, "Malformed")):
            with mock.patch.multiple(self.d, **ayar), self.assertRaises(SystemExit) as cikis:
                self.anahtar_komutu(*cevaplar)
            self.assertIn(beklenen, str(cikis.exception))
            self.assertNotIn(ANAHTAR, str(cikis.exception))
            self.assertFalse((VERI / "instagram.json").exists())

    def test_anahtar_dogru_hesapla_kaydedilir(self):
        self.d.hesaplar.insert(0, {"id": "16", "username": "kisisel.hesap"})
        self.anahtar_komutu("h", "e")
        kayit = bot.oku("instagram.json")
        self.assertEqual(("17", "deneme.hesap", ANAHTAR), (kayit["hesap"], kayit["ad"], kayit["anahtar"]))
        self.assertIn("Instagram bağlandı: @deneme.hesap.", self.mesajlar()[-1])
        self.assertNotIn(ANAHTAR, "".join(self.mesajlar()))
        if os.name == "posix":
            self.assertEqual(0o600, (VERI / "instagram.json").stat().st_mode & 0o777)


class VideoTesti(SahteDunya):
    """Cuma akışı. Çizim sahte; gerçeği CizimTesti'nde."""

    def setUp(self):
        super().setUp()
        self.cizilen = []
        y = mock.patch.object(video, "uret", self.sahte_uret)
        y.start()
        self.addCleanup(y.stop)

    def sahte_uret(self, urunler, gun, hedef):
        self.cizilen.append([(u["id"], u["yeni"]) for u in urunler])
        for ad in ("video.mp4", "video-kapak.jpg"):
            (hedef / ad).write_bytes(b"x")

    def durum(self):
        return bot.oku("video.json")

    def gonderilen(self):
        return [i[2]["video"] for i in self.d.istekler if i[1].endswith("/sendVideo")]

    def test_hazirlar_paylasir_ikinci_kez_paylasmaz(self):
        bot.video_hazirla(0)
        self.assertEqual([[(1, 500.0), (2, 600.0), (3, 700.0), (4, 800.0), (5, 850.0)]], self.cizilen)
        self.assertRegex(self.gonderilen()[0], r"^https://api\.proteinavcisi\.com\.tr/api/gorsel/afis/\d{4}-\d\d-\d\d-[0-9a-f]{8}/video\.mp4$")
        self.assertIn("Alfa Deneme Ürünü 500 g: 500 TL (%50)", self.mesajlar()[-2])
        self.assertIn("20.00'de", self.mesajlar()[-1])
        self.assertEqual([], self.kaplar())

        bot.video_paylas()
        self.assertEqual(1, len(self.cizilen))  # fiyat aynı: önizlenen video paylaşılıyor
        self.assertEqual([{"media_type": "REELS", "video_url": self.gonderilen()[0], "cover_url": self.gonderilen()[0].replace("video.mp4", "video-kapak.jpg"),
                           "caption": self.mesajlar()[-3], "share_to_feed": True}], self.kaplar())
        self.assertEqual("Video Instagram'da paylaşıldı: https://www.instagram.com/p/deneme/", self.mesajlar()[-1])
        self.assertEqual(["Alfa", "Beta", "Epsilon", "Gama"], sorted(i[1].rsplit("/", 1)[1] for i in self.d.istekler if "/ingest/" in i[1]))

        bot.video_paylas()
        with self.assertRaises(SystemExit):
            bot.video_hazirla(0)
        self.assertEqual((1, "paylasildi"), (len(self.d.yayinlanan), self.durum()["asama"]))
        self.assertEqual({}, bot.oku("durum.json"))  # salının kaydına dokunmuyor

    def test_gec_dugmesi_yalniz_videonunkiyle_calisir(self):
        bot.video_hazirla(0)
        self.bas("gec")  # aynı günün afiş düğmesi
        bot.dinle(self.durum(), 0)
        self.assertEqual("hazir", self.durum()["asama"])
        self.bas("gec", ek="-video")
        bot.video_paylas()
        self.assertEqual(("gecildi", []), (self.durum()["asama"], self.kaplar()))
        self.assertIn("paylaşmayacağım", self.mesajlar()[-1])
        self.bas("geri", ek="-video")
        bot.video_paylas()
        self.assertEqual("paylasildi", self.durum()["asama"])

    def test_fiyat_degisirse_yeniden_cizer(self):
        bot.video_hazirla(0)
        self.d.zamlanan, self.d.fiyat = {2}, {3: 650.0}
        bot.video_paylas()
        self.assertEqual([(1, 500.0), (3, 650.0), (4, 800.0), (5, 850.0)], self.cizilen[-1])
        self.assertNotEqual(self.gonderilen()[0], self.kaplar()[0]["video_url"])
        self.assertIn("650 TL (%", self.kaplar()[0]["caption"])
        self.assertNotIn("Beta", self.kaplar()[0]["caption"])
        self.assertIn("Çıkardığım ürün: Deneme Ürünü.", self.mesajlar()[-1])

    def test_urun_kalmayinca_video_yok(self):
        bot.video_hazirla(0)
        self.d.zamlanan = {1, 2, 3}
        bot.video_paylas()
        self.assertEqual(("iptal", []), (self.durum()["asama"], self.kaplar()))
        self.assertIn("Videoyu paylaşmadım", self.mesajlar()[-1])
        bot.video_hazirla(0)
        self.assertIn("Bu hafta video yok: salı günkü ürünlerin çoğunun", self.mesajlar()[-1])
        bot.video_paylas()
        self.assertEqual((1, []), (len(self.cizilen), self.kaplar()))

    def test_gecen_haftanin_listesinden_video_cikmaz(self):
        self.d.liste_yasi = 10
        bot.video_hazirla(0)
        bot.video_paylas()
        self.assertEqual(([], []), (self.cizilen, self.kaplar()))
        self.assertIn("salı günü yeni afiş çıkmadı", self.mesajlar()[-1])

    def test_yer_azsa_soyler_yetmezse_cizmez(self):
        with mock.patch.object(bot, "bos_yer", lambda: 5.24):
            bot.video_hazirla(0)
        self.assertEqual("Sunucuda 5,2 GB boş yer kaldı, temizlik gerekiyor.", self.mesajlar()[0])
        self.assertEqual(1, len(self.cizilen))
        with mock.patch.object(bot, "bos_yer", lambda: 2.9), mock.patch.object(sys, "argv", ["bot.py", "video", "0"]), self.assertRaises(SystemExit):
            bot.main()
        self.assertEqual("Bu haftanın videosunda sorun çıktı (video): sunucuda 2,9 GB boş yer var, önce temizlik gerekiyor.", self.mesajlar()[-1])
        bot.video_paylas()
        self.assertEqual((1, []), (len(self.cizilen), self.kaplar()))

    def test_instagram_isleyemezse_yeni_kapla_dener(self):
        bot.video_hazirla(0)
        self.d.hazirlanamayan = 2
        bot.video_paylas()
        self.assertEqual((3, 1), (len(self.kaplar()), len(self.d.yayinlanan)))

    def test_instagram_hic_isleyemezse_haber_verir(self):
        bot.video_hazirla(0)
        self.d.hazirlanamayan = 9
        with mock.patch.object(sys, "argv", ["bot.py", "video-paylas"]), self.assertRaises(SystemExit):
            bot.main()
        self.assertEqual((3, 0), (len(self.kaplar()), len(self.d.yayinlanan)))
        self.assertIn("Bu haftanın videosunda sorun çıktı (video-paylas): Instagram dosyayı hazırlayamadı: Error: Media upload has failed", self.mesajlar()[-1])

    def test_onizlemeden_sonra_durursa_aksam_paylasmaz(self):
        with mock.patch.object(bot, "dinle", side_effect=KeyError("x")), mock.patch.object(sys, "argv", ["bot.py", "video", "0"]), self.assertRaises(SystemExit):
            bot.main()
        self.assertEqual("Bu haftanın videosunda sorun çıktı (video): KeyError.", self.mesajlar()[-1])
        bot.video_paylas()
        self.assertEqual([], self.kaplar())

    def test_anahtar_yokken_elle(self):
        (VERI / "instagram.json").unlink()
        bot.video_hazirla(0)
        self.assertIn("kendim paylaşamıyorum", self.mesajlar()[-1])
        self.anahtar_yaz()  # önizlemeden sonra eklenen anahtar o gün paylaştırmıyor: elle paylaşılmış olabilir
        bot.video_paylas()
        self.assertEqual(("elle", []), (self.durum()["asama"], self.kaplar()))

    def test_yalniz_hala_ucuz_urunler(self):
        self.d.urunler[0]["inStock"], self.d.urunler[1]["isStale"] = False, True
        _, ucuz, cikan = video.haftanin_urunleri()
        self.assertEqual(([3, 4, 5], ["Alfa Deneme Ürünü", "Beta Deneme Ürünü"]), ([u["id"] for u in ucuz], cikan))
        u = ucuz[0]
        self.assertEqual((60, 1000.0, 700.0, afis.gun_ay(afis.bugun())), (len(u["fiyatlar"]), u["fiyatlar"][56], u["fiyatlar"][57], u["gunler"][-1]))


class SecimTesti(unittest.TestCase):
    def sec(self, urunler, gecmis=None):
        with mock.patch.object(afis, "cek", return_value=resim()):
            return [d["productId"] for d in afis.sec(urunler, 5, gecmis or {}, dt.date(2026, 12, 29))]

    def test_buyuk_kutu_aranan_turden_ve_buyuk_boy(self):
        self.assertEqual(3, self.sec([urun(1, "A", "vitamin", 50), urun(2, "B", "kreatin", 40, boy="150 Gr"), urun(3, "C", "kreatin", 20)])[0])

    def test_ayni_markanin_ayni_turu_uc_hafta_gelmez(self):
        gecmis = {"77": {"gun": "2026-12-15", "fiyat": 1, "marka": "A", "tur": "kreatin"}}
        hepsi = [urun(1, "A", "kreatin", 50), urun(2, "A", "vitamin", 40), urun(3, "B", "kreatin", 30), urun(4, "C", "amino-asitler", 20)]
        self.assertEqual([3, 2, 4], self.sec(hepsi, gecmis))

    def test_gecen_haftadan_en_cok_iki_marka_ve_en_buyuk_dususler(self):
        gecmis = {str(90 + k): {"gun": "2026-12-22", "fiyat": 1, "marka": m, "tur": "yulaf"} for k, m in enumerate("ABC")}
        hepsi = [urun(1, "A", "vitamin", 50), urun(2, "B", "kreatin", 40), urun(3, "C", "amino-asitler", 30),
                 urun(4, "D", "pre-workout", 20), urun(5, "E", "kilo-hacim", 15), urun(6, "F", "yulaf", 10)]
        self.assertEqual([2, 1, 4, 5, 6], self.sec(hepsi, gecmis))

    def test_bir_bayiden_en_cok_iki_urun(self):
        turler = ("kreatin", "vitamin", "amino-asitler", "protein-tozu", "kilo-hacim", "pre-workout", "yulaf")
        hepsi = [urun(k, f"M{k}", t, 50 - k, "protein7.com" if k < 4 else None) for k, t in enumerate(turler)]
        self.assertEqual([0, 1, 4, 5, 6], self.sec(hepsi))
        self.assertEqual([0, 1, 2, 3, 4], self.sec(hepsi[:5]))  # afiş dolmuyorsa sınır kalkıyor


class MetinTesti(unittest.TestCase):
    def test_kisa_ad(self):
        for marka, bayi, ad, beklenen in (
                ("HIQ", None, "HIQ ALPHA MAN 30 CAPS.", "Alpha Man"), ("HIQ", None, "HIQ Zma + 60 Kapsül", "ZMA"), ("HIQ", None, "HIQ High Pro+ 2 Kg", "High Pro+"),
                ("HIQ", None, "HIQ Pure İsolate 510g", "Pure Isolate"), ("HIQ", None, "HIQ Bcaa Nrg 390g", "BCAA NRG"),
                ("HIQ", None, "HIQ Creatine %100 Monohydrate 1000g Unflavored - Limited Edition", "Creatine %100 Monohydrate Aromasız"),
                ("HIQ", None, "HIQ Omega 3 Pure 30 Softjel", "Omega 3 Pure"), ("Grizzone", None, "NEURO-MAG MAGNEZYUM", "Neuro-Mag Magnezyum"),
                ("Muscle Pump", None, "Muscle Pump ZMA+ARGİNİNE 90 Kapsül", "ZMA+Arginine"), ("Grizzone", None, "SİNDİRİM ENZİMLERİ", "Sindirim Enzimleri"),
                ("Nutrend", "protein7.com", "Nutrend BCAA Powder 4:1:1 Powder 500gr BCAA Nutrend Yenilenen Fiyatlar", "BCAA Powder 4:1:1")):
            self.assertEqual(beklenen, afis.kisa_ad({"productId": 0, "productName": ad, "brandName": marka, "seller": bayi}, {}))

    def test_afise_girmeyenler(self):
        for ad in ("HIQ High Pro Protein Bar 12*55g", "Prime L-Arginine 24 Adet x 8 gram", "Bar 50gr 24 Adet", "Olimp Tribusteron 90", "HIQ Gh-Up 60 Kapsül",
                   "Thermo Burner", "L-Carnitine 1000", "Mega Pack"):
            self.assertTrue(afis.AD_DISI.search(afis.sade(ad)), ad)
        for ad in ("Creatine Monohydrate", "ISO 100 Hydrolyzed", "BCAA 2:1:1 Powder 400gr", "Omega 3 D3+K2"):
            self.assertFalse(afis.AD_DISI.search(afis.sade(ad)), ad)

    def test_etiketler_haftanin_urunlerinden(self):
        kitle = " #sporcubeslenmesi #fitnessturkiye #vücutgeliştirme"
        for turler, beklenen in ((("vitamin", "kreatin", "amino-asitler", "protein-tozu"), "#proteintozu #kreatin" + kitle),
                                 (("yulaf", "amino-asitler", "kilo-hacim"), "#gainer #aminoasit" + kitle), (("yulaf",), kitle.strip())):
            self.assertEqual(beklenen, afis.etiketler([urun(k, f"M{k}", tur, 20) for k, tur in enumerate(turler)]))

    def test_boy(self):
        for boy, birim, belli in (("1.2 Kg", "1,2 kg", True), ("5000 Gr", "5 kg", True), ("90 Softjel", "90 softjel", True), ("36 Gr", "36 g", False), (None, "", False)):
            self.assertEqual((birim, belli), (afis.boy_yaz({"size": boy}), afis.boyu_belli({"size": boy})))


class CizimTesti(unittest.TestCase):
    """Gerçek tarayıcıyla tek sayfa: tarayıcı, yazı tipi ve logo yerinde mi."""

    def test_afis_ciziliyor(self):
        d = [urun(k, f"Marka {k}", "kreatin", 10 + k) for k in range(3)]
        with mock.patch.object(afis, "cek", side_effect=lambda yol, **k: resim() if k.get("ikili") else {"points": [
                {"scrapedAt": (dt.datetime.now(dt.timezone.utc) - dt.timedelta(days=n)).isoformat(), "price": 900 if n < 9 else 1000} for n in range(90)]}):
            afis.hazirla(d, {}, lambda d: None)
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as g:
            hedef = Path(g, "deneme.png")
            afis.ciz(afis.tarayici_bul(), afis.afis(d, dt.date(2026, 12, 29), "", 1350), hedef, 1350, g)
            im = Image.open(hedef).convert("RGB")
        self.assertEqual((1080, 1350), im.size)
        self.assertEqual((14, 17, 34), im.getpixel((540, 1340)))  # alt bant: CSS uygulanmış

    def test_ses_video_kadar_suruyor(self):
        for n in (3, 4, 5):
            ses, yer, kare = (video.KLASOR / f"ses-{n}.aac").read_bytes(), 0, 0
            while yer < len(ses):  # her AAC karesi 1024 örnek, boyu başlığında
                yer, kare = yer + ((ses[yer + 3] & 3) << 11 | ses[yer + 4] << 3 | ses[yer + 5] >> 5), kare + 1
            self.assertAlmostEqual(video.kare_sayisi(n) / video.FPS, kare * 1024 / 48000, delta=.03)

    @unittest.skipIf(afis.WINDOWS and not shutil.which(video.FFMPEG), "bu bilgisayarda ffmpeg AFIS_FFMPEG ile veriliyor")
    def test_video_ciziliyor(self):
        """Birkaç kare: tarayıcı, sayfa ve ffmpeg birlikte; dosya Instagram'ın istediği kapta."""
        SUNUCU.dunya = mock.Mock(istekler=[], zamlanan=set(), fiyat={}, liste_yasi=0, urunler=[urun(k, f"Marka {k}", "kreatin", 10 + k) for k in (1, 2, 3)])
        _, ucuz, _ = video.haftanin_urunleri()
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as g:
            video.uret(ucuz, dt.date(2027, 1, 1), Path(g), [0, 60, 61, 379, -1])
            dosya = Path(g, "video.mp4").read_bytes()
            with Image.open(Path(g, "video-kapak.jpg")) as im:
                self.assertEqual(((1080, 1920), "JPEG"), (im.size, im.format))
            kare = subprocess.run([video.FFMPEG, "-v", "error", "-i", Path(g, "video.mp4"), "-f", "rawvideo", "-pix_fmt", "rgb24", "-"], capture_output=True, check=True).stdout
        self.assertEqual(4, len(kare) // (1080 * 1920 * 3))
        im = Image.frombytes("RGB", (1080, 1920), kare[:1080 * 1920 * 3])
        for nokta, renk in (((540, 1890), (14, 17, 34)), ((1040, 1000), (255, 255, 255))):  # alt bant, zemin
            self.assertTrue(all(abs(a - b) < 6 for a, b in zip(im.getpixel(nokta), renk)), (nokta, im.getpixel(nokta)))
        self.assertLess(dosya.index(b"moov"), dosya.index(b"mdat"))
        self.assertNotIn(b"elst", dosya)
        self.assertIn(b"mp4a", dosya)


if __name__ == "__main__":
    unittest.main()
