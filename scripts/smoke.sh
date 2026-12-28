#!/usr/bin/env bash
# Starts docker-compose.yml from nothing with a built image and looks whether it works: the first start, the first account, a price list on its way to a file, a backup, a new container,
# the way to a new computer with the very commands of docs/OPERATING.md, and an administrator who is given in .env.
# Usage: smoke.sh <tag of ghcr.io/real-ttx/mattransform>. Takes its volumes with it when it ends.
set -euo pipefail
cd "$(dirname "$0")/.."
guide="$PWD/docs/OPERATING.md"
export COMPOSE_PROJECT_NAME=mattransform-smoke
port=17130
home="http://127.0.0.1:$port"
work="$(mktemp -d)"
old="$work/old" new="$work/new"

ended() {
  local code=$?
  [ "$code" = 0 ] || docker compose logs --tail 60
  docker compose down -v --remove-orphans > /dev/null 2>&1
  rm -rf "$work"
  exit "$code"
}

fail() { echo "FAILED: $1"; exit 1; }
has() { grep -q -- "$2" <<< "$1"; } # has <text> <pattern>
get() { curl -sS --max-time 60 -b "$work/cookies" -c "$work/cookies" "$@"; }
field() { sed -n "s/.*name=\"$2\"[^>]*value=\"\([^\"]*\)\".*/\1/p" <<< "$1" | head -1; } # field <page> <name>
clean() { if docker compose logs web | grep -E '\| (fail|crit): '; then fail "there are errors in the log"; fi; }

# read_until <address> <pattern>: waits until the page is no longer one that asks again, and has the pattern
read_until() {
  for _ in $(seq 60); do
    page="$(get "$1")"
    if has "$page" "$2" && ! has "$page" 'data-again='; then return; fi
    sleep 1
  done
  fail "$1 does not say \"$2\""
}

# follow <heading> <folder>: runs the commands that stand below this heading in the guide, as somebody does who types them in
follow() {
  awk -v heading="### $1" '/^```/ { code = !code; next } !code && /^#/ { on = $0 == heading } on && code' "$guide" > "$work/steps.sh"
  [ -s "$work/steps.sh" ] || fail "there are no commands below \"$1\" in the guide"
  (cd "$2" && bash -ex "$work/steps.sh" < /dev/null) || fail "the commands below \"$1\" do not work"
}

mkdir "$old" "$new"
cp docker-compose.yml "$old/"
printf 'MATTRANSFORM_TAG=%s\nMATTRANSFORM_PORT=%s\n' "$1" "$port" > "$old/.env"
cd "$old"
trap ended EXIT

docker compose up -d --wait --wait-timeout 150
has "$(get "$home/api/health")" '"status":"ok"' || fail "the app is not healthy"

[ "$(get -L -o /dev/null -w '%{url_effective}' "$home/")" = "$home/register" ] || fail "an empty installation does not lead to the registration"
page="$(get "$home/register")"
has "$page" 'type="password"' || fail "the registration is not there"
style="$(grep -o '/css/mattransform.css?v=[^"]*' <<< "$page" | head -1)"
has "$(get -o /dev/null -w '%{http_code}:%{content_type}' "$home$style")" '^200:text/css' || fail "the styles are missing"

token="$(field "$page" __RequestVerificationToken)"
into="$(get -o /dev/null -w '%{http_code}:%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode 'Name=Ada Beispiel' \
  --data-urlencode 'Email=ada@example.com' --data-urlencode 'Password=Start12345' "$home/register")"
[ "$into" = "302:$home/" ] || fail "the first person cannot register: $into"
start="$(get "$home/")"
has "$start" ', Ada</h1>' || fail "the first person is not signed in"
has "$start" 'tag, \|Mittwoch, ' || fail "the image does not know the German weekdays"

