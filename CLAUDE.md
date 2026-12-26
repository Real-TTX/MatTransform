# MatTransform: notes for working in this repository

Turns lists from suppliers (CSV, Excel, JSON, XML) into fields the user defines and writes them as CSV, JSON or XML. **This repository is public**: no names of customers, suppliers or
private projects, neither in code nor in tests, examples or commit messages. The names in the tests are invented.

Code, comments, commit messages and docs are English. What a person reads in the app will be German (with "du"); the engine therefore returns codes (`ProblemCode`, `ReadProblem`,
`OutputProblem`) and never sentences.

## Commands

```powershell
dotnet build MatTransform.slnx     # 0 warnings, warnings are errors
dotnet test MatTransform.slnx      # under a second, no database, no network
```

## Layout

`src/MatTransform.Engine`: no web, no database, one package (ExcelDataReader).

- `Values/`: `Value` (text, number, date, yes or no, error), `Outcome` (value + problem), the strict readers for numbers, dates, yes or no and EAN, `NumberInText` (the one place
  that finds a number in a text), `ColumnStyle`.
- `Reading/`: `SourceTable` is the way in. One `RawReader` per kind; `DelimitedParser` is the CSV parser, `RowShape` tells it a row from a line in a text, `RowLengths` finds lines with
  too many or too few cells (`CutPrices` those where the comma has cut 12,50), `HeaderFinder` looks for the names (`KnownNames` has the words), `ListChoice` for the list in JSON and XML
  (in the tree of `ListNode`, `ValueName` says what a name means), `XmlColumns` names the values of an XML row. `CellScan` finds the cells ExcelDataReader misreads.
  Everything can be read more than once and row by row.
- `Mapping/`: `TargetField`, `Profile` (stored as JSON through `Profile.Json`), `MappingSuggester`, `ColumnName` (names cut into words).
- `Rules/`: `Step` and its kinds, `RowRule` and its kinds, `Condition`, `Comparer` (when two values are the same). A new kind needs a line in the `JsonDerivedType` list and never changes the name of an old one: profiles are stored.
- `Running/`: `Transformation` runs the profile, `RuleRun` takes one row through the rules, `RunReport` counts, `FieldConverter` is the last step of every field.
- `Writing/`: `Output` and its formats, `OutputWriter` is the way in.

## Rules

- A value that does not fit is a problem with a code, never a guess and never an exception. Exceptions are for a file that cannot be read at all and for an output that cannot work.
- Nothing disappears silently: whatever leaves a row, a column or a character out can be counted or is named.
- `NeverAgainTests` holds the mistakes that must not come back. A new one gets its test there first.
- Rows are streamed. Nothing may collect all rows; what a rule has to remember is one value per number.
