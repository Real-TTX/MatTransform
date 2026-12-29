# How the engine decides

What it recognises, what it reports and what it leaves to the user. Every rule here has a test, except for what only concerns XLS and XLSB.

## Reading

`SourceTable.Open` reads the file once from start to end, finds everything out and then gives the rows as often as they are needed.

| | |
| --- | --- |
| Kind | By the content first: an `.xls` that is really a CSV is read as one, and so is JSON in a `.txt` or an `.xml`. PDF, pictures, web pages, ZIP files without a workbook and the XML format of Excel 2003 are refused; `ReadException.Detail` says which of them it is, and `Line` where a damaged JSON or XML breaks off. |
| Delimiter | `;` tab `\|` `,`: the one that cuts most of the first 50 lines, the header among them, without going through a text in quotes. Next to another delimiter a comma between two digits or in a sentence does not count, and neither does the `;` of `&uuml;`. A line `sep=;` decides. |
| Encoding | Byte order mark, else UTF-8, else Windows-1252. A UTF-8 file with fewer damaged characters than whole ones stays UTF-8. `DamagedCharacters` counts what is no character in the encoding, in Windows-1252 too: many of them are a file from DOS, whose code pages are not known. UTF-16 also without a mark. |
| Quotes | Doubled quotes and line breaks inside quotes. A quote without a partner (`Rohr 1/2" lang`, `"Rohr 1/2""`) is just a character and does not take the rows below it along. The best witness for a row is its first cell: next to `A1` and `A2` a line with `A3` is an article, and one with `ab 10` belongs to the text. When the first column holds names, the numbers and the count of the cells decide. `="00042"` is 00042. A line that Excel has put into quotes as a whole is a row, also when all lines are like that and hold the same number of cells. |
| Header | A row with words that everybody writes above columns, Nr, Bezeichnung, Preis, price, or with words above numbers and article numbers. As soon as a table stands below it, it is the header: another one further down belongs to the next page or the next table and is a row like any other. Only below a single row and a header without a price, `Lieferant;Datum` above `Falkner;01.01.2027`, a better one still wins. Sizes, years and quantities may be names when they rise from left to right and the numbers below them do not. `1+`, `€`, `%` and `Tagespreis` are names beside other names, and so is `OE-Nr. 1` above `1K0 615 301`, because the two do not look alike. A row with an EAN, or one that begins like the articles below it, is never a header. When a list starts with articles, a header further down does not count. When nothing decides, the first row is the header. |
| Names | `Column 1` without a header, `Empty1` for a column without a name, `Preis_2` for the second one of the same name. Capital and small letters are the same. |
| Left out | Empty rows, and columns with neither a name nor a value. `Start` still has them, and `SourceColumn.Place` says where a column stands there. |
| Too many cells | A line of a CSV with more cells than the header is `TooManyCells` and held back when its values have moved: from some column on all of them fit better one place further to the left, or a number stands behind the last column. No rule looks at it. A note behind the last column, empty cells and a price without cents do no harm, unless no column holds numbers that would show the difference. When most lines are longer, the header lacks a name and the usual length counts. In a comma list they may also be longer because the comma has cut prices: `12` and `50` side by side. That is so when the values fit the names better with the two put together again, and then these lines are held back until the user confirms the delimiter. |
| Too few cells | A line that ends before the last price of the others, or that lacks a cell and has no price, has the hint `TooFewCells`, unless many are that short. When the lines below begin like a text and hold the rest of the row, with a number where the others have one, all of them are one row, with the same hint. |
| JSON, XML | The list with the articles. Tiers, variants and pictures belong to their article; a category gives way to the articles in it. A single article is one row. Paths skip the lists on the way: `shops/items` is all items of all shops. |

Row numbers are the ones a person sees in the file or at the edge of the sheet.

No file can hold the reader up with what stands in front: blank lines before the first element and blanks in a cell are passed once and never tried again.

**Excel.** The first visible sheet with content. Numbers, dates and yes or no keep their kind. Two formats make another value: zeros (`00000`, `"F-"0000`) give the code the sheet shows,
and percent gives `19%` instead of 0.19. Colours, languages and conditions in a format change nothing about that. A percent cell is a text only for text fields; behind a number field it is 19,
whatever way the column writes numbers, and it does not vote on that way.

`#N/A` and every other error are `CellError`, a formula nobody has calculated is `NotCalculated`; neither is an empty cell. A formula whose result is an empty text is one. A number that a
program has written with a comma is a `CellError` too, because Excel cannot read it either. In XLS and XLSB files formulas without a result look like empty cells.

