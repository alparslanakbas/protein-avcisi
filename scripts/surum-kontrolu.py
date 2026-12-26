"""Node, PostgreSQL, Caddy ve .NET sürüm kontrolü (haftalık iş, 26 Aralık).

npm ve NuGet taraması yalnız paketlere bakıyor. Node 24.19.0 dört ay sabit kaldı
ve üç güvenlik sürümü kaçtı; o iş bu sürede Node için hiç kırmızı yanmadı.

Sürümler depodaki dosyalardan okunuyor: ayrı bir liste tutulsa o da eskirdi.
Yalnız güvenlik düzeltmesi içeren yeni sürümde (ya da destek bitince) başarısız
oluyor; her yeni sürümde yanan bir iş bakılmayan bir alarma dönerdi. Kaynağa
ulaşılamazsa da başarısız: "kontrol edilemedi" ile "temiz" aynı şey değil.
Depo kökünden çalıştırılır: python3 scripts/surum-kontrolu.py
"""
import json
import os
import re
import sys
import time
import urllib.request
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")


def oku(adres: str):
    istek = urllib.request.Request(adres, headers={"User-Agent": "surum-kontrolu"})
    jeton = os.environ.get("GITHUB_TOKEN")
    if jeton and adres.startswith("https://api.github.com/"):
        istek.add_header("Authorization", f"Bearer {jeton}")
    for kalan in (2, 1, 0):
        try:
            with urllib.request.urlopen(istek, timeout=20) as yanit:
                return json.load(yanit)
        except OSError:
            if not kalan:
                raise
            time.sleep(5)


def sabit_surum(dosya: str, desen: str) -> str:
    bulunan = set(re.findall(desen, Path(dosya).read_text(encoding="utf-8"), re.MULTILINE))
    if len(bulunan) != 1:
        raise ValueError(f"{dosya} içinde tek bir sabit sürüm bulunamadı: {sorted(bulunan)}")
    return bulunan.pop()


def sayi(surum: str) -> tuple[int, ...]:
    return tuple(int(parca) for parca in surum.lstrip("v").split("."))


# Her kontrol (eldeki sürüm, yapılacak iş) döndürüyor; yapılacak iş yoksa None.
def node():
    eldeki = sabit_surum("frontend/Dockerfile", r"^FROM node:(\d+\.\d+\.\d+)-slim")
    ana = f"v{sayi(eldeki)[0]}"
    if date.today().isoformat() > oku("https://raw.githubusercontent.com/nodejs/Release/main/schedule.json")[ana]["end"]:
        return eldeki, f"Node {ana} artık desteklenmiyor"
    kacan = [s for s in oku("https://nodejs.org/dist/index.json")
             if s["security"] and s["version"].startswith(f"{ana}.") and sayi(s["version"]) > sayi(eldeki)]
    return eldeki, kacan and f"{len(kacan)} güvenlik sürümü kaçtı, yenisi {kacan[0]['version']} ({kacan[0]['date']})"


def postgres():
    eldeki = sabit_surum("docker-compose.yml", r"^\s*image: postgres:(\d+\.\d+)\s*$")
    ana, kucuk = sayi(eldeki)
    son = next(s for s in oku("https://www.postgresql.org/versions.json") if s["major"] == str(ana))
    if not son["supported"]:
        return eldeki, f"PostgreSQL {ana} artık desteklenmiyor"
    return eldeki, int(son["latestMinor"]) > kucuk and f"yenisi {ana}.{son['latestMinor']} ({son['relDate']})"


# Caddy açıkların çoğunu ortak açık veritabanına bildirmiyor (2.11.4 için tek
# kayıt vardı, sürüm notlarında ondan fazlası), o yüzden notlara bakılıyor.
def caddy():
    eldeki = sabit_surum("docker-compose.yml", r"^\s*image: caddy:(\d+\.\d+\.\d+)-alpine\s*$")
    guvenlik = re.compile(r"security(?:[- ]related)?[- ](?:patch|fix|bug|issue|vulnerab)|GHSA-|CVE-", re.IGNORECASE)
    kacan = [s["tag_name"] for s in oku("https://api.github.com/repos/caddyserver/caddy/releases?per_page=50")
             if not s["prerelease"] and sayi(s["tag_name"]) > sayi(eldeki) and guvenlik.search(s["body"] or "")]
    return eldeki, kacan and f"güvenlik düzeltmesi içeren yeni sürümler: {', '.join(kacan)}"


# .NET imajı (10.0 etiketi) her yayında yeniden çekiliyor. Burada sürüm değil,
# son yayının güvenlik sürümünden önce mi kaldığı önemli.
def dotnet():
    kanal = sabit_surum("backend/Dockerfile", r"^FROM mcr\.microsoft\.com/dotnet/aspnet:(\d+\.\d+) AS")
    surumler = oku(f"https://builds.dotnet.microsoft.com/dotnet/release-metadata/{kanal}/releases.json")
    if surumler["support-phase"] == "eol":
        return kanal, f".NET {kanal} artık desteklenmiyor"
    depo = os.environ.get("GITHUB_REPOSITORY", "alparslanakbas/protein-avcisi")
    yayinlar = oku(f"https://api.github.com/repos/{depo}/actions/workflows/deploy.yml/runs?status=success&per_page=1")
    yayin = datetime.fromisoformat(yayinlar["workflow_runs"][0]["run_started_at"])
    son = next(s for s in surumler["releases"] if s["security"])
    # İmajlar sürüm gününde, saatler içinde çıkıyor; ertesi günden önceki yayın sayılmıyor.
    cikis = datetime.fromisoformat(son["release-date"]).replace(tzinfo=timezone.utc) + timedelta(days=1)
    return f"{kanal} (son yayın {yayin:%d.%m.%Y})", yayin < cikis and (
        f"{son['release-version']} ({son['release-date']}) son yayından sonra çıktı; siteyi yeniden yayınla")


hata = False
for ad, kontrol in (("Node", node), ("PostgreSQL", postgres), ("Caddy", caddy), (".NET", dotnet)):
    try:
        eldeki, is_ = kontrol()
        metin = f"{ad} {eldeki}: {is_ or 'güncel'}"
    except Exception as e:  # kaynak değişmiş ya da ulaşılamıyor olabilir; diğerlerine yine bakılsın
        is_, metin = True, f"{ad}: KONTROL EDİLEMEDİ, {type(e).__name__}: {e}"
    hata |= bool(is_)
    # "::error::" satırını GitHub çalıştırmanın özet sayfasında gösteriyor.
    print(f"::error::{metin}" if is_ and os.environ.get("GITHUB_ACTIONS") else metin)
sys.exit(1 if hata else 0)
