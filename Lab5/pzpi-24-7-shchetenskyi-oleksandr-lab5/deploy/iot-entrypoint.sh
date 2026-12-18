#!/bin/sh
# Чекає на ключ пристрою від bootstrap, створює початкові налаштування й запускає клієнт.
# Сервісна консоль доступна через іменований канал /run/iot/console (див. scripts/iotctl.sh).
set -eu

until [ -f /shared/device.env ]; do sleep 1; done
. /shared/device.env

if [ ! -f /data/settings.json ]; then
  cat > /data/settings.json <<JSON
{"net":{"ssid":"docker-net","password":"","serverHost":"api","serverPort":8080,
 "useTls":false,"deviceKey":"${DEVICE_KEY}"},
 "run":{"sampleIntervalS":2,"reportIntervalS":5,"pollIntervalS":3,"configIntervalS":30}}
JSON
  echo "створено початкові налаштування пристрою"
fi

mkfifo /run/iot/console 2>/dev/null || true
exec sh -c 'while true; do cat /run/iot/console; done | aqua_sim --data /data'
