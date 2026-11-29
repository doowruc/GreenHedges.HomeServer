# Utilities

Personal .NET 10 Razor Pages app for my home's electricity, gas and water meter readings (and later the bills). Part
of GreenHedges.HomeServer: the repo-wide rules (Git, privacy, the server) are in the root `CLAUDE.md`; this file is
only about this app. The plan and build order are in `docs/utilities/DESIGN.md`; setup is in
`docs/utilities/README.md`.

It's built the same way as Vehicle Manager and Pay & Pensions, and shares their plumbing through
`GreenHedges.HomeServer.Common.Web` (sign-in, audit columns, concurrency, migrations, `/health`, SQL Server backups,
OpenTelemetry). Its telemetry goes to Grafana as `service_name` `Utilities` when `OTEL_EXPORTER_OTLP_ENDPOINT` is
set; never log readings, serial numbers or account details. Where this file says nothing, follow
`src/VehicleManager/CLAUDE.md`'s conventions: pages never use entity classes (`*Input` and projections), edits use
`TrySaveEditAsync`, deletes use `ExecuteDeleteAsync`, use `FirstOrDefaultAsync` rather than `FindAsync`, and every
schema change is an EF Core migration.

## Commands

Run from `GreenHedges.HomeServer.Utilities/` (the project folder, next to this file):

```bash
dotnet watch                 # run with hot reload → http://localhost:5082
dotnet watch -lp https       # same over https → https://localhost:7082 (needed for sign-in in Safari)
dotnet ef migrations add <Name> --output-dir Data/Migrations
```

From the repo root:

```bash
dotnet test tests/Utilities/GreenHedges.HomeServer.Utilities.Tests   # this app's tests; must all pass
docker compose up -d --wait  # local SQL Server (compose.yaml), shared with the other web apps
```

## Server

`https://utilities.<home domain>` on the home server: systemd `utilities` on `127.0.0.1:5082`, database `Utilities`
on the shared SQL Server, files in `deploy/utilities/` (`HOST-SETUP.md` has every step).
`deploy/utilities/deploy.sh` really deploys: never run it to test it; check it with `bash -n` and by reading.

## Tests

`GreenHedges.HomeServer.Utilities.Tests` (in `tests/Utilities/`, xUnit), laid out like the other web apps': `Data/`
(EF Core against a throwaway database), `Pages/` (the app in memory through `Infrastructure/AppFactory` and
`PageClient`, with a test sign-in) and `Unit/` (pure logic). The throwaway database is created on the SQL Server in
`ConnectionStrings:UtilitiesTests` (`Utilities_Tests_<time>_<id>`); without it, database and page tests are skipped.
Derive database tests from `DatabaseTest` and mark them `[DatabaseFact]`/`[DatabaseTheory]`. Never point tests at
the real database. **Test data is made up** (`Infrastructure/TestData`): never real readings, serial numbers or
bills, and never the real spreadsheet.

## Layout

