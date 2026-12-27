"""Haftanın Avı videosu (Reels, 1080x1920, sesli): ürün kendi fiyat çizgisinin üstünde ilerliyor, fiyat düşünce aşağı düşüyor.

Kareleri reels/video.html başsız tarayıcıda çizip buradaki küçük yerel sunucuya geri yolluyor; oradan doğrudan ffmpeg'e akıyorlar,
diske yalnız biten video yazılıyor. Ses ürün sayısına göre hazır dosya (üreten: reels/ses.py), olaylar hep aynı vuruşta.
"""
import datetime as dt, http.server, json, os, re, subprocess, tempfile, threading, time
from pathlib import Path
from urllib.parse import parse_qsl, urlsplit

import afis

KLASOR = afis.KLASOR / "reels"
FFMPEG = os.environ.get("AFIS_FFMPEG", "ffmpeg")
FPS = 30  # video.html ile aynı


def kare_sayisi(n):
    """video.html'deki zamanlar: dakikada 90 vuruş; giriş 2, ürün başına 4, kapanış 5 vuruş."""
    return round((2 + 4 * n + 5) * 60 / 90 * FPS)


def haftanin_urunleri():
    """Sitedeki haftalık liste, şimdiki fiyatlarla: (listenin günü, hâlâ ucuz olanlar, fiyatı yükselen ya da tükenenlerin adı)."""
    dto, ucuz, cikan = afis.cek("api/haftanin-avi"), [], []
    for u in dto["urunler"]:
        d = u["urun"]
        if not d["isGoodTimeToBuy"] or d["inStock"] is False or d["isStale"] or not u["gorsel"] or not u["raf"]:
            cikan.append(u["ad"])
            continue
        n, son = u["rafGunu"], afis.istanbul(d["scrapedAt"])
        basamak = [(round(r["basla"] * n), r["fiyat"]) for r in u["raf"]]
        ucuz.append({
            "id": d["productId"], "marka": d["brandName"], "ad": u["ad"].removeprefix(d["brandName"] + " "), "boy": afis.boy_yaz(d), "tur": d["category"],
            "bayi": bool(d["seller"]), "alt": ", ".join(p for p in (afis.boy_yaz(d), afis.birim(d)) if p), "yer": afis.nerede(d),
            "eski": d["referencePrice"], "yeni": d["currentPrice"], "yuzde": round(d["discountPercent"]), "resim": u["gorsel"], "gorsel": f"/g/{d['productId']}.webp",
            "fiyatlar": [[f for b, f in basamak if b <= g][-1] for g in range(n)], "gunler": [afis.gun_ay(son - dt.timedelta(days=n - 1 - g)) for g in range(n)]})
    return dt.date.fromisoformat(dto["gun"]), ucuz, cikan


def metin(urunler, gun):
    return "\n".join([f"Haftanın avı, {afis.gun_ay(gun)}. Raftaki çizgi ürünün son 60 gündeki gerçek fiyatı: fiyat düşünce ürün de düşüyor.", "",
                      *(f"{u['marka']} {u['ad']} {u['boy']}: {afis.tl_duz(u['yeni'])} (%{u['yuzde']})" for u in urunler), "",
                      "Mağaza bağlantılarının hepsi profildeki bağlantıda. Fiyatı mağaza değiştirebilir, almadan önce bak.", "",
                      afis.etiketler([{"category": u["tur"]} for u in urunler])])


def baslik():
    """Afişteki başlığın çizgileri (reels/baslik.svg), sayfanın çizebileceği biçimde."""
    svg = (KLASOR / "baslik.svg").read_text(encoding="utf-8")
    ayrim, parcalar = svg.index('<g fill="#ffe21a">'), []
    for renk, parca in (("#fff", svg[:ayrim]), ("#ffe21a", svg[ayrim:])):
        for m in re.finditer(r'<path(?: fill="#fff")?(?: transform="([^"]+)")? d="([^"]+)"', parca):
            donusum = "matrix(1,0,0,1,0,0)"
            if m[1]:  # translate(x y) scale(s) translate(a b)
                x, y, s, a, b = map(float, re.findall(r"-?[\d.]+", m[1]))
                donusum = f"matrix({s},0,0,{s},{x + s * a},{y + s * b})"
            parcalar.append({"renk": renk, "d": m[2], "donusum": donusum})
    return parcalar


class SessizSunucu(http.server.ThreadingHTTPServer):
    def handle_error(self, *_):
        pass  # iş bitince tarayıcı kapatılıyor, açık kalan bağlantısı kopuyor


