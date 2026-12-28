#!/usr/bin/env bash
# Starts docker-compose.yml from nothing with a built image and looks whether it works: the first start, the first account, a price list on its way to a file, a backup, a restart, and the way to a new machine as docs/OPERATING.md describes it.
# Usage: smoke.sh <tag of ghcr.io/real-ttx/mattransform>. Takes its volumes with it when it ends.
set -euo pipefail
cd "$(dirname "$0")/.."
export MATTRANSFORM_TAG="$1" MATTRANSFORM_PORT=17130 COMPOSE_PROJECT_NAME=mattransform-smoke
home="http://127.0.0.1:$MATTRANSFORM_PORT"
work="$(mktemp -d)"

ended() {
  local code=$?
  [ "$code" = 0 ] || docker compose logs --tail 60
  docker compose down -v --remove-orphans > /dev/null 2>&1
  rm -rf "$work"
  exit "$code"
}
trap ended EXIT

fail() { echo "FAILED: $1"; exit 1; }
has() { grep -q -- "$2" <<< "$1"; } # has <text> <pattern>
get() { curl -sS -b "$work/cookies" -c "$work/cookies" "$@"; }

docker compose up -d --wait --wait-timeout 150
has "$(get "$home/api/health")" '"status":"ok"' || fail "the app is not healthy"

[ "$(get -L -o /dev/null -w '%{url_effective}' "$home/")" = "$home/register" ] || fail "an empty installation does not lead to the registration"
page="$(get "$home/register")"
has "$page" 'type="password"' || fail "the registration is not there"
style="$(grep -o '/css/mattransform.css?v=[^"]*' <<< "$page" | head -1)"
has "$(get -o /dev/null -w '%{http_code}:%{content_type}' "$home$style")" '^200:text/css' || fail "the styles are missing"

token="$(sed -n 's/.*name="__RequestVerificationToken"[^>]*value="\([^"]*\)".*/\1/p' <<< "$page" | head -1)"
into="$(get -o /dev/null -w '%{http_code}:%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode 'Name=Ada Beispiel' \
  --data-urlencode 'Email=ada@example.com' --data-urlencode 'Password=Start12345' "$home/register")"
[ "$into" = "302:$home/" ] || fail "the first person cannot register: $into"
start="$(get "$home/")"
has "$start" ', Ada</h1>' || fail "the first person is not signed in"
has "$start" 'tag, \|Mittwoch, ' || fail "the image does not know the German weekdays"

printf 'Artikel-Nr.;Bezeichnung;Händlerpreis;Währung;MwSt.;VPE\r\nF-1;Hammer;12,50;EUR;19;1\r\nF-2;Zange;9,90;EUR;19;1\r\n' > "$work/falkner.csv"
token="$(sed -n 's/.*name="__RequestVerificationToken"[^>]*value="\([^"]*\)".*/\1/p' <<< "$start" | head -1)"
into="$(get -o /dev/null -w '%{http_code}:%{redirect_url}' -F "__RequestVerificationToken=$token" -F "files=@$work/falkner.csv" "$home/import")"
[ "$into" = "302:$home/deliveries/1?go=1" ] || fail "a price list does not arrive: $into"
for _ in $(seq 30); do
  page="$(get "$home/deliveries/1")"
  has "$page" 'data-again' || break
  sleep 1
done
has "$page" '2 Zeilen' || fail "a price list is not read"
has "$page" 'Hammer' || fail "a price list is not read"

field() { sed -n "s/.*name=\"$2\"[^>]*value=\"\([^\"]*\)\".*/\1/p" <<< "$1" | head -1; } # field <page> <name>
page="$(get "$home/import/1")"
bench="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode 'Name=Falkner' --data-urlencode "Target=$(field "$page" Target)" "$home/import/1")"
has "$bench" "^$home/workbench/1/fields$" || fail "a new profile does not open in the workbench: $bench"
for _ in $(seq 30); do
  page="$(get "$home/workbench/1/output")"
  has "$page" '2 ausgeben' && break
  sleep 1
done
has "$page" '2 ausgeben' || fail "the rows are not counted"
into="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode "Revision=$(field "$page" Revision)" --data-urlencode "Seen=$(field "$page" Seen)" -d putOut=true \
  "$home/workbench/1/output?handler=Save")"
[ "$into" = "$home/deliveries/1" ] || fail "the profile is not saved: $into"
for _ in $(seq 30); do
  page="$(get "$home/deliveries/1")"
  has "$page" 'data-again' || break
  sleep 1
done
has "$page" '2 Artikel ausgegeben' || fail "the page does not say that the files are there"
has "$(get "$home/deliveries/1/files/1")" '^F-1;Hammer;' || fail "there is no file to download"

into="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" -d '' "$home/settings/backup?handler=Make")"
[ "$into" = "$home/settings/backup" ] || fail "no backup is made: $into"
backup="$(grep -o '/settings/backup/file/[^"]*' <<< "$(get "$home/settings/backup")" | head -1)"
has "$(get "$home$backup")" 'Falkner' || fail "the backup cannot be downloaded"

[ "$(docker compose exec -T web id -u)" != 0 ] || fail "the app runs as root"
if docker compose exec -T web touch /app/probe 2> /dev/null; then fail "the app can change its own program"; fi

link="$(docker compose exec -T web dotnet MatTransform.Web.dll --password-link ada@example.com | grep -o '/reset?token=.*')" || fail "the shell gives no link for a new password"
has "$(curl -sS "$home$link")" 'type="password"' || fail "the link from the shell does not work"
if docker compose exec -T web dotnet MatTransform.Web.dll --password-link nobody@example.com > /dev/null; then fail "a stranger gets a link for a new password"; fi

docker compose up -d --force-recreate --wait --wait-timeout 90 web > /dev/null 2>&1 || fail "it does not come back with a new container"
has "$(get "$home/account")" 'ada@example.com' || fail "the person is signed out by a new container"
if docker compose logs web | grep -E '\| (fail|crit): '; then fail "there are errors in the log"; fi

# the whole machine: saved, everything thrown away, restored, with the commands of docs/OPERATING.md
docker compose stop web
docker compose exec -T db pg_dump -U mattransform -Fc -f /tmp/mattransform.dump mattransform
docker compose cp db:/tmp/mattransform.dump "$work/mattransform.dump"
docker compose run --rm -T --no-deps --entrypoint tar web -C /data --exclude=./tmp -cf /data/tmp/data.tar .
docker compose cp web:/data/tmp/data.tar "$work/data.tar"
docker compose down -v
docker compose create
docker compose up -d --wait db
docker compose cp "$work/mattransform.dump" db:/tmp/mattransform.dump
docker compose exec -T db pg_restore -U mattransform -d mattransform --clean --if-exists /tmp/mattransform.dump
docker compose cp "$work/data.tar" web:/data/tmp/data.tar
docker compose run --rm -T --no-deps --entrypoint tar web -C /data -xf /data/tmp/data.tar
docker compose up -d --wait --wait-timeout 90
has "$(get "$home/deliveries/1/files/1")" '^F-1;Hammer;' || fail "the files are not there after restoring the whole machine"

if docker compose logs web | grep -E '\| (fail|crit): '; then fail "there are errors in the log"; fi
echo "smoke test passed"
