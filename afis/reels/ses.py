"""Videonun sesi: tamamı burada üretiliyor (numpy), hazır müzik yok; telif derdi olmuyor.

Olaylar video.html'deki zamanlarla aynı: 90 vuruş/dk, 2 vuruş giriş, ürün başına 4 vuruş, 5 vuruş kapanış. Ses yalnız ürün
sayısına bağlı: bir kez bu bilgisayarda üretilip depoya konuyor (ses-3.aac, ses-4.aac, ses-5.aac), sunucuda numpy yok.
    AFIS_FFMPEG=<ffmpeg> py -3.12 -X utf8 afis/reels/ses.py
"""
import os, subprocess, tempfile, wave
from pathlib import Path

import numpy as np

HZ = 48000
VURUS = 60 / 90
ONALTI = VURUS / 4
rng = np.random.default_rng(7)


def zaman(sure):
    return np.arange(int(sure * HZ)) / HZ


def suz(x, alt=None, ust=None):
    """Frekans süzgeci (tek parça FFT; sesler kısa)."""
    f = np.fft.rfftfreq(len(x), 1 / HZ); s = np.fft.rfft(x)
    if alt: s *= 1 / (1 + (alt / np.maximum(f, 1e-3)) ** 4)
    if ust: s *= 1 / (1 + (f / ust) ** 4)
    return np.fft.irfft(s, len(x))


def ses_perde(bas, son, hiz, sure):
    t = zaman(sure); return np.sin(2 * np.pi * np.cumsum(son + (bas - son) * np.exp(-t * hiz)) / HZ)


def davul():
    t = zaman(.42); return ses_perde(170, 54, 30, .42) * np.exp(-t * 10) + suz(rng.normal(size=len(t)), 1500, 6000) * np.exp(-t * 220) * .4


def inis():
    """Ürünün rafa vurması: davuldan tok, ahşap bir gövdesi var."""
    t = zaman(.6); govde = ses_perde(230, 57, 22, .6) * np.exp(-t * 8)
    tahta = (np.sin(2 * np.pi * 212 * t) + .6 * np.sin(2 * np.pi * 347 * t)) * np.exp(-t * 34)
    return govde + tahta * .85 + suz(rng.normal(size=len(t)), 300, 2600) * np.exp(-t * 50) * .8


def alkis():
    t = zaman(.3); z = sum(np.where(t >= d, np.exp(-(t - d) * 190), 0) for d in (0, .011, .022)) + np.where(t >= .03, np.exp(-(t - .03) * 24), 0)
    return suz(rng.normal(size=len(t)), 900, 7500) * z * .5


def zil(uzun=False):
    t = zaman(.22 if uzun else .07); return suz(rng.normal(size=len(t)), 7500, 15000) * np.exp(-t * (18 if uzun else 70))


def bas(hz, sure):
    t = zaman(sure); f = hz * (1 + .5 * np.exp(-t * 45)); p = 2 * np.pi * np.cumsum(f) / HZ
    x = .8 * np.tanh(1.6 * (.75 * np.sin(p) + .5 * np.sin(2 * p) + .28 * np.sin(3 * p))); return x * np.exp(-t * 1.6) * np.minimum(1, (sure - t) / .03) * np.minimum(1, t / .004)


def tel(hz, sure=.55, parlak=1.0):
    t = zaman(sure); m = np.sin(2 * np.pi * hz * 3 * t) * np.exp(-t * 22) * 1.3 * parlak
    return (np.sin(2 * np.pi * hz * t + m) * np.exp(-t * 7.5) + .25 * np.sin(4 * np.pi * hz * t) * np.exp(-t * 13)) * np.minimum(1, t / .002)


def cin():
    """Fiyat etiketi: iki notalı yazarkasa çınlaması."""
    t = zaman(.8); a = sum(g * np.sin(2 * np.pi * f * t) for f, g in ((1318.5, 1), (2637, .35), (3955, .12))) * np.exp(-t * 14)
    g = int(.075 * HZ); b = sum(k * np.sin(2 * np.pi * f * t) for f, k in ((1975.5, 1), (3951, .3))) * np.exp(-t * 7)
    a[g:] += b[:-g] * .9; return a


def ruzgar(sure, tepe):
    """Kamera kayarken geçen hava: süzgeci yükselip alçalan gürültü."""
    t = zaman(sure); g = rng.normal(size=len(t)); z = np.exp(-((t - tepe) / (sure * .24)) ** 2)
    return (suz(g, 350, 1400) * (1 - z) + suz(g, 900, 4500) * z) * z


