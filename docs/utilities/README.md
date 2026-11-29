# Utilities

A web app for my home's electricity, gas and water meter readings, and the bills. Part of
[GreenHedges.HomeServer](../../README.md); the plan, data model and build order are in [DESIGN.md](DESIGN.md).

**So far** (build step 9): a page each for **Electricity**, **Gas** and **Water**, with a form to add a reading (the
date and what the meter shows) and the table of readings, latest first, with what the spreadsheet worked out: units
used since the reading before, the days between them, and units a day (litres a day for water). Readings can be
edited and deleted. Above the form, a **chart** of units a day at each reading's date, with a trendline (a polynomial
of order 4, as the spreadsheet's chart had, fitted against the date); it appears once there are two daily figures. **Gas** has a second chart, each month
over the years: the years across and a line per month, m³ a day, to see how each month's use is changing (how January
is trending, say). Click a month in the legend to hide or show it. A month is worked out from the reading closest to
its 1st to the reading closest to the next month's 1st, so it needs a reading within 10 days of each; a month's line
skips the years without. The **dashboard** shows each utility's latest reading and daily figure. **Importing** the spreadsheet
the readings were kept in (below). **Bills:** the energy supplier's statements, imported from their PDFs (below), each
with its lines, the **tariffs** and rates over time worked out from them, and the **costs**: what was billed against
what the readings come to at those rates, by month. And, as the other web apps, nightly **backups** with encrypted off-site copies and
a daily pull to the Mac, email **alerts** and a **heartbeat** (below). It runs on the home server at
`https://utilities.<home domain>`: [host setup](../../deploy/utilities/HOST-SETUP.md).

## Meters

A utility's first reading adds its first meter, and its units start with the second reading. A meter only counts up,
so a reading lower than the one before is refused. When a meter is **replaced**, add it first with **New meter** on
the utility's page: the date it was installed, what it showed then (usually 0) and, if you like, its serial number.
Readings from that date on are the new meter's; its first one counts its units from the start reading, over the days
since the old meter's last reading, and is marked *New meter* in the table. A meter's details can be edited, and a
meter without readings deleted, from the Meters list.

## Importing the spreadsheet

**Import** in the menu. Upload the workbook (.xlsx): its first sheet needs, for each utility, a title
(**Electricity**, **Gas** or **Water**, e.g. "Water In") in the row above the headings **Date** and **Reading**,
with a row per reading below. Only those two columns are read; units, days and units a day are worked out again. If a
utility has two blocks, the first is used.

The preview shows, for each utility, before anything is saved:

- how many readings it would import, and how many are on dates that already have one (those are left as they are, so
  an updated workbook can be imported again);
- the meters it would add: the first, and a replacement on each date the reading falls, starting at 0. That's only
  for a utility with no meters yet; once it has some, a reading that doesn't fit its meter is skipped instead, so add
  a replacement with **New meter** before importing readings from it;
- whether units a day match the spreadsheet's own **Units/Day** on every row, and which rows don't;
- rows it can't import and why, e.g. a reading with no date;
- the readings, with their figures worked out.

## Bills

