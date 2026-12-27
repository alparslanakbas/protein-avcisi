# Haftalık Instagram afişi ve videosu (docker-compose.yml, "afis" servisi). Sürekli çalışmıyor: cron açıyor, iş bitince kapanıyor.
#
# Tarayıcı Debian'ın kendi paketi. chromedp/headless-shell:160 de denendi: --screenshot'ta asılı kalıyor. Yalnızca kendi
# ürettiğimiz sayfayı çiziyor, internete çıkmıyor; o yüzden sürümü izlenmiyor (scripts/surum-kontrolu.py).
FROM debian:13-slim
RUN apt-get update && apt-get install -y --no-install-recommends chromium-headless-shell ffmpeg python3 python3-pil ca-certificates && rm -rf /var/lib/apt/lists/*
ENV HOME=/tmp PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
WORKDIR /afis
COPY --from=marka logo-2@3x.png ./
COPY . .
# Botun akışı sahte Telegram ve Instagram'la sınanıyor; geçmezse imaj çıkmıyor, sunucuda eskisi kalıyor.
RUN python3 -m unittest -q
# Arka uçla aynı kullanıcı: ikisi de aynı görsel dizinine yazıyor. Birim ilk açılışta bu dizinin sahibini alıyor.
RUN install -d -o 1654 -g 1654 -m 700 /veri
USER 1654:1654
ENTRYPOINT ["python3", "bot.py"]