def kareleri_ciz(veri, gorseller, kare_yaz, bekle=90):
    """Sayfayı açar, gelen her kareyi sırayla `kare_yaz(n, jpeg)` ile verir. Sayfanın bildirdiği toplam kareyi döndürür.
    `bekle` saniye kare gelmezse vazgeçiyor: bellek yetmeyince yalnız sayfa ölüyor, tarayıcı açık kalıyor (27 Aralık denemesi)."""
    olay, bitti, hata, son = {}, threading.Event(), [], [time.monotonic()]

    class Sunucu(http.server.BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"

        def log_message(self, *_):
            pass

        def ver(self, govde=b"", tur="text/plain", kod=200):
            self.send_response(kod)
            self.send_header("Content-Type", tur)
            self.send_header("Content-Length", str(len(govde)))
            self.end_headers()
            self.wfile.write(govde)

        def do_GET(self):
            yol = self.path.split("?")[0]
            if yol == "/":
                self.ver((KLASOR / "video.html").read_bytes(), "text/html; charset=utf-8")
            elif yol == "/veri.json":
                self.ver(json.dumps(veri, ensure_ascii=False).encode(), "application/json")
            elif yol == "/logo.png":
                self.ver(afis.LOGO.read_bytes(), "image/png")
            elif yol.startswith("/yazi/"):
                self.ver((afis.KLASOR / "yazi" / Path(yol).name).read_bytes(), "font/ttf")
            elif yol in gorseller:
                self.ver(gorseller[yol], "image/webp")
            else:
                self.ver(kod=404)

        def do_POST(self):
            govde, adres = self.rfile.read(int(self.headers.get("Content-Length") or 0)), urlsplit(self.path)
            sorgu, son[0] = dict(parse_qsl(adres.query)), time.monotonic()
            try:
                if adres.path == "/kare":
                    kare_yaz(int(sorgu["n"]), govde)
                elif adres.path == "/olay":
                    olay.update(sorgu)
                elif govde:
                    hata.append(govde.decode())
            except Exception as e:  # ffmpeg kapandıysa sayfa boşuna çizmesin
                hata.append(repr(e))
            self.ver()
            if adres.path == "/bitti" or hata:
                bitti.set()

    sunucu = SessizSunucu(("127.0.0.1", 0), Sunucu)
    threading.Thread(target=sunucu.serve_forever, daemon=True).start()
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as gecici:
        # Uzaktan yönetim kapısı kullanılmıyor; Linux'taki başsız tarayıcı onsuz sayfayı açıp hemen kapanıyor.
        ek = ["--headless=new"] if afis.WINDOWS else ["--no-sandbox", "--disable-dev-shm-usage", "--remote-debugging-port=0"]
        tarayici = subprocess.Popen([afis.tarayici_bul(), *ek, "--disable-gpu", "--no-first-run", "--disable-extensions", f"--user-data-dir={gecici}/profil",
                                     f"http://127.0.0.1:{sunucu.server_port}/"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, **afis.GIZLI)
        try:
            while not bitti.wait(1):
                if tarayici.poll() is not None or time.monotonic() - son[0] > bekle:
                    hata.append("tarayıcı kapandı" if tarayici.poll() is not None else "sayfa durdu")
                    break
        finally:
            tarayici.kill()
            tarayici.wait()
            sunucu.shutdown()
            sunucu.server_close()
            time.sleep(.5)
    if hata:
        raise afis.AfisHatasi("video çizilemedi: " + hata[0][:200])
    return int(olay["toplam"])


def sayfa_verisi(urunler, gun, kareler):
    return {"gun": str(gun.day), "ay": afis.AYLAR[gun.month - 1], "baslik": baslik(), "urunler": urunler, "kareler": kareler}


def uret(urunler, gun, hedef, kareler=None):
    """`hedef` klasörüne video.mp4 ve video-kapak.jpg. `kareler` yalnız deneme için: seçili kareler, -1 kapak."""
    n, yazilan = len(urunler), []
    veri = sayfa_verisi(urunler, gun, kareler or [*range(kare_sayisi(n)), -1])
    gorseller = {u["gorsel"]: afis.cek(u["resim"], ikili=True) for u in urunler}
    # Instagram'ın istediği kap: indeks dosyanın başında, düzenleme listesi yok (B karesi onu gerektirdiği için kapalı), ses AAC 128 kbit.
    # Tek çözücü ve kısa ön bakış bellek için: ayarsız hâli 490 MB tutuyordu, tarayıcıyla birlikte konteynere sığmıyordu.
    f = subprocess.Popen([FFMPEG, "-y", "-v", "error", "-threads", "1", "-f", "image2pipe", "-c:v", "mjpeg", "-framerate", str(FPS), "-i", "-", "-i", str(KLASOR / f"ses-{n}.aac"),
                          "-vf", "scale=in_range=full:in_color_matrix=bt601:out_range=tv:out_color_matrix=bt709:flags=lanczos+accurate_rnd+full_chroma_int+full_chroma_inp,format=yuv420p",
                          "-c:v", "libx264", "-preset", "medium", "-crf", "17", "-x264-params", "rc-lookahead=10:threads=2", "-profile:v", "high", "-g", str(FPS), "-bf", "0",
                          "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", "tv",
                          "-c:a", "copy", "-shortest", "-use_editlist", "0", "-movflags", "+faststart", str(hedef / "video.mp4")],
                         stdin=subprocess.PIPE, **afis.GIZLI)

    def kare_yaz(no, jpeg):
        if no < 0:
            (hedef / "video-kapak.jpg").write_bytes(jpeg)
        else:
            f.stdin.write(jpeg)
            yazilan.append(no)

    try:
        toplam = kareleri_ciz(veri, gorseller, kare_yaz)
        f.stdin.close()
        if f.wait(300):
            raise afis.AfisHatasi("video kodlanamadı")
    finally:
        if f.poll() is None:
            f.kill()
            f.wait()
    if toplam != kare_sayisi(n) or yazilan != [k for k in veri["kareler"] if k >= 0]:
        raise afis.AfisHatasi(f"videonun kareleri tutmuyor: {len(yazilan)} yazıldı, sayfa {toplam} diyor")