**Bills** in the menu lists the statements imported, energy and water together, newest first: the statement date and
supplier, the period it covers, each utility's charges (its lines added up, excluding VAT), the VAT, the total, the total **per week** (over the days it
covers, read to read: "1 Oct to 1 Nov" is 31 days) and what was paid. A statement's page has its
lines by utility (water's by service: tap water and waste water), each with its dates, what it's made of (e.g. kWh
or m³ at a unit rate) and any meter reads, and its
payments, its PDF to download, and **Delete** (it can be imported again).

Statements are a ledger: when a later statement revises an earlier one's estimates, it takes off what was charged
before and charges it again, so both are kept and add up.

### Importing statements

**Import statements** on the Bills page. Choose any number of statement PDFs at once (British Gas's, and South East Water's since mid-2020: the older
layouts aren't read yet, nor are its water use reports); the
preview shows, for each, before anything is saved:

- its period, each fuel's total and lines, the VAT and payments;
- whether it's **to import**, **already here** (a statement with its date and period has been imported), the **same as
  another file** in the upload, or **can't import**, with why: it isn't a PDF this can read, or its lines don't add up
  to the statement's own totals;
- anything odd, e.g. a line whose kWh at its rate don't come to its amount;
- its meter reads (actual ones; estimated ones aren't checked) against the readings here on the same day: how many
  match, any that differ, and any with no reading that day. Reads are never imported as readings.

**Import** saves the statements to import; **Cancel** forgets the upload. Uploading again replaces an upload that
wasn't imported.

## Tariffs

**Tariffs** in the menu shows, for electricity, gas and water (a card for each of its services: tap water and waste
water), what the imported statements say:

- the **tariffs** named on them (name, end date and exit fee) and which statements' periods name each: a tariff's start
  date isn't printed;
- the **unit rates**, **standing charges** and **VAT** over time, each from and to a date (hover over a row for the
  statements it comes from), and gas's **calorific values** (what each period's kWh were worked out with: statements
  print them rounded);
- **gaps:** days with no unit rate or standing charge: between statements, usually one that hasn't been imported; after
  the last statement up to today, a rate to enter (below);
- **conflicts:** a later statement giving a different rate for the same days (the later one is used).

Nothing from the statements is stored: it's all worked out from them, so deleting or importing one changes it.
Statements imported before the tariffs and VAT were kept show a warning: **Read statements again** reads their PDFs
again for those, leaving their lines as they are.

Water's prices change each 1 April, so after its last statement its unit rates and standing charges **carry on to 31
March** (marked *Carried on*): the cost since its last statement needs nothing entered until April. Waste water's
card shows the share of the water used it's charged on (92.5%, as the statements say).

### Entering rates by hand

For a new tariff, before its first statement arrives: **Enter a rate or tariff by hand** on a utility's card (it's
open while there are days since the last statement with no rate). A **rate** is a unit rate (p per kWh), standing
charge (p per day) or VAT rate (%), from a date; it applies until the next one of its kind you enter. A **tariff** is
its name, start, and if you know them, its end and exit fee.

Statements always win: an entered rate is only used on days no statement covers, and the list of entered rates says
on how many days each is used, and where a statement says something different. So when the new tariff's first
statement is imported, it takes over. Edit or delete an entered rate or tariff with its pencil. You need to have
imported a statement first (rates belong to its account). A water rate is for one service; its standing charge is
entered as the year's amount, which the app shares out over each half-year's days as the bills do; it has no VAT.

## Costs

The **Electricity**, **Gas** and **Water** pages have a **Costs** section, once statements charge it, all including
VAT (water has none; its units are m³):

- **Since the last statement:** your readings at the rates, from the day after the last statement's energy up to your
  latest reading. If a day has no rate yet (a new tariff before its first statement), it says from when: enter one on
  the Tariffs page. The dashboard shows it too.
- **By month,** latest first: the kWh your readings give; **billed**, what the statements charged for the month's
  days (spread over the days each line is for, so a later statement's revisions land on the days they correct), with
  **credits** apart; **calculated**, your readings at the rates; and the **difference** between billed and
  calculated over the days both cover. A month only partly covered (the first, the current one, or one whose
  statement hasn't been imported) is marked *part*: hover over it for how many days each covers. A difference of £1
  or more is highlighted: usually a missing statement, or estimates being revised.

## Running it locally

It needs SQL Server and an Auth0 application, like Vehicle Manager.

1. **SQL Server:** the local container from the repo root's `compose.yaml`, set up as in Vehicle Manager's
   [Local database](../vehicle-manager/README.md#local-database-sql-server-in-docker) (`.env`, then
   `docker compose up -d --wait`).
2. **Settings,** in user secrets, from `src/Utilities/GreenHedges.HomeServer.Utilities` (the password is the one in
   `.env`; the database is created and migrated on first run):

   ```bash
   dotnet user-secrets set "ConnectionStrings:Utilities" "Server=localhost,1433;Database=Utilities;User ID=sa;Password=<password>;TrustServerCertificate=True"
   dotnet user-secrets set "ConnectionStrings:UtilitiesTests" "Server=localhost,1433;Database=master;User ID=sa;Password=<password>;TrustServerCertificate=True"
   dotnet user-secrets set "Auth0:Domain" "<your-tenant>.auth0.com"
   dotnet user-secrets set "Auth0:ClientId" "<client id>"
   dotnet user-secrets set "Auth0:ClientSecret" "<client secret>"
   dotnet user-secrets set "AllowedEmails" "me@example.com"
   ```

   The Auth0 application is a **Regular Web Application**, set up as Vehicle Manager's
   ([Signing in](../vehicle-manager/README.md#signing-in-auth0)), with `http://localhost:5082` and
   `https://localhost:7082` in place of Vehicle Manager's ports: callback `…/callback`, logout `…/Account/SignedOut`.
   It can be another application in the same tenant.
3. **Run** with `dotnet watch` in that folder → <http://localhost:5082>.

`ConnectionStrings:UtilitiesTests` is for the tests: each run creates (and a later run drops) its own throwaway
database on that server. Without it, the database and page tests are skipped.

## Backups, alerts and the heartbeat

All off until configured, so a local copy does none of it. On the server, [deploy/utilities/HOST-SETUP.md](../../deploy/utilities/HOST-SETUP.md)
sets them up:

| What | How | Settings |
|---|---|---|
| Nightly backup | At 04:00 (after the other web apps'), SQL Server backs up `ConnectionStrings:Utilities` into its shared folder; Common's `BackupService` gzips it to `backups/utilities-<UTC>.bak.gz` and keeps 7 | `Backup:Enabled`, `Backup:SqlServerFolder` (required when on), `Backup:SqlServerFolderOnHost` |
| Off-site | Each backup `age`-encrypted to the shared bucket under `utilities/`, by the write-only IAM user `<stack>-utilities` ([deploy/aws/](../../deploy/aws/README.md)) | `Offsite:Bucket`, `Region`, `AccessKeyId`, `SecretAccessKey`, `AgeRecipient` |
| Mac pull | Daily at 09:40 into `~/Backups/Utilities`: `deploy/mac/install-backup-pull.sh utilities` | `deploy/local.env` |
| Alerts | Resend emails when the database doesn't answer for 5 minutes, or backups or off-site copies fail; resolved emails when they recover. `--test-alert` sends one and exits | `Alerts:ResendApiKey`, `From`, `To` |
| Heartbeat | A healthchecks.io ping every 5 minutes while the database answers | `Heartbeat:PingUrl` |

## Privacy

Meter readings, bills, meter serial numbers and account numbers are personal. The repository holds only code and
made-up test data: spreadsheets and PDFs are git-ignored under `src/Utilities/` and `tests/Utilities/`, and the real
ones stay in the app's database and the private notes.
