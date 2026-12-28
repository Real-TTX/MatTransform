# MatTransform: notes for working in this repository

Turns lists from suppliers (CSV, Excel, JSON, XML) into fields the user defines and writes them as CSV, JSON or XML. **This repository is public**: no names of customers, suppliers or
private projects, neither in code nor in tests, examples or commit messages. The names in the tests are invented.

Code, comments, commit messages and docs are English. What a person reads in the app is German (with "du") or English; the engine therefore returns codes (`ProblemCode`, `ReadProblem`,
`OutputProblem`) and never sentences.

## Commands

```powershell
dotnet build MatTransform.slnx     # 0 warnings, warnings are errors
dotnet test tests/MatTransform.Engine.Tests      # under a second, no database, no network
dotnet test tests/MatTransform.Tests             # the app; with MATTRANSFORM_TEST_DB, else everything with a database is skipped
dotnet tool restore; dotnet ef migrations add <Name> -p src/MatTransform.Infrastructure -s src/MatTransform.Infrastructure
```

- `MATTRANSFORM_TEST_DB` is the connection string of an administrator of a PostgreSQL 17. Every test class gets a database of its own and drops it.
- `MATTRANSFORM_SPEED=1` with `-c Release --filter "FullyQualifiedName~.Speed."` measures how long Excel, a change in the workbench, exporting, a backup and the clearing of old deliveries take; without it these tests are skipped. The other tests run with `FullyQualifiedName!~.Speed.`.
- `tests/e2e/flow.js` walks through the running app on an **empty** database with Playwright's own headless shell, never with an installed browser. The variables stand in its head. It brings its own mail server
  (`smtp.js`), so the app has to run on the same computer.
- The app runs on port 7130, the one of `docker-compose.dev.yml` on 7131. Test account, only on test stacks: `admin@example.com` / `Start12345`.

## The app

```
src/MatTransform.Core              models, rights, limits, texts; knows only the engine, no package
src/MatTransform.Infrastructure    services and database, one folder per subject; AddMatTransform in DependencyInjection
  Accounts/                        sign-in (SignInService, PasswordGate), second factor, forgotten password, sessions, own account, first administrator
  People/ Settings/                the others and their invitations; address, fixed variables, Vault (what is stored encrypted)
  Targets/ Rules/                  targets with fields, words and files, the sample of a new installation; saved rules
  Deliveries/ Files/               what arrives: taking in, reading (ReadHandler), calculating and writing (RunHandler, Calculation), looking after; the files on the disk and open ones (docs/FILES.md)
  Profiles/                        a draft becomes a version of its profile (ProfileSaver); versions (VersionWriter, VersionService), copying (ProfileService) and deleting (ProfileRemover)
  Workbench/                       a draft of a profile field by field: WorkbenchService, DraftStore (changes), Counter (all rows), *Views (what a place shows)
  Backup/                          making (BackupMaker, every night BackupHandler), the folder (BackupStore), restoring (RestoreService, RestoreWriter); the plan and the file itself are in Core/Backup
  Jobs/ Mail/ Log/ Housekeeping/   the queue, mails that go through it, the log, what is deleted by itself (Housekeeper, DeliveryClearer)
  Data/ Migrations/                AppDbContext, DatabaseStarter (the start with its lock), AuditInterceptor (who changed what when)
src/MatTransform.Web
  Program.cs, Infrastructure/      start, middleware, access (PageAccess), session cookie, texts, base classes of the pages (PortalPage, SignInPage, PersonPage)
  Pages/                           start page, SignIn, Account, Import (with the choice of the supplier), Deliveries, Profiles, Workbench, Targets (_LayoutTarget) and Rules, Settings (_LayoutSettings with the tabs), Shared (_Document, _Layout with the menu, _LayoutPublic with a card)
lib/MatUi                          the toolkit, a copy of the tag matui-v0.22.0; scripts/update-matui.sh refreshes it, never edit it
```

