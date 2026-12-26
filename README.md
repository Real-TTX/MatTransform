# MatTransform

Price lists and article lists arrive in every shape: CSV with a semicolon, Excel with three title rows, JSON, XML, prices as `1.249,00 €` or `1,249.00`.
MatTransform turns them into your own fields, cleans and checks the values, and writes CSV, JSON or XML the way your shop or till wants it. One of the Mat apps, for your own server.

> **State:** in development. The calculation core `MatTransform.Engine` is here and tested. The web app around it (sign-in, workbench, stored profiles, automatic deliveries) is the next stage;
> until then there is nothing to install.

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
and the 31st of February is no date. Where a file leaves a doubt, the row goes out with a hint. More in [docs/ENGINE.md](docs/ENGINE.md).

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

## Build

.NET 10 SDK.

```powershell
dotnet test MatTransform.slnx
```