A merged cell counts for all its rows. A row with nothing else in it is left out, so an article in one tall cell comes once. When the number of the article itself comes down from the row above,
the row has the hint `RepeatedNumber`: it may be a variant, or the second line of the text. The number of a group, a supplier or the customs has none. Names merged over two rows count for
the header only. When the second row has names of its own below a merged one, S, M and L below Preis, it is the header. A row with nothing but `€` and `kg` beside the merged names belongs
to the header, and `netto` below Preis makes the name `Preis netto`. Across columns nothing is filled: a price merged over the columns S, M and L stands in S, with the hint `MergedAcross`.

**The list in JSON and XML.** An article has a price and says which one it is, by a number or a name. Objects inside of it count as its own values, `price/net` is a price. An entry with
both is an article, and all lists in it belong to it. An entry without a price gives way to the articles inside of it. Tiers have a price but no number or name that differs within the
entry around them, so they are the price of that one. The same articles may come again in the next group or store. What is called prices or tiers, or stands in what is surely an
article, needs an article number of its own to be more than that: the code of a group of customers, a currency or a status is none. But the number and the name of what comes only once,
or is called price list, customer or category, may be those of the whole list. In `{"id":7,"name":"Händler","prices":[...]}` the prices are articles as soon as they have a number or a
name that is not the same in all of them, unless the entry around them has an article number or a price itself. An id beside a quantity does not, because tiers have one too. An object
in an entry with a number and a name is a part of it when it is not called article. `material` is a number when every value has a digit, and else what an article is made of. Without a
price anywhere a list needs numbers of its own, or names and 50 entries for each of the outer ones, to be more than a part of something. Of lists beside each other the one with articles
counts, then one with numbers of its own, then the one with the most values.
An object that occurs only once is an article like any other and is in `Lists` as well.

The choice depends on what is in the file, and the next one may hold less. So a profile for JSON and XML should keep the list it was made with in `Reading.List`: when that one is missing,
the file is refused with `ListMissing` and nothing else goes out in its place. The lists the file has instead stand in `ReadException.Lists`, also when the chosen one is `TooWide`.

Whoever opens a file can say how many cells it may have (`mostCells`, else `TooManyCells`) and break the reading off with a token. `SourceTable.Stop` takes another one later. It is asked with every row, also
with the empty ones.

**Values inside.** What stands in an object, a list or an element has columns of its own: `title / de`, `pricing / net`, `tiers / price` and `tiers_2 / price`. A list with more than 50 columns, or an
object with more than 250, stays whole. No field takes a whole object or list: it is `ValuesInside`, and an empty one is an empty cell. In XML an element with `<b>`, `<p>` or words between its tags
is one text.

**JSON.** A name that occurs twice in one object gives two columns, `price` and `price_2`.

**XML.** `@id` is an attribute of the row, `price@currency` one of a value, `image_2` the second image. When elements of the same name occur in one row, the attribute that tells them apart is
part of the name: `price (net)` and `price (gross)`. That is the one that says what the element is (name, type, language, currency), else one with a few values that come again and again,
else all together: `price (net, 10)`. It never is a price, a stock or the name of a file. An element without it keeps the bare name, and so does one with a value of more than 60 characters
or beyond the 200 most frequent ones. The same kind twice in a row is `price (net)_2`. A column never holds two kinds of price. `<flag type="new"/>` is `new` in the column `flag (new)`.

The prefix is part of the name when it occurs in two namespaces. Texts with tags come without namespaces. The encoding in the first line counts only where the bytes leave a choice, and a
euro sign of Windows in an ISO-8859 file shows that it is none. External files and entities are never followed.

## Numbers and dates

Each column decides for itself whether it writes `1.249,50` or `1,249.50`, `05/04` for April or May. What stands around the number does not matter: `12,50 €/Stk.` A column that proves nothing
follows the others: first the ones behind number and date fields, then the ones that hold prices by their name, by a currency or by numbers like `1.249,50`, whether somebody uses them or not.
When those say nothing, the other unused columns decide, and columns behind texts when they have a comma. But that is no proof, because 4711.01 is an article number and 12,45 are two
categories: the hint stays. Columns with the name of a number, an id, a group or a size (Nr., SKU, Warengruppe, Größe) are only asked when a number field takes them. When nothing says
anything, German for CSV and Excel, English for JSON and XML, and the day first. `ColumnStyle` says when a column is mixed or unsure. A profile can fix both.

Nobody has one and a quarter pieces. So behind a field for whole numbers `1.250` and `1,250` are both 1250, with the hint `NumberUnsure`, unless the file proves something else or a step
calculates with the number. When most of these numbers end in 000 nothing changes, because many programs write five pieces as `5.000`.

