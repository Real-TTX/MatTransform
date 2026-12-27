# Files of suppliers

What happens to a price list between the upload and the page that shows its columns, and why.

## The way of a file

1. `/import` takes up to 10 files of 100 MB each, 200 MB together. The web server puts the request into `/data/tmp`, `FileStore` copies each file, counts it and takes its SHA-256. When there is not enough
   room on the disk, the request is refused before it is read.
2. A `Delivery` in the state `Reading` and a job `read` are written in one transaction. The file lies at `/data/files/{number / 1000}/{number}/original`; the name somebody has given it is only shown.
3. `ReadHandler` opens the file once from start to end, always with `ReadOptions.Automatic`, and writes down the kind, the number of rows, and the first 1,000 columns with three samples each (`FoundList`).
   A sample keeps its kind, and each person sees numbers and dates in their own way. Values inside a value of JSON or XML have columns of their own ("price / net", see `ENGINE.md`).
   `FoundList.List` is the sheet or the path of the list in JSON and XML. It belongs into `Profile.Reading.List`, otherwise the next file of the same supplier may be read at another place.
4. Whoever has imported one file goes on to `/import/{id}`, gives the supplier a name and gets a draft of a profile (`ProfileStart`). A supplier has one profile: the name is unique without regard to case (`NameKey`). The delivery is `Drafting` from then on, and deleting it deletes the draft too.
   The workbench opens the file through `OpenFiles` and keeps up to 5,000 rows of it in memory (`KeptRows`); `Counter` goes through all rows once per change and stops as soon as there is a newer one.
5. What cannot be read becomes `Unreadable` with a `FileTrouble`, which has a heading and a way out. What went wrong for another reason becomes `Failed` and can be tried again.

## Files and database belong together

At the first start the database gets a number (`Setting.Installation`), and the same number stands in `/data/installation`. When the two differ the app does not start: with another database all files would look
left over, and new deliveries would get the numbers of old ones. The log says what to do.

A backup of the database that is older than the files fits, but does not know the youngest of them. They are not deleted: after a day, or when a new delivery gets the same number, a file moves to
`/data/left/{number}-{time}` and stays there for 30 days. The log says how many moved. To bring one back, move its folder to `/data/files/{number / 1000}/{number}`.

## Files that are too much for the server

A file may need more memory than there is, and then the whole program ends. So a file that nobody knows yet is opened in the job and nowhere else. The job survives: the next program takes it over after two
minutes. When that one dies too, the file is `TooLargeForServer` and nobody opens it a third time.

| Limit | Value | Where |
|---|---|---|
| JSON | 50 MB, it lies in memory as a whole | `FileCheck`, before opening |
| Workbook | 1 GB unpacked, 200 MB of it texts and formats, 10,000 parts | `FileCheck`, from the sizes in the ZIP; the relationships say which part is what |
| Columns | 16,384 | engine |
| Name of a column | 2,000 characters | `ReadHandler`, after opening |
| Cells | 50 million | engine, counted while it reads |
| Time | 2 minutes for opening | `SourceTable.Stop`, asked with every row, and `WatchedStream`, asked with every read |
| One regular expression | 2 seconds | first line of `Program.cs` |

One stray cell at the far right makes every row of a sheet 16,384 cells wide. Above 1,000 columns `RowWidths` looks into the XML first how far each row really reaches.

`RunGate` has one place for the jobs and one for people. A heavy file (CSV, JSON or XML above 30 MB, a workbook above 300 MB unpacked) takes both, and open files that nobody uses are closed first.

`OpenFiles` keeps files open for somebody who works with them: at most 10, JSON among them at most 100 MB together, and ten minutes after the last use. It only takes files that the job has read before.

## How long Excel takes

`MATTRANSFORM_SPEED=1 dotnet test tests/MatTransform.Tests -c Release --filter "FullyQualifiedName~Speed" --logger "console;verbosity=detailed"` measures it with made workbooks of 20 columns. On a developer's
computer, with the heap limited to 512 MB:

| Rows | File | Opening | One more pass | The first ten rows | Memory of the process |
|---|---|---|---|---|---|
| 50,000 | 9 MB | 1.0 s | 0.6 s | 0.3 s | |
| 200,000 | 36 MB | 6.3 s | 2.3 s | 0.9 s | 232 MB |

A pass over 50,000 rows stays far below two seconds. So the rows of a workbook are read again from the file each time and are not kept in memory. Even the first ten rows cost something, because the list of texts
is read before them.
