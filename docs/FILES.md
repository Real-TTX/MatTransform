# Files of suppliers

What happens to a price list between the upload and the page that shows its columns, and why.

## The way of a file

1. `/import` takes up to 10 files of 100 MB each, 200 MB together. The web server puts the request into `/data/tmp`, `FileStore` copies each file, counts it and takes its SHA-256. When there is not enough
   room on the disk, the request is refused before it is read.
2. A `Delivery` in the state `Reading` and a job `read` are written in one transaction. The file lies at `/data/files/{number / 1000}/{number}/original`; the name somebody has given it is only shown.
3. `ReadHandler` opens the file once from start to end, always with `ReadOptions.Automatic`, and writes down the kind, the number of rows, and the first 1,000 columns with three samples each (`FoundList`).
   A sample keeps its kind, and each person sees numbers and dates in their own way. Values inside a value of JSON or XML have columns of their own ("price / net", see `ENGINE.md`).
   `FoundList.List` is the sheet or the path of the list in JSON and XML. It belongs into `Profile.Reading.List`, otherwise the next file of the same supplier may be read at another place.
   `FoundList.Others` names the sheets and lists that are not read (`OtherLists`). The pages say so until somebody has chosen the right one in the workbench; from then on it is only mentioned, as long as the
   file brings none that this person has not seen (`ProfileContent.KnownLists`).
4. Whoever has imported one file goes on to `/import/{id}`, gives the supplier a name and gets a draft of a profile (`ProfileStart`). A supplier has one profile: the name is unique without regard to case (`NameKey`). The delivery is `Drafting` from then on, and deleting it deletes the draft too.
   The workbench opens the file through `OpenFiles` and keeps up to 5,000 rows of it in memory (`KeptRows`); `Counter` goes through all rows once per change and stops as soon as there is a newer one.
