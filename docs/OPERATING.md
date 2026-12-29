# Running MatTransform

For whoever looks after the server. All commands run in the folder with `docker-compose.yml`, in a shell on Linux or macOS as well as in PowerShell.

## Install

You need Docker with Compose, 2 GB of free memory and as much disk as your price lists take. Put
[`docker-compose.yml`](https://raw.githubusercontent.com/Real-TTX/MatTransform/main/docker-compose.yml) into a folder of its own and start it there:

```
docker compose up -d
```

Open http://localhost:7130 and register. The first account is the administrator and invites the others.

- **Another port:** a file `.env` beside it with `MATTRANSFORM_PORT=8080`.
- **An address that strangers can reach:** write `MATTRANSFORM_ADMIN_PASSWORD='…'` into `.env` before the first start, then nobody can register. Sign in as `admin@mattransform.local`, or with the address in `MATTRANSFORM_ADMIN_EMAIL`.
- **All other variables** stand in the [README](../README.md#run) and belong under `environment` in `docker-compose.yml`. After a change `docker compose up -d` is enough.

The image runs on x64 and ARM. It needs no rights of the system and writes only to its volume.

## Update

Make a [backup of the whole machine](#backup-of-the-whole-machine), then:

```
docker compose pull
docker compose up -d
```

The database is brought up to date at the start. `MATTRANSFORM_TAG` in `.env` holds one version, like `MATTRANSFORM_TAG=0.1.42-20270114`; without it you get the latest release.

**Back to the version before:** it does not start with the database of a newer one, so the way back is the backup. Write the old version into `.env` as `MATTRANSFORM_TAG`. When `mattransform.dump` and `data.tar` from before the update lie safely somewhere else, throw
away what is there with `docker compose down -v`, and go on as [on a new computer](#restore-the-whole-machine).

## Two kinds of backups

| | In the app | Of the whole machine |
|---|---|---|
| What is in it | targets, outputs, rules, dictionary, profiles with their newest 20 versions, how long deliveries stay | everything |
| What is not | people, passwords, mail server, address, deliveries with their files, log | nothing is missing |
| Who makes it | MatTransform, every night at 3 o'clock, and you under Settings, Backup | you |
| What it is for | a mistake, another installation | a new computer, a broken disk |

**In the app:** the backups lie in the same volume as everything else, so download one now and then and keep it on another computer. Those of the night and those made before restoring stay for 30 days, and the
newest three always; what you have made by hand stays until you delete it. When one fails, a mail goes out when a mail server is connected. The start page says to every administrator when the last one failed, when a damaged profile is missing in it, and when there
was none for two nights. A night on which the app was off is made up for at the next start. When a backup would become larger than 100 MB it holds fewer versions of each profile, at least the current one, and the start page says that too.

Restoring shows first what is new, different and the same, and changes nothing that is not in the file. Before it does anything it makes a backup of what is there. It never lowers the number of deliveries that stay. The next list of a supplier whose
profile does something else afterwards waits for somebody to look at it. A single profile can be saved as a file on its page and taken over under Profiles, "Profile from a file", also on another installation.

### Backup of the whole machine

Database and files belong together, so stop the app for a moment. For a short time the disk has to hold the files twice.

```
docker compose stop web
docker compose exec -T db pg_dump -U mattransform -Fc -f /tmp/mattransform.dump mattransform
docker compose cp db:/tmp/mattransform.dump mattransform.dump
docker compose exec -T db rm -f /tmp/mattransform.dump
docker compose run --rm -T --no-deps --entrypoint tar web -C /data --exclude=./tmp -cf /data/tmp/data.tar .
docker compose cp web:/data/tmp/data.tar data.tar
docker compose run --rm -T --no-deps --entrypoint rm web -f /data/tmp/data.tar
docker compose start web
```

Keep `mattransform.dump`, `data.tar` and `docker-compose.yml` (with `.env`) somewhere else. `data.tar` holds the keys with which the password of the mail server is encrypted, so keep it like a password.

### Restore the whole machine

On a new computer, in a folder with that `docker-compose.yml` (and `.env`), `mattransform.dump` and `data.tar`. Everybody on the computer has to be allowed to read `data.tar` while you do it (`chmod 644 data.tar` on Linux and macOS): the app is a user of its own there.

```
docker compose create
docker compose up -d --wait db
docker compose cp mattransform.dump db:/tmp/mattransform.dump
docker compose exec -T db pg_restore -U mattransform -d mattransform --clean --if-exists /tmp/mattransform.dump
docker compose exec -T db rm -f /tmp/mattransform.dump
docker compose cp data.tar web:/data/tmp/data.tar
docker compose run --rm -T --no-deps --entrypoint tar web -C /data -xf /data/tmp/data.tar
docker compose run --rm -T --no-deps --entrypoint rm web -f /data/tmp/data.tar
docker compose up -d
```

The app does not start with files that belong to another database; the log says so.

## Behind a reverse proxy

The app speaks HTTP. For HTTPS put a proxy in front of it, and tell the app about both:

```yaml
      MAT_PUBLIC_URL: "https://prices.example.com"
      MATTRANSFORM_TRUSTED_PROXIES: "10.253.130.1"
```

Both belong under `environment` in `docker-compose.yml`. `10.253.130.1` is a proxy on the same machine; otherwise it is the address from which the proxy comes. Name nothing but the proxy.

nginx:

```nginx
server {
    listen 443 ssl;
    server_name prices.example.com;
    # ssl_certificate …
    client_max_body_size 210m;
    location / {
        proxy_pass http://127.0.0.1:7130;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_request_buffering off;
        proxy_read_timeout 300s;
    }
}
```

Caddy:

```
prices.example.com {
    reverse_proxy 127.0.0.1:7130
}
```

When the proxy runs on the same machine, nobody else needs the port: `"127.0.0.1:7130:7130"` in `docker-compose.yml`.

## Limits

| | |
|---|---|
| Price list | 100 MB, JSON 50 MB, 10 files and 200 MB at once |
| Rows | no limit of their own; 50 million cells and 10 minutes for one pass |
| Columns | 16,384 |
| Target | 300 fields, 2,000 words, 50 outputs |
| Backup in the app | 100 MB; before that it holds fewer versions of each profile |
| Free disk | below 500 MB nothing is taken in and no backup is made |
| Memory | `mem_limit: 2g` in the compose file; 200,000 rows need about 450 MB |

How long large lists take stands in [FILES.md](FILES.md#how-long-excel-takes).

## What goes by itself

| | When |
|---|---|
| Finished deliveries with their files | as soon as there are more than the newest 50 of a supplier. The number can be changed under Settings, Backup. What waits for somebody and the lists that the next one is compared with always stay |
| Lists that nobody could read | after 30 days |
| Lines of the log | after one year; the history of a delivery stays as long as the delivery |
| Files that belong to no delivery | set aside after a day, deleted after 30 days, see [FILES.md](FILES.md#files-and-database-belong-together) |

## When something is wrong

- `docker compose logs web` says why the app does not start.
- `http://localhost:7130/api/health` answers `"status":"ok"` when the app reaches its database.
- Under Settings, Log stands what people and the app itself have done, with everything that has failed.
- **The only administrator has forgotten the password** and there is no mail server: this writes a link for a new one to the shell. It works once and for an hour, and the log says that it was made.
  `docker compose exec -T web dotnet MatTransform.Web.dll --password-link ada@example.com`