- **Layers:** no database and no calculating in `MatTransform.Web`. Pages ask services, services check the rule and the right themselves. `tests/MatTransform.Tests/Structure` holds this and most of the rules below.
- **Access:** every page carries exactly one of `[OpenToAll]`, `[HalfSignedIn]` (between password and code), `[SignedIn]`, `[Needs(Right.…)]`. A new page goes into the table of `AccessTests` and into a `tour` of the walk (`flow.js`, `people.js`, `targets.js`, `deliveries.js`, `workbench.js`, `rules.js`, `output.js`, `known.js`, `backup.js`, `morning.js`).
- **Rules a person may read** are `RuleException`s with the key of a text and the field; `TryAsync` puts them at the form; `OnlyMissing` when something is still to be typed, so that a preview does not scold.
  Somebody else was faster: `ConflictException`. A form keeps what was typed (`keepTyped`), takes over the new version and says that saving overwrites the other change; a sorted list and a page about people show what holds now.
- **Passwords** are only compared in `PasswordGate`: first it compares, which takes long, and only then it holds the row, counts and lets wait. The counts lie in `AccountTries` and not in the account, so that a
  stranger's wrong password changes neither its audit columns nor its version. A code of a second factor has counts of its own.
- **Jobs:** what may fail or take long is a `Job`, written in the same transaction as what caused it. A runner leases it for two minutes and renews the lease; when a process dies, the next one takes the job over.
  A handler may therefore run twice and has to bear it. A mail keeps its message id. A mail that is given up stands in the log with its reason, never only in the log of the program.
- **Files:** a file that nobody has read yet is opened in `ReadHandler` and nowhere else, because one that is too much ends the whole program and only a job survives that. Whatever opens a file later rents it
  from `OpenFiles`. Files that the database does not know are set aside and never deleted at once, and the app does not start with files of another database (`FolderOwner`). The name somebody has given a
  file is shown and never part of a path. It goes out only as a download. Limits stand in `Limits` and are explained in `docs/FILES.md`.
- **Deliveries:** a state gets its look in `DeliveryLook` and says in `DeliveryStates.Waiting` whether it waits for somebody: the menu, the start page and the tab "to check" count these. What happens to a delivery is a
  `LogAction` with its number, which stands in its history with a sentence of its own (`History.*`). A new reason why a file cannot be read is a `FileTrouble` with a heading and a way out.
- **Workbench:** a `ProfileDraft` holds a profile that is not finished, and every change is stored at once (`DraftStore.ChangeAsync`). A form carries the `Revision` it was drawn with; another one by now is a conflict.
  Two quick changes of one person are none, because `js/parts.js` sends one after the other with the newest revision (`data-now`). So a form never names a step by its place, only by its key (`StepKeys`). A change without
  an answer is sent again with `X-Again`; the revision keeps it from being stored twice. What was refused is never shown as if it were stored, and a dialog stays open with what was typed (`data-refused`).
  The rules of an edit are plain functions in `Core/Profiles/ProfileEdit`. `ProfileContent.Touched` names the fields that a person has decided about: only the others get a new proposal when the file is read in another
  way. A page shows the first rows at once (`KeptRows`) and all numbers as soon as `Counter` has them; `Counter` and `BenchMemory` are caches and may be empty at any time.
  Rows keep their order while somebody works on a field, so nothing jumps when an error is solved.
- **Solutions:** a button that solves an error (`Solutions`) works with one click and never touches a row that it did not name. It is only there when `SolutionTrial` has run it over the rows that are here, and it is only
  stored when `SolveAsync` has compared every row of the file before and after it with the same `SolutionCheck`. Else nothing changes, the page says why (`Solve.Fault.*`) and shows the way to the form.
  What the person still has to fill in opens its form and promises nothing (`Advice.Solves`).