def uret(n):
    sure = (2 + 4 * n + 5) * VURUS; uzunluk = int((sure + 2) * HZ)
    kuru, islak = np.zeros((uzunluk, 2)), np.zeros((uzunluk, 2))

    def koy(x, t, guc=1.0, yon=0.0, yanki=0.0):
        i = int(round(t * HZ)); x = x[:max(0, uzunluk - i)].copy(); a = (yon + 1) * np.pi / 4
        s = min(len(x), 480); x[-s:] *= np.linspace(1, 0, s)  # ses aniden kesilince çıtlıyor
        cift = np.stack([x * np.cos(a), x * np.sin(a)], 1) * guc * 1.2
        kuru[i:i + len(x)] += cift; islak[i:i + len(x)] += cift * yanki

    def kaydir(x, t, guc):  # sağdan sola
        i = int(t * HZ); a = np.linspace(np.pi * .42, np.pi * .08, len(x)); kuru[i:i + len(x)] += np.stack([x * np.cos(a), x * np.sin(a)], 1) * guc

    LA = 55.0; nota = lambda yari: LA * 2 ** (yari / 12)
    # La minör: Am, F, C, G, Am, F, C… her ürüne bir ölçü
    dizi = [(0, (0, 3, 7)), (-4, (-4, 0, 3)), (3, (3, 7, 10)), (-2, (-2, 2, 5))]
    ezgi = [(2, 0), (3, 1), (6, 2), (8, 1), (10, 2), (11, 0), (14, 1), (15, 2)]  # (on altılık, akor sesi)
    # giriş: ilk ürün ikinci on altılıkta rafa iniyor, sonra ölçü başına doğru yükselen hava
    koy(inis(), 2 * ONALTI, .95, 0, .15); koy(tel(nota(36)), 2 * ONALTI, .2, -.2, .5); koy(tel(nota(39)), 4 * ONALTI, .2, .2, .5); koy(tel(nota(43)), 6 * ONALTI, .22, 0, .5)
    for k in (4, 5, 6, 6.5, 7, 7.5): koy(zil(), k * ONALTI, .1 + k * .012, .2)
    for olcu in range(n + 1):
        t0 = (2 + 4 * olcu) * VURUS; kok, akor = dizi[olcu % 4]; son = olcu == n
        adim = lambda k: t0 + k * ONALTI
        kaydir(ruzgar(.75, .3), t0 - .06, .3)
        koy(davul(), t0, .8); koy(bas(nota(kok), ONALTI * 5.5), t0, .4)
        if son:
            # kapanış: etiketler sırayla, sonra uzayan akor
            for i in range(n): koy(tel(nota(36 + (0, 3, 7, 10, 12, 15, 19)[i % 7]), .6), adim(6 + i), .3, (i - n / 2) * .18, .5); koy(zil(), adim(6 + i), .16, .1)
            koy(davul(), adim(12), .8); koy(bas(nota(0), 1.9), adim(12), .4); koy(alkis(), adim(12), .5, 0, .4)
            for y in (0, 7, 12, 15, 19): koy(tel(nota(24 + y), 2.2, .5), adim(12), .17, (y - 9) / 25, .8)
            continue
        koy(inis(), adim(8), 1.05, 0, .12)            # ürün rafa düşüyor
        koy(cin(), adim(10), .26, .25, .45)            # fiyat etiketi
        koy(alkis(), adim(4), .55, 0, .25); koy(alkis(), adim(12), .75, .1, .3)  # ikincisi yüzde yıldızı
        koy(bas(nota(kok), ONALTI * 3.5), adim(10), .34); koy(bas(nota(kok + 12), ONALTI * 1.6), adim(14), .24); koy(davul(), adim(11), .4)
        for k in range(0, 16, 2): koy(zil(k == 6), adim(k), .17 if k % 4 else .11, .3)
        for k in (13, 15): koy(zil(), adim(k), .1, -.3)
        for k, s in ezgi: koy(tel(nota(36 + akor[s] + (12 if akor[s] < 0 else 0))), adim(k), .27, .35 if k % 4 else -.35, .55)
    # yankı: üç gecikme + kısa oda
    for gec, g in ((ONALTI * 3, .34), (ONALTI * 6, .15), (.031, .22), (.047, .18), (.071, .13)):
        d = int(gec * HZ); kuru[d:] += islak[:-d, ::-1] * g
    kuru = np.stack([suz(kuru[:, i], 38) for i in (0, 1)], 1)  # telefonun da kulaklığın da veremediği en alt
    x = np.tanh(kuru * .95) / np.tanh(.95)
    x = x[:int(sure * HZ)]; s = int(.35 * HZ); x[-s:] *= np.linspace(1, 0, s)[:, None] ** 1.5
    return x / np.abs(x).max() * .89


def yaz(n, yol):
    x = uret(n)
    with wave.open(str(yol), "wb") as w:
        w.setnchannels(2); w.setsampwidth(2); w.setframerate(HZ); w.writeframes((x * 32767).astype("<i2").tobytes())
    return len(x) / HZ


if __name__ == "__main__":
    for n in (3, 4, 5):
        with tempfile.TemporaryDirectory() as gecici:
            wav, hedef = Path(gecici, "ses.wav"), Path(__file__).with_name(f"ses-{n}.aac")
            sure = yaz(n, wav)
            # Kodlayıcı başa 1024 örnek boşluk koyuyor; baştaki sessizlikten o kadarı kesilince ses görüntüyle aynı anda başlıyor.
            subprocess.run([os.environ.get("AFIS_FFMPEG", "ffmpeg"), "-y", "-v", "error", "-i", wav, "-af", "atrim=start_sample=1024,asetpts=PTS-STARTPTS",
                            "-c:a", "aac", "-b:a", "128k", "-ar", str(HZ), hedef], check=True)
            print(hedef.name, f"{sure:.2f} sn, {hedef.stat().st_size // 1000} kB")
