#!/bin/sh
# Надсилає рядок у сервісну консоль IoT-клієнта в контейнері й показує відповідь.
#   scripts/iotctl.sh "status"
#   scripts/iotctl.sh "sim dry"         # модель басейну: зникнення потоку
# Команди зміни потребують попереднього: scripts/iotctl.sh "unlock 000000"
set -eu
cd "$(dirname "$0")/.."
[ $# -ge 1 ] || { echo "використання: $0 \"команда\""; exit 1; }
docker compose exec -T iot sh -c "echo '$1' > /run/iot/console"
sleep 1
docker compose logs --no-log-prefix --since 3s iot