- **Undo** takes back exactly the last change (`DraftStore.UndoAsync`), wherever it was made, and refuses when something else was changed since then, or when the program has been started anew and does not know any more. `BenchMemory` holds one step for each draft, no history. A note that goes by itself (`Said`) carries the button.
- **Rules for whole rows** work on the file (`RuleStage.Rows`) or on the finished articles (`RuleStage.Result`); `RowCatalog` says which kinds a stage has, `RuleEdit` changes them, `RowRuleInput` is their form. What a rule does is counted by the
  run itself and never by a second reading of the rule (`RuleHits`, `RunReport.LeftOut`); a number stands on the page only when all rows are counted. A rule that lacks its column, its field or its saved rule is a `RuleLack`: it is named, and nothing
  goes out without it. A new rule that leaves rows out, or keeps only some, goes in front of the first `DropRepeated` (`RowCatalog.Add`), so that no article vanishes with the row that has won; where a person moves it behind it, the rule says how many articles are lost.
  The rows beside the rules stand in the order of the file and can be chosen by what becomes of them (`RowShow`, in the address). A typed number is read in one way everywhere, `ConditionValue`. A saved rule for the result belongs to one target, and neither stage nor target changes while somebody uses it.
- **Profiles and versions:** a `SupplierProfile` has versions that never change; a draft that changes one belongs to one person (`DraftOpener`) and knows the version it began with. Somebody else has saved since then: the page names
  the person and the version, and only `SaveOrder.Over` with exactly that number saves over it. "Saved" is a word for a version only, never for a draft. A person who opens a profile for another list while they still have changes is asked first (`DraftOpener`). Whoever holds more than one row takes them in this order: delivery, profile, target, draft. What is new stands in the version as
  codes (`VersionTitle`), so everybody reads it in their own language. A supplier that is renamed takes the fields along that hold its name (`ProfileEdit.Rename`), and that is a new version.
- **Lists that go out by themselves:** only an order with `RunOrder.ByItself` may, and there are two of them: the first calculation of a list that `ImportMatcher` has recognised for sure (`Recognition`), and the one after an answer (`QuestionService`).
  Whatever a person starts (another profile, calculating anew, a new version, another try) waits, and a file that is out is only replaced by a person. `RunJudge.MayGo` wants a last list to compare with (`LastOutput`, `RunCompare`, `ListOrder`) and no
  reason that this one did not have too. Before it is stored `RunHandler.AgainAsync` asks once more under the locks: the same version, target and rules, the same last list, and whoever has answered may still export. When in doubt a list waits
  with a `CheckReason` in words and numbers. `KnownDeliveryTests` and `MeanwhileTests` hold this; a new way for a list to look right and be wrong gets its case there, or in `WrongListTests` when it needs no database. The rules with their numbers stand in `docs/FILES.md`, and `BorderTests` holds each of them just below and just above its border. A list that a person has brought to its supplier (`Delivery.IsByHand`) never goes out by itself. What went out alone says so (`DeliveryRun.ByItself`). The gravest reason comes first (`CheckReason.Rank`).
- **Missing columns** are a question (`DeliveryState.Question`, `ColumnAnswers`). An answer counts for this list. "From now on" needs the right to change profiles, and becomes a version and a word only in the transaction in which the files go
  out (`Learning`), when the person still has that right. Version and word carry the delivery that has taught them, so `Unlearning` can take them back in any order; that number stays in the database and goes into no file.
- **A new version**, wherever it comes from, goes through `VersionWriter`. The lists that wait are calculated with it (`OpenDeliveries`); that takes them after the profile, so it skips what somebody holds and never waits.
- **Exporting** (`PutOut` in the code): apart from that nothing goes out that nobody has seen. `RunInput.Seen` is the fingerprint of everything a result was calculated with; the page sends it back, and the job writes no file when it is another one by then. What `RunJudge`
  calls blocking has no button and is refused by the service too. Files are finished on the disk before one transaction gives them to the delivery, and the old ones go after it, so a killed program changes nothing. Read = good + held back +
  left out by a rule, always. A run keeps the first rows of both kinds that stay out (`HeldRows`), for `/deliveries/{id}/rows`. Only the files of the chosen outputs are replaced; `OutputFile.WrittenAt` of the others says from when they are. A result that is blocked never takes a delivery back that has gone out.
  "Keine Hinweise" stands on a page only when there is none: what a person has to know without it being an error (a missing price, a sheet that is not read, letters a file cannot hold) is a `CheckReason` with `IsHint` or a finding that does not
  block, and the field comes first in its sentence (`BenchText.Finding`). `PutOutSafetyTests` holds what must never break. `WrittenFileTests` compares files byte by byte: a change of a format begins there. Stored parts of a run get new members only at the end and with a default, because what is null is not written.