5. Saving turns the draft into a `SupplierProfile` with a `ProfileVersion` (`ProfileSaver`) and sends the list on, see the next part. The next list of the supplier is recognised, see
   [below](#the-next-list-of-a-supplier). When it is not, `/import/{id}` proposes the profile of which more than half of the columns are there. When two fit equally well the name of the file decides, and when it does not, nobody is proposed. Names that MatTransform has made up for columns without
   one (`MadeUpName`) count for nothing. A wrong choice can be replaced by another profile (`OrderService.ChooseAsync`, `OtherProfile`); only the choice changes something, looking does not, and files that have gone out stay until others are there.
   What the wrong list has taught the supplier is taken back, see [below](#what-a-list-has-taught).
6. What cannot be read becomes `Unreadable` with a `FileTrouble`, which has a heading and a way out. What went wrong for another reason becomes `Failed` and can be tried again.

## The way out

A job `run` (`RunHandler`) takes the list through the current version of its profile. It does one of two things (`RunOrder`):

- **Judge** goes through all rows once and counts them. The delivery waits in `Check` with the numbers, the findings, the first articles (`ResultSample`) and what speaks against it (`RunJudge`). A missing
  column, a rule that is gone, an output that cannot work and a list without a good row block: then there is no button. A price that is missing in an article (`GoodRows`) and letters that a file cannot hold are
  notes, and the articles go out all the same. When nobody has mapped a price, only the first one of the target that stands in a file is worth a note: many suppliers name no list price.
- **Write** goes through all rows once for each output that was chosen and writes the files. Files of the other outputs stay, with the date on which they were written.

Both write the rows that stay out into a table, "Falkner 2027-02-01 Rows with an error.csv" in the language of whoever has asked for it: the row number that Excel shows, the reason and the cells as they stand in
the list. The first 100 of them stand in the run too (`HeldRows`), for the page `/deliveries/{id}/rows`.

Whoever exports something has seen a result, and the job must give exactly that one. So the order carries a fingerprint of everything that was calculated with (`RunInput.Seen`: profile, fields, words, rules,
outputs, time zone). When it is another one by then, nothing is written: the delivery goes back to `Check` with the new numbers and says so. A delivery that has gone out already stays `Done` with its files when
the new attempt is blocked, and says why. A new version of a profile has every list calculated again that waits for somebody.

Every row is counted once: rows read = rows exported + rows held back + rows that a rule leaves out.

The files are written to `/data/tmp`, written down to the disk itself and moved to the original under a random name. Only then one transaction gives the delivery its run, its files and its state, and the
old files go after that. So a program that dies on the way changes nothing: the old files can still be downloaded, the next program begins anew. Each half file carries the number of its job and of the attempt in its name, so what a dead
attempt has left behind goes at the next start, or as soon as the job begins anew, and nobody touches what a running one writes. A job that has lost its program twice becomes `TooLargeForServer`.

Of each delivery the newest run stays, and the one whose files were written last. The name under which a file is downloaded comes from the output (`OutputNames`). Where two
outputs of a profile would get the same one, their own names go in: `prices Webshop.csv` and `prices Marketplace.csv`. When there are several, one ZIP brings all that are still there (`FilePack`); it is written while it is sent and never lies on the disk.

A text that a spreadsheet would run as a formula gets a `'` in front of it in CSV files, unless the output says otherwise, and always in the table of the rows that stay out. A number like `-12,50` stays one. The page says how many cells that were.

## The next list of a supplier

A list goes out without anybody looking at it only when all of this is true. In every other case it waits in `Check` and says why.

1. **It is recognised** (`ImportMatcher`). The columns of the last list that went out are known (`SupplierProfile.KnownColumns`). At least four names have to be there, one of them may be missing, or one in ten, and at least half of
   the names of the new list have to be known. When that is true for two suppliers the name of the file decides, without its numbers. When it does not, somebody chooses. A list that a person has brought to a supplier who was not recognised (`Delivery.IsByHand`) always waits, also after an answer.
2. **It is the first calculation**, or the one after an answer about a missing column. Whatever somebody has calculated by hand waits.
3. **There is a list to compare with**: the last one that has gone out with this profile and still belongs to it.
4. **It is the newest one** (`ListOrder`), see below.
5. **Nothing is strange** (`RunCompare`), see below.
6. **The profile does not say "always ask first"**. Profiles from before this was possible do.
7. **No restore has changed what the profile does** (`SupplierProfile.AskNext`): itself, its target, an output or a saved rule. A restore can bring a mistake back that somebody has corrected, and then the list looks exactly like the last one. The mark goes when
   a person lets a list go out with the version that holds now.

### What is compared

Articles are compared one by one, and one or two of them may always be an exception. A run keeps the 1,000 articles whose numbers have the smallest hash (`ArticleSampler`, `StableHash`), so each month
brings the same ones, wherever they stand in the list. What tells articles apart is found in the list (`ArticleKey`): a field that is different in nearly every row, or the number of the article together with the
next field that tells variants apart. When there is none, every list waits, and the profile says so.

| Subject | A list waits when |
|---|---|
| Articles | fewer than half of the known ones are there, or known numbers belong to other articles all of a sudden |
| | one in ten has a new number: the same name or EAN stands under another one, or its leading zeros are gone |
| Rows | there are less than 80 % of the last time, or more than three times as many |
| | numbers stand in the list twice that did not, or many more rows stay out |
| | there is a kind of error or hint that the last list did not have, or one stands in far more rows; blanks around a text are never the reason |
| Prices | they are 10 % higher or lower in the middle, or the unit or currency in the cells is another one |
| | one in a hundred is more than three times as high or low, or three articles are more than twenty times |
| | a single one is eight times as high or low, as long as all articles were compared, so up to about 1,000 |
| | one in ten, and more than two, has moved by the same step of more than 15 % (up to 0.5 % apart, prices from 2.00 on): one group is gross now, or for two pieces |
| | one in five is a quarter dearer or a fifth cheaper, from 300 compared articles on: in a short list a few offers are that many |
| | ten or more new articles, a tenth of the list, cost ten times as much as the known ones or a tenth, each in the middle |
| Other fields | half of the articles have another value, unless the field is one that always changes |
| | all articles have the same value, and there were four or more |
| | umlauts are broken ("KÃ¼bel", "K?bel") in more articles than before |
| | a field is empty in many more articles, or was empty in more than 80 % and is filled in more than half |
| Dates | one day stands in all articles, and it is an earlier one than last time. A later one is what everybody expects |
| | one day stands in all articles, and it is more than a year away, like 2072 instead of 2027. When the last list had such a day too, like "valid until 2099", it is no news. The first list of a supplier says it too, on the page on which it waits |
| Profile | the profile, its target or a saved rule does something else. A new field of the target that the profile does not fill is nothing of that kind |

**A field that always changes** (`FieldLevel.Always`), like a stock, waits once. It is one from the list on in which half of the articles have another value, and stays one as long as it is a quarter. The name and the EAN never are, and a list with the
articles and prices of the last one leaves the memory as it was.

**The reasons** name the field, the numbers and, where that helps, an article that a person can look up. At most five differences are shown, the gravest first (`CheckReason.Rank`), of at most three fields; when several prices have the same trouble the first one
says it, and the others are counted.

What none of this sees: an error in fewer articles than the table names, a list that loses less than a fifth of its rows every month, and prices that are wrong by less than 10 %.

### Which list is newer

Article by article an old list looks like any other. So a list waits when

- the same file has gone out before and is not the last one,
- its articles and prices are those of an earlier list and not of the last one, whatever the file is called now and whatever else stands in it (`DeliveryRun.Prices`, a sum over all rows, so their order does not matter),
- it came in one import with another list of the same supplier (`Delivery.Import`). The first one goes its way, and a person says whether the second one is newer.

Before the files are stored the job holds the delivery and the profile and looks once more: when the version, the target, a rule or the last list is another one by now, it begins anew. Two lists at once are
compared one after the other.

When a column is missing that the profile needs, the list is not calculated. It becomes a `Question`, with the column that looks most like it. "From now on" is learned when the files go out, not before: as a new version of
the profile and a word of the target. Until then an answer lives with the list: it stays when somebody saves another version in which the column is still missing and does the same (`ColumnAnswers.For`), and the workbench
begins with it. When the answer has made a strange list of it, it waits like any other.

A file that has gone out is never replaced by itself. When the profile has changed since then the page offers to calculate it anew; the old files stay until somebody exports the new ones or keeps the old.

### What a list has taught

A list that goes out teaches the profile its columns, and an answer "from now on" a version and a word (`Learning`). The version carries the number of the delivery, and so does the word (`WordRow.Delivery`), as long as it is as it was learned: whoever
changes the word makes it their own.

When a list is given to another supplier, or the last one is deleted, all of that is taken back (`Unlearning`), whichever list goes first. The profile goes back to the newest version that a person has made, or that a list has gone out with which stays, as a new version. The
words of the lists that are gone go with the columns that the profile does not read any more. When somebody has saved another version on top, that one stays, and the page says so with a link to the profile.

## Files and database belong together

At the first start the database gets a number (`Setting.Installation`), and the same number stands in `/data/installation`. When the two differ the app does not start: with another database all files would look
left over, and new deliveries would get the numbers of old ones. The log says what to do.

A delivery whose files are gone from the disk stays in the list and says so; the original and the files are not offered then.

A backup of the database that is older than the files fits, but does not know the youngest of them. They are not deleted: after a day, or when a new delivery gets the same number, a file moves to
`/data/left/{number}-{time}` and stays there for 30 days. The log says how many moved. To bring one back, move its folder to `/data/files/{number / 1000}/{number}`.

## How long a delivery stays

Of each supplier the newest 50 finished deliveries stay with their files; the number can be chosen under Settings, Backup. `DeliveryClearer` deletes the others once an hour, 200 in one transaction, the rows first and
the files after them, so a program that dies on the way leaves files without a row, and those are set aside as above. It never takes

- a delivery that waits for somebody, or is being read or calculated,
- the last two that the profile of the supplier has written: the next list is compared with the last one, and with the one before when the last one is taken away,
- one whose newest result has not gone out,
- one with which somebody is changing a profile at the moment.

"This file has gone out before" and "these prices have gone out before" need the two fingerprints of the list and the day. They stay in `PastList`, some 100 bytes for each list, until the profile is deleted. A list that nobody could read goes after 30 days.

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
| Time | 10 minutes for one pass over all rows | `Limits.RunSeconds`, `Calculation` |
| One regular expression | 2 seconds | first line of `Program.cs` |

One stray cell at the far right makes every row of a sheet 16,384 cells wide. Above 1,000 columns `RowWidths` looks into the XML first how far each row really reaches.

`RunGate` has one place for the jobs and one for people. A heavy file (CSV, JSON or XML above 30 MB, a workbook above 300 MB unpacked) takes both, and open files that nobody uses are closed first.

`OpenFiles` keeps files open for somebody who works with them: at most 10, JSON among them at most 100 MB together, and ten minutes after the last use. It only takes files that the job has read before.

## How long Excel takes

`MATTRANSFORM_SPEED=1 dotnet test tests/MatTransform.Tests -c Release --filter "FullyQualifiedName~.Speed." --logger "console;verbosity=detailed"` measures it with made workbooks of 20 columns. On a developer's
computer that had other work to do as well, with the heap limited to 512 MB:

| Rows | File | Opening | One more pass | The first ten rows | Memory of the process |
|---|---|---|---|---|---|
| 50,000 | 9 MB | 1.0 s | 0.6 s | 0.3 s | |
| 200,000 | 36 MB | 5.1 s | 3.1 s | 1.1 s | 216 MB |

A pass over 50,000 rows stays far below two seconds. So the rows of a workbook are read again from the file each time and are not kept in memory. Even the first ten rows cost something, because the list of texts
is read before them.

## How long exporting takes

The same command measures 200,000 rows with 20 columns into the three files of the sample target (CSV, JSON and XML, 211 MB together), on the same computer and with the test beside it:

| File | All three files | Memory of the process |
|---|---|---|
| CSV | 9 s | 418 MB |
| XLSX | 14 s | 418 MB |

Three rules for rows (leave out, one row per number, report a price that is too high) make it 17 s and 25 s.

The next list of a known supplier is judged before anything is written, which takes one more pass:

| File | Read and recognised | Judged and all three files | Memory of the process |
|---|---|---|---|
| CSV | 0.6 s | 13 s | 426 MB |
| XLSX | 4.0 s | 25 s | 327 MB |

The articles that are kept for the comparison with the next list take 57 KB of the database for such a list. They are never more than about 1,000, however long the list is.

A busy disk adds to it: every file is on the disk for good before the delivery says that it is done. With all processors busy the times have doubled.

## How long the night takes

| | Time | Memory of the process |
|---|---|---|
| Backup of 300 profiles with 20 versions each, 28 MB | 4 s, once 12 s on a busy computer | 450 MB |
| Looking at it and restoring it into an empty installation | 6 s | the same |
| 5,000 deliveries of one supplier, until 50 are left | 4 s | 208 MB |