```
GreenHedges.HomeServer.Utilities/
  Models/      EF Core entities: Meter (the user-owned root; + UtilityType, MeterUnit), Reading; Bills.cs: Account
               (the user-owned root for bills), Statement, StatementLine, StatementTariffEntry (table StatementTariffs),
               StatementVatRate, StatementVatChange, StatementUpload, EnteredRate (+ RateKind), EnteredTariff
  ViewModels/  *Input classes for the forms: ReadingInput, MeterInput, RateInput and TariffInput
  Services/    ReadingCalculations (each reading's units, days and units a day, and which meter a date belongs to;
               pure, unit tested), UtilityReadings (loads a utility's meters and readings, worked out: for its page
               and the dashboard), UtilityUnits (unit symbols, icons, and how readings and daily figures are shown:
               water in litres a day), UtilityRouteConstraint ({utility:utility} in a page's route),
               Import/ (ReadingsWorkbook reads the spreadsheet; ReadingsImporter plans and imports it; the
               reading and planning are pure, unit tested),
               PolynomialTrend (a least-squares polynomial fit; pure, unit tested), UtilityChart (a utility's chart
               data as JSON: units a day by date and the order 4 trendline; and each month over the years),
               MonthlyUsage (units a day for each calendar month of each year; pure, unit tested),
               Statements/ (reading the statement PDFs: StatementText (PdfPig: words to lines, keeping the words
               each supplier's layout chooses), IStatementParser per supplier (BritishGasStatementParser,
               SouthEastWaterStatementParser), StatementChecks (each utility's lines must add up to its total,
               and water's services to their subtotals; per-line rounding only warns), StatementReader (all three for a
               PDF); the parsing and checks pure, unit tested), StatementContents (a statement as read),
               Bills/ (StatementImporter: uploads, preview and import, its planning pure and unit tested;
               BillsFormat: money, dates, a line's workings and reads, and AsCharge, a stored line projected as read;
               TariffHistory: each utility's rates over time worked out from statements, pure and unit tested;
               TariffRates: loads the statements as read and works them out; ChargeDays: which days a statement
               line is for; UtilityCosts: billed and calculated costs by month and since the last statement, pure
               and unit tested; CostsLoader: loads readings, statements and rates and works out the costs)
  Data/        AppDbContext (per-user query filters; AuditedDbContext from Common.Web), DesignTimeDbContextFactory, Migrations/
  Monitoring/  AppHealth (database probes; the heartbeat source), UtilitiesAlertMonitor (database, and Common's
               BackupMonitor for backups and off-site copies), UtilitiesAlertOptions
  Pages/       Index (dashboard: each utility's latest reading and daily figure), UtilityPageModel (base for a
               utility's pages, at /{utility}/…: /Electricity, /Gas, /Water), Readings/* (Index is the utility's
               page: the add form, the readings table and the meters; Edit, Delete; ReadingRules), Meters/* (Create
               at /{utility}/Meters/New, Edit with its Delete handler; MeterRules), Import/ (at /Import), Bills/
               (Index at /Bills, Details at /Bills/{id} with its PDF, Delete, Import at /Bills/Import), Tariffs/ (Index at /Tariffs,
               with Read statements again and the add-a-rate and add-a-tariff forms; Rate at /Tariffs/Rates/{id} and
               Tariff at /Tariffs/Tariff/{id} to edit or delete one; RateRules), Account/* (sign in/out),
               Shared/ (layout)
  wwwroot/     css/site.css, js/color-mode.js (light/dark/system, as Vehicle Manager), js/tooltips.js (every
               title="…" becomes a Bootstrap tooltip: pages just write title), js/utility-chart.js (Chart.js
               4.4.4 from jsDelivr, as the other web apps: the utility page's chart, a tick a year), favicon.svg/.ico + icons/ +
               site.webmanifest (made by ../make-icons.py from Bootstrap Icons' speedometer2 on the navbar's dark
               grey; re-run it to change them: needs rsvg-convert, brew install librsvg)
```

## Data rules

- **Meters** belong to the signed-in user (`IUserOwned`); readings are filtered through their meter.
- A utility has one meter at a time. A replacement has an **installed on** date and a **start reading** (usually
  0); a utility's first meter has neither, and its first reading is only where counting starts.
