# MatTransform

Price lists and article lists arrive in every shape: CSV with a semicolon, Excel with three title rows, JSON, XML, prices as `1.249,00 €` or `1,249.00`.
MatTransform turns them into your own fields, cleans and checks the values, and writes CSV, JSON or XML the way your shop or till wants it. One of the Mat apps, for your own server.

![The start page: drop a price list, see what waits for you and what has gone out](docs/images/start.webp)

- **Bring a list and name the supplier once.** MatTransform proposes which column is which field.
- **See what happens.** Every value shows its way from the cell to the result. An error comes with the button that solves it.
- **The next list goes out by itself**, as long as it is like the last one. With half of the articles, other prices or a new kind of error it waits and says why.
- **Files the way you need them:** your own names, order, decimal sign and encoding, as CSV, JSON or XML, inside your own template if you like.
- **Nothing gets lost.** Every version of a profile can be compared and restored, and every night there is a backup.
- **For a team:** four roles, a second factor, a log of who did what. German and English, light and dark, on the computer and on the phone.

| Columns become fields | What waits, and why |
| --- | --- |
| ![A column on its way into a field, with its steps and the values before and after](docs/images/workbench.webp) | ![A delivery that waits because half of the articles are missing](docs/images/check.webp) |

## Run

You need Docker with Compose and nothing else. Put [`docker-compose.yml`](docker-compose.yml) into a folder of its own and start it there:

```
docker compose up -d
```

Open http://localhost:7130 and register: the first account is the administrator. If strangers can reach the address, write
`MATTRANSFORM_ADMIN_PASSWORD='…'` into a file `.env` beside it before the first start, then nobody can register. All other variables belong under `environment` in `docker-compose.yml`.

| Variable | What for |
| --- | --- |
| `ConnectionStrings__Default` | the PostgreSQL database; `docker-compose.yml` brings one along |
| `TimeZone` | the clock of the pages, `Europe/Berlin` when it is not set |
| `MATTRANSFORM_ADMIN_PASSWORD` | makes the administrator at the first start, at least 10 characters |
| `MATTRANSFORM_ADMIN_EMAIL` | the address of that administrator, `admin@mattransform.local` when it is not set |
| `MAT_PUBLIC_URL` | how people open the app, like `https://prices.example.com`; links in mails begin with it |
| `MATSMTP_HOST`, `MATSMTP_PORT` | the mail server; the port is `2025` when it is not set |
| `MATSMTP_FROM` | the address the mails come from, needed with `MATSMTP_HOST` |
| `MATSMTP_USERNAME`, `MATSMTP_PASSWORD` | the sign-in there, when it needs one |
| `MATSMTP_TLS` | `none`, `starttls` or `tls`; when it is not set, mails travel encrypted if the server offers it |
| `MATTRANSFORM_TRUSTED_PROXIES` | addresses or networks of the reverse proxy, separated by commas, like `172.18.0.2` or `172.18.0.0/16`; nobody when it is not set |

Behind a reverse proxy set `MATTRANSFORM_TRUSTED_PROXIES`, and let the proxy send `X-Forwarded-For` and `X-Forwarded-Proto`. Without it everybody seems to come from the address of the proxy: they
share one limit for wrong passwords, and the cookies do not know of HTTPS. Name nothing but the proxy: whoever comes from an address in this list is believed about where a request comes from.

An upload may be 200 MB large, so a proxy with a limit of its own has to let that through (nginx: `client_max_body_size 210m`). What else happens to a file stands in [docs/FILES.md](docs/FILES.md).

Address and mail server can also be entered in the app, under Settings. What a variable says counts more and is only shown there. Without a mail server everything works too: an invitation or a new password is
then a link that an administrator hands over.

Updates, backups of the whole machine, a reverse proxy and all limits: [docs/OPERATING.md](docs/OPERATING.md).

## What the engine does

- **Read:** CSV and TXT, XLS, XLSX and XLSB, JSON, XML. Delimiter, encoding, sheet, header row, the list inside a JSON or XML file, and the way every column writes numbers and dates are
  recognised; each of them can be fixed by hand. Files are read row by row; only JSON is held in memory.
- **Map:** suggestions from a dictionary with wildcards (`Art*Nr*`) and from similar names. Only when there is a reason: what nobody can know stays open.
- **Clean:** steps from trimming blanks to word lists, calculations, dates and replacements from another column. Saved rules are shared by several profiles. For every value the way from the
  cell to the result can be shown, step by step.
- **Sort out:** leave rows out, keep only some, one row per number, fill empty cells from above, sort price tiers, report what looks wrong.
- **Check:** required fields, whole numbers, money, dates, yes or no, EAN with its check digit, limits. A row with an error is held back and all others go on. Findings are grouped by cause.
- **Write:** CSV, JSON and XML with your own names, order, decimal sign, date pattern and encoding, inside your own JSON or XML template if you like.

Values are never bent to fit. `1.234` in a German column is one thousand two hundred and thirty-four, `12.50` in the same column is reported and not multiplied by a hundred,
and the 31st of February is no date. Where a file leaves a doubt, the row goes out with a note. More in [docs/ENGINE.md](docs/ENGINE.md).

## Use it

```csharp
using var file = File.OpenRead("prices.xlsx");
using var table = SourceTable.Open(file, "prices.xlsx");

TargetField[] fields =
[
    new("nr", "Article number", "sku", FieldType.Text) { Required = true },
    new("price", "Price", "price_net", FieldType.Money) { Minimum = 0.01m },
];
var profile = new Profile
{
    RowRules = [new DropWhen(new Condition("Artikel-Nr.", Comparison.IsEmpty))],
    Fields =
    [
        new("nr", "Artikel-Nr."),
        new("price", "Händlerpreis") { Steps = [new RemoveText("€"), new RoundTo(2)] },
    ],
};

var run = new Transformation(table, fields, profile);
var report = new RunReport();
using var target = File.Create("shop.csv");
OutputWriter.Write(target, new Output("Shop", new CsvFormat()) { AllOtherFields = true }, fields, run.Rows(report));

Console.WriteLine($"{report.Good} rows written, {report.HeldBack} held back");
```

## Develop

.NET 10 SDK and a PostgreSQL 17.

```bash
dotnet build MatTransform.slnx

ConnectionStrings__Default="Host=localhost;Port=5432;Database=mattransform;Username=postgres;Password=…" ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_HTTP_PORTS=7130 \
  dotnet run --project src/MatTransform.Web --no-launch-profile

MATTRANSFORM_TEST_DB="Host=localhost;Port=5432;Username=postgres;Password=…" dotnet test MatTransform.slnx
```

The app makes its database and brings it up to date at the start. With `Mail__Folder=mails` every mail becomes a file in that folder and nothing is sent. Without `MATTRANSFORM_TEST_DB` the tests that need a database are skipped. `tests/e2e/flow.js` walks through the app in a headless browser, see the
head of the file. `docker compose -f docker-compose.dev.yml up -d --build` starts the image of this folder on port 7131.

| Folder | What |
| --- | --- |
| `src/MatTransform.Engine` | reads, calculates, checks and writes; knows nothing of the app |
| `src/MatTransform.Core` | models, rights, limits, texts |
| `src/MatTransform.Infrastructure` | the services and the database |
| `src/MatTransform.Web` | the pages; no database access |
| `lib/MatUi` | the toolkit of the Mat apps, a copy of the tag matui-v0.22.0 of MatDesign; never edited here, refreshed with `scripts/update-matui.sh` |
| `tests` | the engine, the app (rules, services, pages, structure) and the walk in the browser |