Within a style reading is strict. A number in the other style is `EnglishNumber` or `GermanNumber`, not a guess; 0.125 is never 125. A value that would be another one in the other style
goes out with the hint `NumberUnsure` or `DateUnsure` when the column does not prove its style beyond doubt. A `1.450` beside 99.90, or beside 99.9 and 49.95, is such a doubt.
Numbers are decimals, and half a cent goes away from zero. A price that loses places has the hint `Rounded`, beside any doubt about it, unless a step has calculated it or rounded it to cents.
A price that would become 0 is `RoundsToZero`, also when a step has rounded it.

Months may have a German or English name (`5. April 2026`, `05-Apr-26`), and times may have AM and PM. Years with two digits are 1950 to 2049; 31.12.99 is the last day of 2099, because it
means "for ever". A time with a zone of its own is taken as it stands, with the hint `TimeZoneIgnored`, until `Profile.TimeZone` says where the user is. Midnight is how programs write a day
without a time: it has no hint, and in a date field it is the day it names in every zone.

Values typed into a step or a condition may be written either way: `12,5` and `12.5` are the same there, and `01.02.2027` finds `1.2.27` and every time on that day. Only `1.250` is always
one thousand two hundred and fifty, and `1,250` one and a quarter. `0` finds `0,00 €` and `0 Stk`, and `19` finds `19 %`. Whether `10` means `10 m` as well nobody knows: a step leaves the value
alone, and a rule leaves the row where it is, with the hint `NotComparable`. A code is only the same as itself: `00042` is not 42, and `100.1` is not `100.10` unless the column is behind a
number field.

`FirstNumber` takes the number with its sign and its groups: `1 250,50 €`, `12,50- €`, `($12.50)`, `$.99`. Brackets are a minus only around an amount that is the whole cell. `1 250 PLN`
is one number; `10 500 ml` may be two and is `NumberUnclear`. Conditions and the style of a column find the number in the same way. The unit is gone after this step, so a price with
another currency than most in the column, or for another number of pieces (`95,00 €/100 Stk` among `12,50 €/Stk`), has the hint `OtherUnit`. `€/m` among `€/Stk` has none, and neither
has a price that does not say what it is for.

Behind a number field `RemoveText` and `ReplaceText` never take the sign in front of the cents away: 14.90 does not become 1490, in a German column it is `EnglishNumber`. Nor does a sign
between groups become the one in front of the cents. Behind texts and EANs both do what they say, and 4711.01 becomes 471101. `ReplaceText` of the comma in a German column by a point
changes the style of the value with it, so 1,250 stays one and a quarter. The same goes for the point in an English one.

## Suggestions

The dictionary first, in its order, then similar names, also the technical ones. In a pattern `EK*` each part has to stand at the start of a word; only with a `*` in front it may stand
anywhere. Whole words come before parts of words, then the name with fewer words, then `Bezeichnung 1` before `Bezeichnung 2`. Similar means: the same words in another order, one more word
that changes nothing (netto, Artikel, cm), or one typo in a word of at least eight letters, for a wrong letter eleven. A unit behind a price does change it (Preis/kg), and so does the order
around unit, pro and je: a price unit is no unit price. Names with different signs, % and €, never belong together. When two columns are equally close, neither is suggested.
Beside a discount a price without the word `netto` is not suggested for the net one. A value of the first of several variants (`variants / ean`) is not suggested for the article.

## From the cell to the field

1. Rules for rows, in their order, on the columns of the file.
2. For every field: the cell, the shared steps (they skip empty values and know no other column), the steps of the field.
3. The type of the field: required, whole, money with two places, date, yes or no, EAN, limits. A text field leaves numbers and dates what they are, so that the output writes them its way.
4. Rules for the finished rows, in their order, on the fields.

After a problem no further step runs. A blocking problem holds the row back; hints let it go out: a wrong EAN check digit, a line that ends too early, the merged cells, the doubts,
roundings and units above, a text that goes out with blanks at its start or its end (`SpacesAround`), and what a rule reports. A row has all of its hints, not only the first one.

A rule cannot make a row vanish because a value could not be read. Unreadable is not empty, and what cannot be compared (`auf Anfrage` greater than 0, `500 g` less than `1 kg`, `#N/A`)
leaves the row where it is, with the hint `NotComparable`. So does a value in doubt, when its two meanings give two answers: `1.450` less than 5. In a finished row any doubt about the
number or the day is enough. Only a time whose zone is ignored counts as it stands: when a rule leaves a row out by such a time, `TimeZoneIgnored` stands at the rule. Rules that only look for
a text in the cell, "contains" and "starts with", have no such hint.