- **Backups** hold what people have set up, never people, secrets or deliveries. Everything has a `Key` that is the same on every installation, and only by that is it known again; whatever people can set up in future gets one and goes into `BackupContent`.
  The file ends with its fingerprint. `BackupReader` takes all of it or nothing, and `BackupCheck` asks what the forms ask, because somebody may have written the file by hand. `RestorePlan` compares and changes nothing; what stands on the page is that plan, and
  only the plan with the same `Seen` is ever written, in one transaction, after a backup of what is there. Restoring never deletes, and never lowers the number of deliveries that stay. A profile that changes gets a version through `VersionWriter` like any
  other, so its waiting lists are calculated anew. Every profile that does something else afterwards, also because of its target, an output or a rule, is marked with `AskNext`: its next list waits for a person. What belongs to one installation only (who made a
  version, test values in the file of a single profile, words that others have taught) does not travel.
  A profile that `BackupCheck` refuses must not cost the others their backup: `BackupMaker` leaves it out and says its name. Above the limit it takes fewer versions of each profile. `BackupService.WorryAsync` is what the start page says; that the nights go well it reads
  from the files and not from the log, because a program that dies writes nothing. `format1.json` in the tests is a backup of the first release and must be readable for ever: never write it anew.
- **What is deleted by itself** (`DeliveryClearer`): only finished deliveries beyond the number in the settings, never one that waits, one with an open draft, one whose newest result has not gone out, or the last two that a profile has written, which the next list is compared with.
  `PastList` remembers their fingerprints, so that the same old list is still told from a new one.
- **Links in mails** begin with `MAT_PUBLIC_URL` or the address saved under System, never with one from the request; a form may suggest that one. In the database lies only the hash of a token.
- **What is shown once** (a link to hand over, recovery codes) stands in the answer to the form that made it, never in a note for the next page: that one lies in a cookie. Signing in or out drops the notes.
- **Links and codes end** with what they are for: a new password, another address or a blocked account closes every open link for a new password (`ResetService.EndLinksAsync`).
- **Changes to others** ask for the right once more when they hold their lock (`PeopleLock`, `StillAllowed`), because it may have been taken away since the page was sent.
- **Log:** every change of a service writes a `LogAction` with its values in the same transaction, and who did it with name and address; the sentence is made when somebody reads it, in their language
  (`Texts/log.json`). No secrets in it.
- **Forms** belong to whoever opened them: `FormOwner` writes the account into the token, and a page left open does not change the account of somebody who signed in since.
- **Documents:** what the engine calculates with (fields, words, the format of a file, steps) lies as JSON in one column (`Core/Documents`, `EngineJson`). A stored one that cannot be read is an error,
  never an empty one.
- **Two people at one target:** a form carries a hash of the part it shows (`Seen`), not the version of the whole target. The service locks the target, reads it again and compares only that part, so two people can
  change two fields at the same time. For something new the hash is empty. A rule is one form and uses the version of its row.
- **Whatever is deleted** is looked for in `Uses` first: what cannot do without it is named and the deletion refused, a file that only loses a column is counted in the question.
- **What the engine says** gets its words from `EngineText` (`Infrastructure/Texts/engine.json`). `EngineTextTests` fails when the engine has a code or a choice without a sentence.
- **A form checks nothing by itself:** `FieldInput`, `OutputInput`, `StepInput` in Core turn what was typed into the types of the engine. Previews run through the engine too (`OutputTrial`, `RuleProbe`), never
  through something that looks like it.
