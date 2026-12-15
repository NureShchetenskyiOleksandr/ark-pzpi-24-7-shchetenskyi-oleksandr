#!/bin/sh
# Відновлення: docker compose exec backup sh /scripts/restore.sh <файл>
# УВАГА: поточні дані бази замінюються даними з копії.
set -eu
pg_restore --clean --if-exists --single-transaction --dbname="$PGDATABASE" "/backups/$1"
echo "Restored from $1"