- **Readings:** one per meter and date (unique index), `decimal(12,3)`. A meter with readings can't be deleted (FK
  `Restrict`). A reading belongs to the latest meter installed on or before its date
  (`ReadingCalculations.MeterFor`); the forms never ask for the meter, and an edit that changes the date can move it.
  A utility's first reading adds its first meter. A meter only counts up: a reading can't be lower than the one before
  it on its meter (or the meter's start reading) or higher than the one after (`ReadingRules`).
- **Units** are the reading less the one before on the same meter (a replacement's first: less its start reading;
  none for a utility's very first reading). **Days** are since the utility's reading before, even on the meter before,
  as the spreadsheet had it.
- **A replacement meter** needs its installed date and start reading; adding or editing one must leave every reading
  on the meter it was taken from (`MeterRules`), so it's installed after the last reading of the meter before and no
  later than its own first. A utility's first meter has only a serial number to edit.
- Utility and unit are enums stored as text, so order and group them in memory, not in SQL.
- **Each month, over the years** (the years across, a line per month; `MonthlyUsage`, on the Gas page only: `IndexModel.ByMonthChartJson`): a month runs
  from the reading closest to its 1st to the reading closest to the next month's 1st, each within `NearFirst` (10)
  days; the units between are each reading's units added up, so a meter change is counted. No figure without a
  reading near both ends, and no chart with fewer than two years.
- **Figures are worked out, never stored** (units, days, units a day, the trendline): see the design notes.
- **The chart** plots units a day at each reading's date (water in litres), and the trendline is fitted against the
  date (`DateOnly.DayNumber`, scaled to -1..1 before fitting: day numbers to the 8th power would swamp a double). No
  chart, and no Chart.js on the page, with fewer than two daily figures.
- Format text outside a request with en-GB explicitly: CI runs in US English. And en-GB's month names differ by
  platform: on Linux (CI, the server) September is "Sept", on macOS "Sep". A test that expects a formatted date
  builds it with the app's own formatting (e.g. `BillsFormat.Date`), never hard-coded.
- **Backups, alerts, heartbeat** as the other web apps', through Common (`AddBackups<SqlServerBackupSource>`,
  `AddAlerting`, `AddHeartbeat`) with `CollectorIdentity("Utilities")`: the backup's database is
  `ConnectionStrings:Utilities`, its file `utilities-latest.bak`, the off-site prefix `utilities`. All off until
  configured; backups at 04:00. No scheduled jobs of its own, so the monitor only checks the database and backups.
  The tests turn the monitor on (`AppFactory`), with nothing to send to.
- **Import** (`Services/Import/`, `Pages/Import/`): upload, preview, import; nothing is kept between the steps but
  the workbook itself, base64 in the preview's form (limit 2 MB), so the import reads exactly what was previewed. A
  utility's block is a title starting with its name above the headings Date and Reading (found in the first ten
  rows); the first block per utility counts. Cells are read as Excel saved them (`CachedValue`), or worked out if
  never saved (the tests' workbooks); readings are rounded to three places. A utility with no meters gets them from
  the sheet (a new one, at 0, where the reading falls); one with meters only gains readings on new dates that fit the
  meter their date belongs to. The preview compares units a day with the sheet's own Units/Day. It's all one
  `SaveChanges`. Log counts only.
- **Statements** (`Services/Statements/`; the layout and its quirks: the design notes, "The statements"): a charge
  starts with a date or a range (its end date starts the next line) and ends with an amount, `CR` a credit (stored
  negative); energy runs read to read, a standing charge counts both ends. Statements are a ledger: cancellations and
  revisions add up, nothing replaces. A statement is refused unless each fuel's lines add up to its total to the
  penny; a line's quantity × rate more than 2p out, or a gas calorific value worked out from its kWh more than 0.5%
  from the printed one, is only a warning (they're printed rounded). Gas uses the worked-out calorific value.
- **Water statements** (South East Water, the layout since mid-2020; the design notes, "Water bills"): lines have a
  **service** (tap water, waste water; none for energy); quantities are `Units` (kWh or m³) and usage lines are
  `ChargeKind.Usage`. The parser keeps each line's words right of `ChargesFrom` unless the line starts right of
  `SidebarBefore` (the service headings), dropping the explanations down the left. A usage period split at 31 March
  has its first part end where the second starts (read to read); a standing charge is a six-month lump, its days and
  daily share worked out; waste water's share (`ReturnToSewer`) is kept with the statement; no VAT. Water reads are
  whole m³, checked against readings within 0.5. The supplier's water use reports aren't statements.
- **Bills** (`Models/Bills.cs`, `Services/Bills/`, `Pages/Bills/`): an **account** per supplier is the user's (made by
  the first import of one of its statements); **statements** are filtered through their account and **lines** through
  their statement. A statement is unique by account, date and period; deleting one cascades to its lines; an account
  with statements can't be deleted. Each fuel's total is its lines added up, never stored. The **PDF** is kept on the
  statement: never load it in a list (project it away). **Importing** (`StatementImporter`): uploading replaces the
  user's pending `StatementUpload`s and comes back to `/Bills/Import`, which previews them while there are any;
  importing reads them again, saves the new ones that pass and deletes the uploads in one transaction (inside the
  execution strategy, as retries are on); cancelling deletes them. A statement already here, or twice in one upload,
  isn't imported again. The preview checks each actual or initial meter read against the reading that day, within
  0.05 (statements print one decimal place). Log counts only. A statement's header facts (tariffs, VAT by rate,
  VAT changes) are kept with it at import and go with it; **Read statements again** (`ReadAgainAsync`) re-reads every
  stored PDF and replaces only those, never the lines, skipping one that now reads as another statement.
