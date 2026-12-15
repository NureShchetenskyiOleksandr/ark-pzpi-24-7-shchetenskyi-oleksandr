#!/bin/sh
# Резервна копія БД у форматі pg_dump; зберігаються 7 останніх файлів.
set -eu
file="/backups/aquacontour_$(date -u +%Y%m%d_%H%M%S).dump"
pg_dump --format=custom --file="$file.tmp"
mv "$file.tmp" "$file"
ls -1t /backups/*.dump | tail -n +8 | xargs -r rm --
echo "Backup created: $file"