One row per number: among the finished rows a row with an error does not count, so it cannot push out the good one with the same number. Among the rows of the file nobody knows yet which
row is good, so there every row counts that has a number. `#N/A` is none. A number is taken as it is written: `AB1` and `ab1` are two articles, because some suppliers tell two of them
apart by nothing else. A condition does not look at capital letters.

The order counts. A rule that leaves rows out takes them away from every rule behind it, so when it stands behind `dropRepeated` it can take the one row of a number that has won, and
the article is gone although another row of it was there. In front of it the next row of that number moves up. `RuleCount.Lost` says how many articles a rule has taken like that.

Nothing is filled from a line with too many cells, because nobody knows what stands in the column there. A field that needs one of the empty cells below it is `UnknownAbove`, and the row
is held back, up to the next filled cell.

Tiers are sorted by their quantity, and what comes to another field is checked again for its type and its limits. A tier of 0 pieces for 0,00 is an unused one and goes to the end. When
`dropRepeated` stands right in front of `sortTiers`, the sorting comes first: it can put a row right that would not have counted.

What a profile speaks of and the file or the library does not have is named in `MissingColumns`, `MissingRules` and `MissingFields`. Rules that can do nothing where they stand, or without
a value to compare with, are in `IdleRules`, and shared steps that speak of another column in `IdleSteps`. A rule for rows without its column does nothing, a field with a missing saved rule
is an error in every row.

`Transformation.Rows(rows)` takes some rows of the table as if they were the whole file, for a look at a part of it, and `Rows()` takes the file. With the same rows both give the same, and they
may run in turns. `RunReport.RuleHit` hears of every hit of a rule with the number of the row, and `RunReport.LeftOut` of every row that is left out, with its cells and fields as they were.

Profiles, targets and outputs are stored as JSON through `Profile.Json`. The names in it may come back in any order. A part that has to be there and is missing is a `JsonException`, so
half a step never runs.

## Writing

Settings that cannot work are an `OutputException` before the first byte: a field that is listed and gone, the same technical name twice in JSON or XML, a date pattern with letters that mean
nothing (`YYYY`, `MMMM`), a template without a place for the rows. Other words in a pattern stay: `gültig ab TT.MM.JJJJ`. What a template holds stays, in XML comments and document type
included. In XML the rows follow what is already there; in JSON the list for them has to be empty or null. JSON knows no comments, so those of a template are left out. A CSV may have the
same field in two columns.

With `CsvFormat.GuardFormulas` a text that Excel would run gets a `'` in front: one that begins with `=`, `@`, a tab or a line break, or with `+` or `-` when a letter follows. Numbers and dates never
get one, and neither do `-12,50` and `+49 30 1234` in a text. `GuardedCells` counts them.

`ChangedCharacters` names what the file cannot hold: letters unknown to Windows-1252, and control characters in XML, where a blank takes their place.

## Known limits

- When the first column of a CSV holds names, the lines of a text in quotes in the last column can still look like rows, and a quote without a partner like the beginning of a text.
- In a comma list a price like `12,50` becomes two cells, 12 and 50. Without a header that is only noticed when all lines are like that and one of them has cents like 05 or 00, and with one
  not when the last cell of nearly every line is empty and the name above the 50 may hold numbers.
- Title lines with a name and a number, `Mindestbestellwert;50,00`, look like articles above a table with three columns or fewer when its names are no usual words. Then the list has no header.
- A delimiter too many inside of a text is not noticed when the values fit as well where they have moved to, and only a text is left behind the last column.
- An English CSV with nothing but whole prices is read the German way: `1,250` is 1.25, with the hint `NumberUnsure`. Only fields for whole numbers get it right. `Profile.Numbers` settles it.
- A price for a hundred pieces is only seen behind a slash, `€/100 Stk`. `95,00 € je 100 Stück` has no hint `OtherUnit`, and neither has `€/t` among `€/kg`.
- `DigitsOnly` does what it says in a price as well: 12,50 becomes 1250.
- Sizes look like units in a name, so `Größe M` is suggested for Größe.
- A file with a single article that has a name, but neither an article number nor a price of its own, looks like a price list when its prices have names too: `Händler` and `Endkunde`
  are the articles then.
- When every store or group in a JSON or XML file has only one article, and all of them the same one, the articles look like the prices of the stores.
- JSON with the number of the article as its name, `{"A1": {...}, "A2": {...}}`, is no list but one row with a column for each article.
- When no article in an XML file has two prices, the kind stays beside the price: `price` and `price@type` instead of `price (net)`. `MissingColumns` names the column then.
- The words that make a value a price or a number are German and English, with a few from the neighbours. In other languages the outer list is taken, or the one with the most values.

## Not there yet

C# as a step or rule. It will run in a process of its own without network and files.
