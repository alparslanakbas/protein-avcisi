#!/usr/bin/env bash
# Haftalık Instagram afişi ve videosu (afis/bot.py). Saatler UTC, sunucudaki crontab'da:
#   2 7 * * 2   scripts/afis.sh hazirla       afişi yöneticinin Telegram sohbetine yollar, düğmeleri dinler
#   0 9 * * 2   scripts/afis.sh paylas        fiyatları yeniden okutup Instagram'da paylaşır
#   0 14 * * 5  scripts/afis.sh video         salı günkü ürünlerin videosu: çizer, sohbete yollar, düğmeyi dinler
#   0 17 * * 5  scripts/afis.sh video-paylas  fiyatları yeniden okutup videoyu Instagram'da paylaşır
# 07:00 değil 07:02: aynı sohbete 07:00'de günün WhatsApp metni düşüyor, afiş onun altına gelsin.
# Instagram anahtarı bir kez elle: scripts/afis.sh anahtar
set -euo pipefail
cd "$(dirname "$0")/.."

# Servis bu alt dizini bağlıyor; yoksa konteyner açılmıyor.
docker compose exec -T backend mkdir -p /app/urun-gorsel/afis

uc=(-T)
if [ -t 0 ]; then uc=(); fi
exec docker compose run --rm --no-deps "${uc[@]}" afis "$@"