- **Pages that change while somebody works in them** answer with the whole page, and `js/parts.js` exchanges the elements with `data-part`. No second way to draw anything in JavaScript. The attributes stand in its head. `js/leave.js` asks before
  something typed gets lost (`data-leave`). A page on which something is going on by itself sets `ViewData["Again"]` to a word for its state: `js/again.js` looks every two seconds and draws the content anew
  when the word is another one; what a screen reader should hear then has `data-news`.
- **Enter in a form** presses its first button. A form with smaller buttons in front of "save" begins with `_EnterSaves`.
- **Numbers somebody types** are read and shown in their language (`Typed.Number`, `EngineText.Number`): 1.125 is one number in German and another one in English.
  `TypedValue` stores the number of a step so that it means the same for everybody. Raw cells and text fields are shown without separators for thousands; only number and money fields have them, money always with two places.
- **Binding traps:** an empty or blank text becomes null, so where a blank counts the property needs `[DisplayFormat(ConvertEmptyStringToNull = false)]`. A list that is not null at the start is not filled in from a
  form inside a record, so it stands as a property of its own on the page.
- **Texts:** `Texts/*.json`, German and English for every key, none unused. One short sentence that says what to do, plus the button. No paragraphs that explain. Nothing on a page that does not work yet.
- **UI:** components of MatUi first; own classes start with `tf-` (`wwwroot/css/mattransform.css`), the workbench has `bench.css`, deliveries have `deliveries.css`, the settings have `settings.css`, colours only from its tokens. No inline script or style, the content policy forbids them. A form with an `action` needs
  `asp-antiforgery="true"`. A list never edits in place. One main button per page.
- **Database:** one migration per change of the model, on top of `Initial`. A migration that has been released is never changed. Commits of a transaction take `CancellationToken.None`.
- No file above 400 lines.

## The engine

`src/MatTransform.Engine`: no web, no database, one package (ExcelDataReader).

- `Values/`: `Value` (text, number, date, yes or no, error), `Outcome` (value + problem), the strict readers for numbers, dates, yes or no and EAN, `NumberInText` (the one place
  that finds a number in a text), `ColumnStyle`.
- `Reading/`: `SourceTable` is the way in. One `RawReader` per kind; `DelimitedParser` is the CSV parser, `RowShape` tells it a row from a line in a text, `RowLengths` finds lines with
  too many or too few cells (`CutPrices` those where the comma has cut 12,50), `HeaderFinder` looks for the names (`KnownNames` has the words), `ListChoice` for the list in JSON and XML
  (in the tree of `ListNode`, `ValueName` says what a name means), `XmlColumns` names the values of an XML row. `CellScan` finds the cells ExcelDataReader misreads,
  `RowWidths` where the rows of a very wide sheet end.
  Everything can be read more than once and row by row.
- `Mapping/`: `TargetField`, `Profile` (stored as JSON through `Profile.Json`), `MappingSuggester`, `ColumnName` (names cut into words).
- `Rules/`: `Step` and its kinds, `RowRule` and its kinds, `Condition`, `Comparer` (when two values are the same). A new kind needs a line in the `JsonDerivedType` list and never changes the name of an old one: profiles are stored.
  A choice in a profile is stored as its word and nothing else is read (`ChoiceConverter`). A step is run through `Step.Run`, which stops one that blows up a text (`ProblemCode.TooLong`).
- `Running/`: `Transformation` runs the profile, `RuleRun` takes one row through the rules, `RunReport` counts, `FieldConverter` is the last step of every field.
- `Writing/`: `Output` and its formats, `OutputWriter` is the way in.

Rules of the engine:

- A value that does not fit is a problem with a code, never a guess and never an exception. Exceptions are for a file that cannot be read at all and for an output that cannot work.
- Nothing disappears silently: whatever leaves a row, a column or a character out can be counted or is named.
- `NeverAgainTests` holds the mistakes that must not come back. A new one gets its test there first.
- Rows are streamed. Nothing may collect all rows; what a rule has to remember is one value per number.