printf 'Artikel-Nr.;Bezeichnung;Händlerpreis;Währung;MwSt.;VPE\r\nF-1;Hammer;12,50;EUR;19;1\r\nF-2;Zange;9,90;EUR;19;1\r\n' > "$work/falkner.csv"
token="$(field "$start" __RequestVerificationToken)"
into="$(get -o /dev/null -w '%{http_code}:%{redirect_url}' -F "__RequestVerificationToken=$token" -F "files=@$work/falkner.csv" "$home/import")"
[ "$into" = "302:$home/deliveries/1?go=1" ] || fail "a price list does not arrive: $into"
read_until "$home/deliveries/1" 'Hammer'
has "$page" '2 Zeilen' || fail "a price list is not read"

page="$(get "$home/import/1")"
bench="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode 'Name=Falkner' --data-urlencode "Target=$(field "$page" Target)" "$home/import/1")"
[ "$bench" = "$home/workbench/1/fields" ] || fail "a new profile does not open in the workbench: $bench"
read_until "$home/workbench/1/output" '2 ausgeben'
into="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" --data-urlencode "Revision=$(field "$page" Revision)" --data-urlencode "Seen=$(field "$page" Seen)" -d putOut=true \
  "$home/workbench/1/output?handler=Save")"
[ "$into" = "$home/deliveries/1" ] || fail "the profile is not saved: $into"
read_until "$home/deliveries/1" '2 Artikel ausgegeben'
has "$(get "$home/deliveries/1/files/1")" '^F-1;Hammer;' || fail "there is no file to download"

into="$(get -o /dev/null -w '%{redirect_url}' --data-urlencode "__RequestVerificationToken=$token" "$home/settings/backup?handler=Make")"
[ "$into" = "$home/settings/backup" ] || fail "no backup is made: $into"
backup="$(grep -o '/settings/backup/file/[^"]*' <<< "$(get "$home/settings/backup")" | head -1)"
has "$(get "$home$backup")" 'Falkner' || fail "the backup cannot be downloaded"

[ "$(docker compose exec -T web id -u)" != 0 ] || fail "the app runs as root"
if docker compose exec -T web touch /app/probe 2> /dev/null; then fail "the app can change its own program"; fi

link="$(docker compose exec -T web dotnet MatTransform.Web.dll --password-link ada@example.com | grep -o '/reset?token=.*')" || fail "the shell gives no link for a new password"
has "$(curl -sS --max-time 60 "$home$link")" 'type="password"' || fail "the link from the shell does not work"
if docker compose exec -T web dotnet MatTransform.Web.dll --password-link nobody@example.com > /dev/null; then fail "a stranger gets a link for a new password"; fi

clean
docker compose up -d --force-recreate --wait --wait-timeout 90 web || fail "it does not come back with a new container"
has "$(get "$home/account")" 'ada@example.com' || fail "the person is signed out by a new container"
clean

# the whole machine: saved, everything thrown away, and restored in the folder of another computer
follow 'Backup of the whole machine' "$old"
docker compose down -v
cp "$old"/* "$old/.env" "$new/"
cd "$new"
follow 'Restore the whole machine' "$new"
docker compose up -d --wait --wait-timeout 90 || fail "it does not start after restoring the whole machine"
has "$(get "$home/deliveries/1/files/1")" '^F-1;Hammer;' || fail "the files are not there after restoring the whole machine"
if docker compose exec -T web test -e /data/tmp/data.tar; then fail "the copy of all files is still in the volume"; fi
clean

# an administrator given in .env, with a sign that means something to Compose
docker compose down -v
rm "$work/cookies"
printf "MATTRANSFORM_ADMIN_PASSWORD='%s'\n" "Start\$12345" >> .env
docker compose up -d --wait --wait-timeout 90 || fail "it does not start with an administrator given in .env"
[ "$(get -L -o /dev/null -w '%{url_effective}' "$home/register")" != "$home/register" ] || fail "somebody can register although there is an administrator"
page="$(get "$home/login")"
into="$(get -o /dev/null -w '%{http_code}:%{redirect_url}' --data-urlencode "__RequestVerificationToken=$(field "$page" __RequestVerificationToken)" --data-urlencode 'Email=admin@mattransform.local' \
  --data-urlencode "Password=Start\$12345" "$home/login")"
[ "$into" = "302:$home/" ] || fail "the administrator from .env cannot sign in: $into"
clean

echo "smoke test passed"
