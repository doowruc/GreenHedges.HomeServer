# Utilities: design notes

A web app for my home's electricity, gas and water meter readings, which have lived in one Excel sheet for years,
and the bills (tariffs and costs). Part of [GreenHedges.HomeServer](../../README.md), built the same
way as [Vehicle Manager](../vehicle-manager/README.md) and [Pay & Pensions](../pay-and-pensions/README.md). This is
the agreed plan; [Build order](#build-order) says how far it has got, and the [README](README.md) how to run it.

## Goals and constraints

**Goals, in priority order:**
1. **Readings:** record each meter reading, with the figures the sheet works out: units used since the reading
   before, the days between them, and units a day.
2. **A page per utility:** a chart of units a day by date with a trendline, a form to add a reading, and the table.
3. **Import:** bring in the existing sheet once.
4. **Bills:** what each statement charged, and what the readings come to at the tariff in force at the time, side by
   side; gas and electricity first ([Bills](#bills)), then water ([Water bills](#water-bills)).

**Constraints:**
- **One login, one home.** Only I sign in; meters belong to the signed-in user.
- **Same conventions as the other web apps:** Razor Pages, EF Core on the server's SQL Server, Auth0 sign-in limited
  by `AllowedEmails`, audit columns and optimistic concurrency, pages that never bind entities, nightly backups pulled
  to the Mac, encrypted off-site copies, email alerts and a heartbeat, telemetry to Grafana, tailnet only.
- **Public repository.** Tests and docs use made-up readings only. The real sheet, bills, meter serial numbers and
  account details stay out of the repository (`notes/utilities/` in the private notes, and the app's database).

## The sheet

One sheet, a block of five columns per utility, one row per reading, oldest first:

| Columns | What |
|---|---|
| A-E | Electricity: Date, Reading, then formulas Units (reading − the one before), Days (date − the one before), Units/Day |
| G-K | Gas, the same |
| M-Q | Water, the same |
| S-W | An old waste water block: ignored |
| X onwards | One-off workings: ignored |

Quirks: each utility's meter has been replaced once, where the reading falls; that row's Units formula is
`reading − 0` (the new meter started at 0) and its Days still count from the last reading on the old meter. Smart
meters give decimals (gas to three places). A couple of stray text cells sit below the water block. The sheet's
charts plot Units/Day against the row, not the date, with an order 4 polynomial trendline on electricity and gas.

## Units

Checked against the bills:

| Utility | The meter counts | Billed in | Shown as |
|---|---|---|---|
| Electricity | kWh | kWh | kWh, kWh a day |
| Gas | m³ | kWh: m³ × 1.02264 (volume correction) × the bill's calorific value ÷ 3.6 | m³, m³ a day. kWh comes with the bills, as the calorific value changes with each one |
| Water | m³ | m³ (waste water as a percentage of it) | m³, and litres a day (1 m³ = 1,000 litres), as the supplier shows it |

## Data model

| Entity | What |
|---|---|
| `Meter` | One physical meter. The root: `IUserOwned`, with a per-user query filter. **Utility** (Electricity, Gas, Water) and **unit** (kWh, m³), both stored as text; optional serial number; **installed on** and **start reading**, both empty for a utility's first meter here (its start isn't known) |
| `Reading` | Belongs to a meter: date and value (`decimal(12,3)`). One per meter and date |

Every table inherits `AuditedEntity`. Readings are filtered through their meter. A meter with readings can't be
deleted (FK `Restrict`).

**Derived, never stored** (a calculation service with unit tests), per utility over all its meters, oldest first:

- **Units:** the reading less the one before on the same meter. A meter's first reading: less its start reading;
  none for a utility's first meter (no start reading), where counting only begins.
- **Days:** since the utility's reading before, even when that was on the meter before, as the sheet has it.
- **Units a day:** units ÷ days.
- **Trendline:** an order 4 polynomial least-squares fit of units a day against the date (the sheet's fits against
  the row, so its curve differs a little where readings are unevenly spaced). With fewer than five daily figures the
  order is the highest they can pin down; with fewer than three there's no trendline.

A reading's meter is the latest one installed on or before its date, so the add form only asks for the date and
reading. A meter only counts up: a reading can't be lower than the one before it on its meter, or higher than the one
after; a lower reading means a new meter, added first.

**Bills** add their own tables ([Bills](#bills)); none of them changes the readings model.

## Pages

- **Dashboard:** each utility's latest reading and units a day.
- **Gas** also has each month over the years: the years across, a line per calendar month, units a day, to see how
  each month is trending, as its use follows the seasons. A month runs from the reading closest to its 1st to the reading closest to the next month's 1st (each
  within 10 days), so a month with no reading near one of its ends has no figure.
- **Electricity, Gas, Water:** the chart (Chart.js, a true date axis) with its trendline; the add-reading form (date
  defaults to today); the table of readings with units, days and units a day; edit and delete.
- **New meter:** for a replacement: the date, start reading and serial number. A meter can be edited while every
  reading stays on the meter it was taken from, and deleted while it has no readings.
- **Import.**

## Import

Upload the `.xlsx` (ClosedXML). Each utility's block is found by its title (Electricity, Gas, Water…) above the
headings Date and Reading, and only those two columns are read; a utility's second block (the old waste water one)
and everything else are ignored. Rows with only one of the two, or with text, are skipped with the reason. For a
utility with no meters yet, a reading lower than the one before starts a new meter, installed that day at 0. A
utility that already has meters only gains readings on dates it doesn't have, each on the meter its date belongs to;
one that doesn't fit there is skipped, never made a new meter. A preview shows each utility's readings, meters and
worked-out figures before anything is saved, and checks units a day against the sheet's own Units/Day column.

## Bills

Two kinds of cost, shown side by side:

- **Billed:** what the statements charged, line by line, as the supplier worked it out (including estimates it later
  revised, and credits).
- **Calculated:** the app's own readings × the rates in force on each day. It covers any period, including the days
  since the last statement, and checks the bills.

The statements are the main source of the rates: each charge line gives a unit rate or a standing charge over its
dates. Rates can also be entered by hand, as a new tariff's rates only appear on a statement a month or so after it
starts; a later statement confirms them or shows where they differ.

### The statements

The energy supplier (British Gas) sends a monthly PDF statement for one account covering gas and electricity. They're
machine-made, with real text, and laid out the same way since 2024. Checked against two years of them:

- **The page has a sidebar** ("Did you know?", usage comparisons) on the right whose text sits on the same lines as the
  charges. Words are read with their positions and anything right of the charges' column is dropped.
- **A charge** starts with a date or a date range (`05 Mar 30 -` on one line, `04 Apr 30` on the next) and ends with
  an amount, `CR` for a credit. The lines after it without an amount are its details:
  - energy: `415.2 kWh at 4.321p per kWh`, and for gas `Calculated for 37.1 gas units at 39.4 calorific value`;
  - the meter reads: `1234.5 - Actual read 05 Mar 30` (or `Estimated`, or `Initial`);
  - standing charge: `Calculated for 30 days at 25.123p per day`.
- **Their dates mean different things.** An energy line runs **read to read**: `05 Mar 30 - 04 Apr 30` is what was
  used between the reads on those dates, so its days are 5 March to 3 April and the 4th belongs to the next line. A
  standing charge line counts **both ends**: `06 Mar 30 - 04 Apr 30` is 30 days. (Checked: on a statement where VAT
  changed on the 1st, its VAT is exactly the old rate on everything but the one standing charge day on the 1st.)
- **Price and VAT changes** split a charge at the change, marked `*` with `*Your price changed on 15 March` or
  `* The VAT rate changed to 0% on 01 Oct 26`. "Price" there includes VAT: the unit rate and standing charge can stay
  the same. VAT differs by fuel: electricity went to 0% in late 2026 while gas stayed at 5%.
- **Credits** ("Peak Save" and the like) are dated lines under "Adjustments before VAT", on electricity.
- **Payments** are the lines under "Payments": a payment received (`CR`) or a refund paid out (no `CR`). They're for
  the account, not a fuel.
- **Revisions** come in two forms: before 2026, `Cancelled energy charge from previous statement(s) … CR` and
  `Cancelled standing charge …` lines followed by a `Revised charge based on meter read`; from 2026, the whole period
  is charged again and one `Revised charges from previous statement(s) … CR` line takes off what was charged before,
  with two notes after it ("You were previously charged …", "This was revised to …") that end in amounts but aren't
  charges. Statements overlap when this happens, so they're kept as a ledger: everything adds up, nothing replaces.
- **Totals:** each fuel has `Total gas costs (excl. VAT)` (or `excluding VAT`), which can itself be a credit. Before
  2026 the statement ends with one `Total VAT at 5%` and the total including VAT; from 2026, totals are excluding VAT
  and the summary shows VAT by rate (`VAT at 5%`, `VAT at 0%`).
- **The header** gives the period (`Covering: 5 Mar 2030 - 4 Apr 2030`), the statement date, and for each fuel the
  tariff's name, end date and exit fee. It doesn't give the rates; the charge lines do. The statement number is only in
  the file's name, so a statement is known by its date and period.
- Text is normalised (NFKC): "calorific" comes out with an `ﬁ` ligature, "tariff" with `ﬀ`.
- **The sidebar** starts at about 420 points across the page (598 wide) on the first page and 433 on the others; the
  charges never start right of about 380, so the parser cuts at 400.

**The check that makes it safe:** each fuel's lines must add up to its total, to the penny, or the statement is
refused with what didn't add up. Two years of statements all pass.

**Checks that only warn** (in the preview), as the statement prints its quantities rounded:
- kWh × rate and days × rate against the line's amount: two years of statements are all within 1.5p, so more than 2p
  is flagged.
- Gas: the printed calorific value is rounded to one place, so m³ × 1.02264 × it ÷ 3.6 misses the billed kWh by up to
  0.25%. The billed kWh is what counts; the calorific value used is worked out from it (kWh × 3.6 ÷ (m³ × 1.02264)),
  and flagged if more than 0.5% from the printed one.

### Reading a PDF

[PdfPig](https://github.com/UglyToad/PdfPig) (Apache 2.0, pure .NET, nothing to install on the server) gives each
word and where it is. `StatementText` turns a PDF into lines (words grouped by baseline, left to right, normalised),
keeping only words left of a cut-off the parser gives it; `IStatementParser`, one per supplier, knows its layout (the
cut-off that drops its sidebar) and turns the lines into a statement, and is where a water supplier's goes later.
`StatementChecks` then checks it, whoever sent it, and `StatementReader` does all three for a PDF. The parsers are
pure and unit tested on made-up lines; `StatementText` and the whole reading are tested on PDFs the tests build in
code (PdfPig writes them too). **No real statement, or its figures, goes in the repository.**

### Data model

| Entity | What |
|---|---|
| `Account` | The root for bills: `IUserOwned`. **Supplier** (an enum, stored as text, which picks the parser; one account per supplier), an optional account number (in the database only). Made by the first import of one of its statements |
| `Statement` | Belongs to an account: statement date, covering from and to (unique together per account), the VAT (all rates together), the PDF itself (`varbinary`, about 200 KB, so it can be read again) and its file name. Each fuel's total is its lines added up, which the import checked against the statement's own; never stored |
| `StatementLine` | Belongs to a statement (deleted with it): its position, utility (none for a payment or refund), kind (energy, standing charge, cancellation, credit, payment, or other: one the parser didn't know, counted and flagged), from and to dates, quantity (kWh or days), rate, the amount (signed: credits negative), and for energy the start and end reads (each actual, estimated or initial) and gas m³ and the printed calorific value; the text as printed |
| `StatementTariff` | Belongs to a statement (deleted with it): a fuel's tariff as its header gives it: name, end date, exit fee. The entity is `StatementTariffEntry`, as `StatementTariff` is the parsed record |
| `StatementVatRate` | Belongs to a statement (deleted with it): the VAT it charged at one rate |
| `StatementVatChange` | Belongs to a statement (deleted with it): a fuel's VAT rate changing partway through, and the new rate |
| `StatementUpload` | A PDF uploaded and waiting to be imported: `IUserOwned`, its file name and bytes |
| `EnteredRate` | Belongs to an account (which can't then be deleted): a rate entered by hand, for a utility: **kind** (unit rate in p per kWh, standing charge in p per day, or VAT in %), **from** date and value (`decimal(9,3)`); one per account, utility, kind and date. It applies until the next of its kind |
| `EnteredTariff` | Belongs to an account: a tariff entered by hand, for a utility: name, starts on, optional ends on and exit fee |

The rates (unit rates, standing charges, VAT, calorific values) aren't stored: they're worked out from these when
needed ([Tariffs](#tariffs)), as the readings' figures are. Deleting or importing a statement again needs nothing kept in step.
Rates and tariffs entered by hand (step 8b) are stored: `EnteredRate`, `EnteredTariff`.

### Import

Several PDFs at once (the first time, two years' worth). Too big for the sheet import's way of carrying the file in
the preview's form, so the upload saves them as pending (`StatementUpload`), replacing any left over (so there's
still no scheduled job), and comes back to the import page, which previews them while there are any. Importing reads
them again, so it imports exactly what was previewed; cancelling forgets them.

The preview shows, per PDF: the period, each fuel's total and lines, the VAT and payments; whether it's to import,
already here (its supplier's account has a statement with its date and period), the same as an earlier file in the
upload, or refused (can't be read, or doesn't add up, with why); and its warnings. And its **meter reads:** each
actual or initial read set against the reading here that day, agreeing within 0.05 (statements print one decimal
place, gas readings here have three), and flagged if they differ, or noted if there's no reading that day. Estimated
reads aren't checked, and no read is ever imported as a reading.

Importing saves the statements to import (making the supplier's account if it's the first), with their lines and
what their headers and summaries give (tariffs, VAT by rate, VAT changes), and forgets the uploads, all in one
transaction. Logs counts only.

### Tariffs

Each utility's rates over time are **worked out from its statements' lines, never stored** (`TariffHistory`, pure):

- A **unit rate** is each energy line's, over its days read to read (the last date belongs to the next line); a
  **standing charge** each standing charge line's, counting both ends; a gas line's **calorific value** the one its kWh
  were worked out with, read to read. Cancellations repeat earlier charges, so they're left out.
- Where statements overlap (a re-issued one), the **later statement wins**. A different unit rate or standing charge
  is shown as a conflict; a different calorific value isn't, as a read replacing an estimate gives another one.
- **VAT** per fuel: a statement with one VAT rate sets it for both fuels from the start of its period; a "VAT rate
  changed" line sets one fuel's from its date; a statement with several rates and no such line sets nothing, so the
  rate before carries on. A rate runs until the next.
- **Tariffs** are as the headers name them, with the statement periods that do: their start isn't printed.
- **Gaps:** days between a kind's first and last with no value, each kind on its own (energy runs to the day before
  a read, a standing charge includes it): usually a statement not imported.

Checked against two years of real statements: working out each statement's VAT from its lines, spread over their days
at each fuel's rate for each day, gives the VAT it printed to the penny on every one (electricity at 0% from 1 Oct
2026, gas at 5%); no unit rate or standing charge conflicts; and one gap, a statement missing from the folder.

Statements imported before their tariffs and VAT were kept (step 7) get them from **Read statements again** on the
Tariffs page: it reads each stored PDF again and replaces only those, never the lines; a PDF that now reads as
another statement, or can't be read, is left as it is.

**Entered by hand** (step 8b): unit rates, standing charges and VAT rates, for the days no statement covers yet (a
new tariff's first month, or a statement not imported), and tariffs (name, start, end, exit fee):

- An entered rate applies **from its date until the next entered one of its kind**, on every day up to today that no
  statement gives a value for: **where a statement covers a day, its rate is used**. The page says on how many days
  each entered rate is used, and where a statement gives a different rate for its days.
- **VAT** carries on past the statements (it rarely changes) unless an entered VAT rate is later than their last
  setting.
- **Gaps** now run up to today: days after the last statement with no rate ask for one to be entered; days between
  statements are usually a statement not imported (and an entered rate can fill them).
- Rates and tariffs belong to the energy account, so the first import comes first. Calorific values aren't entered:
  after the last statement, the latest is used.

### Costs

Worked out, never stored (`UtilityCosts`, pure, unit tested), for electricity and gas, all including VAT:

- **Billed:** each statement line spread evenly over its days (`ChargeDays`: energy read to read, standing charges
  and cancellations that give days both ends, other cancellations read to read, a credit on its day; payments left
  out), so cancellations and revisions land on the days they correct, with VAT at the fuel's rate for each day.
  Credits are kept apart: they can't be calculated, so they'd only be a difference. A month's billed days are the
  days the statements bill its **energy** for (standing charges land a day later; over whole months that evens out).
- **Calculated:** each reading's units spread evenly over its days (from the reading before up to, not including,
  its own: read to read, as the statements); each day costs its share × the unit rate that day, plus the standing
  charge, plus VAT. Gas's m³ become kWh at the calorific value for the day (after the statements', the latest). A day
  without a unit rate, standing charge or VAT rate (statements' or entered) has no figure.
- **By month**, latest first: billed (and credits) over its billed days, calculated over its calculated days, and the
  **difference over the days both cover**, so a month either only partly covers (the first, the current, one with a
  statement missing) isn't a false difference. Such a month is marked. Not by statement: a re-issued statement's
  total includes cancelling an earlier one's estimates, so a statement-by-statement comparison would show differences
  that aren't real; by month, they net out on their days.
- **Since the last statement:** from the day after the fuel's last billed energy day to the day before the latest
  reading, calculated; if any day has no rate, it says from when, rather than a part total.

Checked against two years of real statements and the readings spreadsheet: electricity's billed and calculated agree
within a penny in every month (credits apart); gas's within 2p, except two months where a revision spread its
cancelled and charged-again lines over slightly different days (73p one way, then the other) and one where a
statement is missing (its estimates were cancelled by a later one, so billed shows the cancellation alone).

### Pages

- **Bills** (step 7): the statements, newest first (statement date, period, gas, electricity, VAT, total, the total a
  week over the days it covers read to read, paid), each
  with a page of its lines by fuel and its payments, its PDF to download, and delete (it can be imported again).
  **Import statements** from here.
- **Tariffs** (step 8a): per utility, the tariffs and the statement periods that name them, the unit rates, standing
  charges and VAT over time (and gas's calorific values), with the statements each came from; gaps and conflicts;
  **Read statements again**; and (step 8b) entering a rate or a tariff by hand, with each entered rate's use and
  differences, and pages to edit or delete one.
- **Electricity, Gas** (step 9): a Costs section: the cost since the last statement, and by month kWh, billed,
  credits, calculated and the difference, a month only partly covered marked, a difference of £1 or more highlighted.
- **Dashboard** (step 9): electricity's and gas's cost since the last statement.

## Water bills

The water supplier (South East Water) sends a statement about every six months, after reading the meter. It bills
two services: **tap water** (the water supply) and **waste water** ("down the drain", collected for the sewerage
company). Everything for energy carries over, read the same way, except where this section says otherwise.

### The statements

Three layouts over the years. **The one used since mid-2020** is read now; the two before it (2015 to mid-2020) can
come later, as a second and third parser, if their history is wanted. Checked against the 2020-on statements:

- **The header** gives `Statement date: 05 Nov 30` and `Period: 12 May 30 - 03 Nov 30`, read to read. The account
  number and meter number are printed too, and never read.
- **Meter reads** are whole m³: `Previous reading 12 May 30 1000 -` and `Latest read 03 Nov 30 1050 50m3`; a read can
  be `(calculated)` (the supplier's estimate), on its own line or after "read", and is treated as estimated.
- **Each service** has a heading (`Tap water`, `Down the drain`), then its lines and a `Subtotal`, then the statement's
  `Total charges`:
  - **Usage:** `Usage Charge (12 May 30 - 03 Nov 30) 50.00m3 250.00p per m3 £125.00`. A period running over 31 March,
    when prices change, is split in two at it, the m³ shared by days: the days up to 31 March (including it) and from
    1 April, of the read-to-read days (e.g. 50 m³ over 150 days with 100 up to 31 March: 33.33 and 16.67). The parser
    makes the first part end where the second starts, so it's read to read like every usage line.
  - **Standing charge:** `Standing Charge (01 Oct 30 - 31 Mar 31) £20.00`: a lump for six months **in advance**, both
    halves of a charging year (April to March) the same, half the year's charge. No days or daily rate are printed:
    they're worked out (the half's days, and its amount over them).
  - **Waste water** is charged on a share of the water used, printed in words: `waste water is calculated at 92.5% of
    the water used` (or "wastewater"). Its usage lines are that share of tap water's, line by line.
- **No VAT:** water for a home is zero-rated, and the statements have none.
- **The page** has a column of explanations on the left (from about x=33) whose words share lines with the charges
  (from about x=208), while the service headings are at about x=65. So the parser reads its lines from the words by
  column: headings from the left, charges and the header from the right. The m³'s superscript 3s come out on lines of
  their own and are skipped.
- **Not statements:** the supplier's "water use report" PDFs, which are in the same folder, aren't recognised.

**Checks:** each service's lines must add up to its subtotal, and the services to the total, to the penny, or the
statement is refused. Warnings: m³ × rate more than 2p from a usage line's amount; a waste water line's m³ not the
share of tap water's (to 0.01 m³).

### What changes

- **Service:** a statement line (`StatementCharge`, `StatementLine`) gets a **service**: none for energy, **tap
  water** or **waste water** for water. Water's rates are per service: two unit rates and two standing charges.
- **Units, not kWh:** the quantity on a usage line is in the utility's unit, kWh or m³, so `Kwh` becomes **`Units`**
  (a column rename), and **energy** lines become **usage** lines (`ChargeKind.Usage`; the stored text updated by the
  migration).
- **The waste water share** is a header fact kept with the statement (`ReturnToSewer`, a percentage).
- **VAT** is set only for the utilities a statement charges (a British Gas statement's 5% isn't water's), and water's
  is 0%.
- **Water's unit rates and standing charges carry on to the end of the charging year** (31 March) after the last
  statement, as its prices only change on 1 April; from then on it needs the next statement, or a rate entered by
  hand. Energy's don't carry on.
- **Entered rates** get a service, for water. A water standing charge is entered as a year's amount (as the supplier
  publishes it) and used as its daily share.
- **Costs:** a water day costs its m³ × (tap water's unit rate + the waste water share × waste water's unit rate),
  plus both standing charges' daily shares; no VAT. Billed is the lines spread over their days, as for energy: a
  standing charge over its six months.
- **Meter reads** are checked against the readings to the nearest m³ (within 0.5), as they're printed whole.
- **Pages:** the Bills list has a column per utility that has statements (electricity, gas, water) and its total is
  all of them and the VAT; a statement's page groups its lines by utility, then service. The Tariffs page has a Water
  card with each service's rates and the share. The Water page has the Costs section, and the dashboard its cost since
  the last statement.

## Hosting

| Thing | Value |
|---|---|
| Code | `src/Utilities/GreenHedges.HomeServer.Utilities`, `tests/Utilities/…Tests` |
| Docs, deploy | `docs/utilities/`, `deploy/utilities/` (systemd unit, deploy script, database setup, host setup) |
| Service | systemd `utilities` (user `utilities`, in `sqlbackups`), `127.0.0.1:5082` |
| Address | `https://utilities.<home domain>` through Caddy (a new block in `deploy/caddy/Caddyfile`) |
| Database | `Utilities` on the shared SQL Server, login `utilities` (owner) |
| Folders | `/opt/utilities`, `/var/lib/utilities` (keys, backups, alert state), `/etc/utilities/env` |
| Backups | Nightly SQL Server backup at 04:00, `*.bak.gz` in `/var/lib/utilities/backups`, 7 kept |
| Off-site | `age`-encrypted copies to the shared bucket under `utilities/`, by a new write-only IAM user in `deploy/aws/offsite.yaml` |
| Mac | Daily pull to `~/Backups/Utilities` (a `utilities` case in `deploy/mac/pull-backups.sh` and `install-backup-pull.sh`) |
| Monitoring | healthchecks.io heartbeat; Resend alerts |
| Telemetry | OpenTelemetry over OTLP to the server's Grafana, as the other web apps (`service_name` `Utilities`) |

## Build order

One branch and PR each:

**Progress:** steps 1 (PR #104), 2 (PR #106), 3 (PR #107), 4 (PR #108) and 5 (PR #109) done, and it's deployed; 6 (PR #168) and 7 (PR #169) and 8a (PR #170) and 8b (PR #171) and 9 (PR #172) done: the bills plan is complete. Water: 10 (PR #175) and 11 (PR #177) done. Later: the water statements' older layouts.

1. **Skeleton.** The project on `Common.Web` (sign-in, `/health`, backups, alerts, heartbeat and telemetry, all off
   until configured), the data model and first migration, a dashboard with each utility's latest reading, the test
   project.
2. **Readings.** The calculation service; a page per utility with the table and the add form; edit and delete; new
   meter.
3. **Charts.** Units a day by date with the order 4 trendline.
4. **Import** of the sheet, with the preview.
5. **Deploy.** Deploy files, Caddy block, database setup, off-site user, Mac pull, host setup; the server's notes
   updated.

6. **Reading statements.** PdfPig, `StatementText`, the supplier's parser and its checks; pure and unit tested, no
   pages yet.
7. **Bills.** The account, statement, line and upload tables and their migration; the import (pending uploads,
   preview with the meter reads checked, import) and the Bills pages.
8. **Tariffs**, in two:
   - **8a.** Each statement's tariffs, VAT by rate and VAT changes kept at import (and **Read statements again** for
     those imported before); the rates worked out from the statements (`TariffHistory`); the read-only Tariffs page.
   - **8b.** Tariffs, rates and VAT rates entered by hand, and where they differ from the statements.
9. **Costs.** The costs service (`ChargeDays`, `UtilityCosts`); billed and calculated by month on the Electricity and
   Gas pages, and the cost since the last statement there and on the dashboard.

10. **Water statements.** The column-reading `StatementText`, the South East Water parser and its checks (pure, unit
    tested, and checked against the real statements); a line's service, `Units` and `Usage`, and the waste water share
    (a migration); the import and the Bills pages for any utility.
11. **Water rates and costs.** Rates per service, carrying on to 31 March; VAT for the utilities a statement charges,
    and none for water; entered rates with a service; the Water card on the Tariffs page; costs on the Water page and
    the dashboard.

**Later:** the water statements' two older layouts (2015 to mid-2020).