- **Rates are worked out, never stored** (`TariffHistory`; the rules are in the design notes, "Tariffs"): unit rates
  read to read and standing charges both ends, from energy and standing charge lines (not cancellations); the later
  statement wins where they overlap (a different unit rate or standing charge is a conflict, a calorific value isn't);
  VAT per fuel from single-rate statements (for the fuels they charge) and "VAT rate changed" lines; gaps per kind.
  Checked against the real statements: their VAT works out to the penny. **Water** has a `UtilityRates` per service
  (`Service`, `Title`; energy one with none), no VAT (0%), waste water's share as periods (`ReturnToSewer`), and its
  statements' unit rates and standing charges carry on to 31 March after the last (`Carried`; a standing charge as the
  same six months' amount over the next half's days). Precedence: a statement's day, then an entered rate, then a
  carried one.
- **Entered rates and tariffs** (`EnteredRate`, `EnteredTariff`) belong to the utility's supplier's account
  (`RateRules.SupplierOf`; filtered through it; it can't be deleted while it has any), so they need one of its
  statements imported first. An entered rate fills the days no
  statement gives a value for, from its date until the next of its kind, up to today (`TimeProvider`); a statement's
  rate always wins, and a different entered one is reported. VAT carries on past the statements unless an entered
  rate is later than their last setting. One entered rate per account, utility, service, kind and date (the unique
  index has no filter, so energy's, with no service, stay unique); values up to 1,000p (100 for VAT), three places
  (`RateRules`). A water rate has a service and no VAT; its standing charge is entered as £ a year
  (`TariffHistory.HalfYearShare`: half of it over each half-year's days).
- **Costs are worked out, never stored** (`UtilityCosts`; the design notes, "Costs"), including VAT: billed is each
  line spread over its days (`ChargeDays`, the one rule for which days a line is for, also used for the rates), credits
  apart; calculated is each reading's units spread read to read × the day's rates (gas at the day's calorific value,
  the latest after the statements'); a day with no rate has no figure. Months compare only the days both cover. Since
  the last statement runs from the day after the last billed energy day to the day before the latest reading, and
  says from when a rate is needed rather than give a part total. A water day costs its m³ × (tap water's unit rate +
  waste water's share × its unit rate) + both standing charges, with no VAT. Shown on each utility's page
  (`Shared/_Costs`, in kWh or m³) and the dashboard, for the utilities statements charge.
- **Never commit the real spreadsheet or a bill,** or put their figures in tests: `TestWorkbook` builds made-up
  sheets in code, and `TestStatement` and `TestWaterStatement` made-up statements (as lines, or as PDFs).
