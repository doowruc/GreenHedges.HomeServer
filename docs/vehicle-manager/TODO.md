# To do

Ideas for future features and improvements, roughly in order of how useful they'd be.

## Move to the home server

Bringing the app into the public `GreenHedges.HomeServer` repository (done: this is it) and running it on the home server, on SQL Server
Express in Docker instead of Azure SQL, at `https://vehicles.<tailnet>.ts.net` (Tailscale Services). The plan, with the
reasoning and the decisions: [HOMESERVER-MIGRATION.md](HOMESERVER-MIGRATION.md). In order:

- [x] **Move an unrelated, untracked DNS export file out of the repository folder** (untracked, not part of the
      app), so it can't be committed or copied across. Gone by 2026-10-23.
- [x] **Local SQL Server for development and tests** (in this repo first):
  - [x] A `compose.yaml` for SQL Server on the Mac (`mcr.microsoft.com/mssql/server` 2025, Developer edition, named
        volume, `127.0.0.1:1433`, sa password in a git-ignored `.env`), run with OrbStack; documented, with LocalDB for
        Windows, in the README's Local database.
  - [x] Database and page tests on a throwaway database per test run (`TestDatabase`: created and migrated on the
        server in `ConnectionStrings:VehicleManagerTests`, refuses Azure SQL; older ones dropped by the next run)
        instead of the real Azure database; the app under test can't reach its own database (`AppFactoryTests`).
        `[DatabaseFact]` still skips without a test SQL Server. CLAUDE.md's Tests section updated. All 272 tests run.
- [ ] **Point local development at the local database** (from the item above); copy data in with backup and restore
      when needed. Documented in the README; switching `ConnectionStrings:VehicleManager` is my call.
- [x] **Import into GreenHedges.HomeServer** (one PR there, 2026-10-23):
  - [x] Import this repo with its history (rewritten into `src/VehicleManager/`, `tests/VehicleManager/` and
        `docs/vehicle-manager/`), merged with `--allow-unrelated-histories`.
  - [x] Rename namespaces and projects to `GreenHedges.HomeServer.VehicleManager` (`.AppHost`, `.Tests`), including
        Razor `_ViewImports`, `RootNamespace`, `InternalsVisibleTo` and the EF migrations; keep the `UserSecretsId`.
  - [x] Package versions into `Directory.Packages.props`; `dotnet-ef` into the root tool manifest; `aspire.config.json`
        to the new AppHost path; projects into `GreenHedges.HomeServer.slnx`.
  - [x] CI: a SQL Server service container in `build-and-test`, so the database and page tests run on every PR; check
        the Aspire AppHost builds there.
  - [x] Docs: README and TODO to `docs/vehicle-manager/` (README rewritten for SQL Server in Docker and the server);
        HomeServer README lists services rather than collectors.
  - [x] CLAUDE.md: a new short root `CLAUDE.md` for the whole repo (build and test, branch/PR/merge rules, nothing
        personal in the public repo, never run deploy scripts, read-only SSH, read `notes/server/SERVER.md` first); this
        one moves to `src/VehicleManager/CLAUDE.md` without its Git section.
  - [x] Ignore `*.xlsx`, `*.json.gz` and `*.bak` under `src/VehicleManager/`, so a spreadsheet or backup can't be
        committed.
- [x] **Ready to run on the server:**
  - [x] Persist ASP.NET data-protection keys under the data folder (else each restart signs everyone out):
        `DataProtection:KeysFolder`.
  - [x] Forwarded headers from `tailscale serve`, so Auth0 gets `https://vehicles.<tailnet>.ts.net/callback` (from
        loopback only; checked against Tailscale's source: it sets `X-Forwarded-Proto`/`-For` and keeps `Host`).
  - [x] Kestrel on `127.0.0.1` only, port from configuration: ASP.NET's default is localhost only; the port comes from
        `ASPNETCORE_URLS` in the env file (README: Running behind a proxy).
  - [x] `/health` endpoint with a database check (replaces "Health-check endpoint" below): anonymous,
        `Healthy`/`Unhealthy`, 10 s timeout.
  - [x] Heartbeat (healthchecks.io) and email alerts through `GreenHedges.HomeServer.Common` for failed nightly backups
        and reminder runs (covers "Alert on failures" below). Done: `Monitoring/` (database unreachable 5 min; nightly
        backups or morning reminders failing, or not run for 26 h); heartbeat while the database answers; `--test-alert`. Decide whether `Common` gets a web-app host variant or the
        app calls its registrations directly. **Decided 2026-10-23:** widen `Common`'s `AddAlerting`/`AddHeartbeat`/
        `AddBackups` to `IHostApplicationBuilder`, so this app calls them as the collectors do and keeps its own
        OpenTelemetry logging.
  - [x] **Decide how Resend is used across the repo.** **Decided 2026-10-23: keep both.** `Common`'s `ResendAlertSender` calls Resend's REST API directly
        (plain-text alerts, no package); this app uses Resend's .NET SDK (`IResend`: backup attachments, reminder
        emails, `FakeResend` in tests). Either keep both (each the simpler tool for its job) or move `Common` onto the
        SDK so there's one client. Decide when the alerts above go through `Common`.
  - [x] Nightly backups through `Common`: `Backups/SqlServerBackupSource` (`BACKUP DATABASE … WITH CHECKSUM,
        COPY_ONLY` into a folder shared with the container, decided 2026-10-23: `.bak`, not a `.bacpac`); `Common` lets
        a source choose its file extension (`.bak.gz`); off-site copies (`<stack>-vehicles`, prefix `vehiclemanager/`, in
        `deploy/aws/offsite.yaml`) and the Mac's pull (`install-backup-pull.sh vehicle-manager`); "Backups failing" and
        "Off-site backup failing" alerts. The emailed JSON backups stay as a user-level copy.
  - [x] **Stop emailing backups** (2026-11-07). The nightly database backups, off-site copies and the Mac's pull cover
        them, and an emailed copy sat unencrypted in the inbox. Removed the 01:00 job, the Settings fields and
        "Email a backup now", the `NightlyBackups` alert, and `UserSettings.BackupEmail`/`LastBackupDate`/`LastBackupHash`
        (migration `RemoveEmailedBackups`). Download and restore under Manage stay.
  - [x] After merging: update the `greenhedges-offsite` stack (the new IAM user), then create its access key (done
        2026-10-23).
- [x] **The server's side** (read and update `notes/server/SERVER.md`; done 2026-10-23):
  - [x] `deploy/sqlserver/` (deployed 2026-10-23, PR #22): `compose.yaml` (pinned image tag, Express edition, memory limit about 1.5 GB,
        `127.0.0.1:1433`, data in `/var/lib/sqlserver`, a backups folder shared with the app) and `HOST-SETUP.md`.
        The backups folder (`/var/lib/sqlserver/backups`, `/var/opt/mssql/backups` in the container): owner uid 10001
        (`mssql`), group `sqlbackups` (the app's account joins it), mode `2770` (setgid), as SQL Server writes files
        `0660`; `deploy-sqlserver.sh` installs and checks it;
        `sa` only for setup, a `vehiclemanager` login owning only its own database.
  - [x] Tailscale Services, one-off: tag the server, an access rule for `svc:vehicles` on 443, auto-approval of the
        server as a host: `deploy/TAILSCALE-SERVICES.md` (done).
  - [x] `deploy/vehicle-manager/` (PRs #23 and #24): `vehiclemanager.service` (systemd, `Type=notify`
        via `AddSystemd`, hardened, after Docker, group `sqlbackups`), `setup-database.sh` (database, login, connection
        string; the password never leaves the host) and
        `HOST-SETUP.md` (account, `/opt` and `/var/lib/vehiclemanager`, `/etc/vehiclemanager/env`,
        `tailscale serve --service=svc:vehicles --https=443 127.0.0.1:<port>`).
  - [x] `deploy/deploy.sh vehicle-manager` (and `deploy/vehicle-manager/deploy.sh`).
  - [x] Auth0: add the `https://vehicles.<tailnet>.ts.net` callback and signed-out URLs (keep localhost for development).
  - [x] Personal setup (Auth0 tenant, port, healthchecks check) in `notes/vehicle-manager/NOTES.md` of
        `GreenHedges.HomeServer.Notes`, never the public repo.
- [x] **Switch over** (done 2026-10-23; the steps are §3 of `deploy/vehicle-manager/HOST-SETUP.md`, done before the first start): a `.bacpac` export from Azure SQL imported into the server's container (every table, including
      `UserSettings` and `SentReminder`); compare with the app's backup and the dashboard figures; then use only the
      server, and stop running a local copy against real data (Coravel jobs would send twice).
- [ ] **Tidy up:** after a couple of weeks (from about 2026-11-07), keep the `.bacpac` with the Mac's backups and delete the Azure SQL database
      and server; bundle this repository to `~/Backups/OldRepos` and delete it on GitHub.

## New features

- [x] **MOT, tax, insurance and service reminders.** Add due dates for each vehicle (MOT, VED, insurance renewal,
      next service). Show what's coming up on the dashboard, and email a reminder about 30 days and 7 days before,
      using the existing Coravel and Resend setup.
  - [x] Optional: look up MOT and tax due dates from the registration number using the DVLA Vehicle Enquiry API and
        the DVSA MOT History API (both free with an API key). Each is optional; messages name only the ones set up.
    - [x] Register for the DVSA MOT History API and add its four `MotHistory:*` settings.
    - [ ] Register for the DVLA Vehicle Enquiry Service once it reopens (registration was closed in October 2026)
          and add `Dvla:ApiKey`, so tax dates are looked up too.
  - [x] MOT history on the vehicle page: an MOT tab listing every test with its defects and advisories (kept in step
        with the DVSA on each check, and in the backup), a mileage chart whose points scroll to their test, and
        "Previous owner" badges for tests before the purchase date. Header links check the MOT and tax separately.
  - [x] Use the MOT tests' mileages in the mileage trend, alongside the fill-ups'.
  - [ ] Check the MOT tests' recorded mileages against the fill-up odometer readings, and flag big mismatches.
  - [x] Service due by mileage as well as date, estimated from the recent miles per month.
- [x] **Service history** for each vehicle: date, mileage, garage and location, and whether it was under a previous
      owner (ticked automatically for dates before the purchase date). A service interval (months and/or miles) on the
      vehicle sets the next service's due date and mileage when its latest service is added. The history is a
      DataTable with red badges for services later than the interval after the one before.
- [x] **Running costs other than fuel** (2026-12-04). One `Expense` table for servicing, tyres, repairs, disposables and tax.
      This makes pence per mile a true total cost of ownership rather than fuel only.
  - [x] **Expenses** (2026-12-03): an `Expense` per invoice or receipt (date, supplier, invoice number, optional
        mileage with Estimate, notes) with `ExpenseLine`s (kind: labour, part or fee; category; description; part
        number; quantity; net and VAT as printed), on the vehicle's Expenses tab, in the backup. Insurance isn't a
        category (premiums are on the policies). A service's cost is an expense with Servicing lines, rather than a
        cost on the service record.
  - [x] **Expenses for an MOT** (2026-12-04): an expense can link to one of the vehicle's MOT tests (picked for
        an MOT line on the test's date or up to 14 days after it); the MOT tab shows each test's MOT and other costs.
  - [x] **Expenses for a service** (2026-12-04): an expense can link to one of the vehicle's services, picked the
        same way for a Servicing line; the service history has a Cost column.
  - [x] **Cost of ownership on the dashboard** (2026-12-04): fuel, maintenance (servicing, repairs, tyres,
        disposables, other) and annual costs (MOT, tax, breakdown cover and the insurance share, spread over what they
        cover) in the spending card's bars (with a choice of vehicle), year on year and table. Parking & tolls and
        Cleaning dropped as categories; a tax line covers 12, 6 or 1 months.
  - [x] **Pence per mile** (2026-12-04): the cost of ownership over the miles driven, from odometer readings
        (fill-ups, MOTs and services), on the dashboard's vehicle cards (with the cost) and in its yearly table.
  - [x] **Expense mileages as odometer readings** (2026-12-04): an expense's mileage, unless estimated, counts for the
        Estimate button, the mileage trend (services now too) and pence per mile, all from one set of readings.
- [x] **Insurance policies.** Record each vehicle's policies: insurer, policy number, cover (comprehensive, third
      party…), start and end dates, cost, excess, named drivers and notes. The current policy's end date sets the
      existing insurance renewal reminder (30 and 7 days before) instead of a date typed separately, and its cost
      feeds the running costs above. No lookup:
      the Motor Insurance Database has no API for individuals (askMID is a manual check under its user agreement;
      programmatic access is for insurers, brokers and fleets through the MIB), so it's entered by hand; a link to
      askMID on the vehicle page is enough for an occasional check.
  - [x] Policies belong to an owner, with the vehicles they cover over time (switching car mid-term, with its
        adjustment; multi-car policies), on an Insurance page and each vehicle's Insurance tab, with a cost chart per
        vehicle (actual or per year). A vehicle's renewal reminder comes from the latest policy it's on at the end.
  - [ ] Premiums in the running costs, once there are any.
  - [ ] A link to askMID on the vehicle page.
- [x] **Vehicle lifecycle.** How and when a vehicle went (sold, part exchanged, written off, scrapped) and what it
      fetched, with its purchase price: from then it's out of reminders, lookups, the dashboard and new fill-ups and
      policies, under Previous vehicles, with its history kept.
- **No PDF uploads or receipt photos** (decided 2026-12-04): invoices, policy documents, V5Cs and fill-up receipts
  stay in Dropbox, not in the app.
- **No export** (decided 2026-12-04): the app is the master copy of the data, and the nightly backups are its copies.
- [x] **Partial fill-ups** (2026-12-04). A "Partial fill" flag on `FuelEntry` (the trip isn't reset at one), so real
      MPG and pence per mile are worked out from one full fill to the next and a partial fill doesn't skew them. Still
      total miles ÷ total gallons.

## Smaller improvements

- [x] **Vehicle page tabs:** Fuel, Services and MOT on separate tabs, the active one kept in the address (`?tab=`) and
      when switching vehicle. Services and MOT have the 12 months / all time switch and a mileage chart, with previous
      owners' readings shown differently.
- [x] **Tidier menus and buttons:** the theme choice is a Theme item in the user menu; Add fill-up moved from the menu
      bar onto the Fuel Log page, the Fuel tab and the dashboard cards (with Add service beside it); small buttons,
      selects and pills (period toggle, station fuel types) throughout.
- [x] **Back buttons instead of breadcrumbs:** the station list and station page have a Back button in the header (the
      station page's returns to wherever it was opened from); form pages rely on Cancel. Every form's Cancel and Back
      is an outlined button rather than a link.
- [x] **Odometer sanity checks on the fill-up form** (2026-12-05): warn (not error) when the odometer is lower than the
      previous fill-up's or higher than the next one's, or when trip miles and the odometer change since the last full
      fill-up are more than 10 miles apart; as you type, and once more on save (Save anyway).
- **No prefilled fill-up form** (decided 2026-12-05): the brand, station and price start blank, picked fresh each
  time (the vehicle and today's date already default).
- **No station comparison** (decided 2026-12-05): the cheapest stations come from PetrolPrices.com, with today's
  prices; the station pages keep their own price history.
- [x] **Fuel spending on the dashboard:** spend each month (last 12 months) or year (all time), stacked by vehicle, and
      a year-on-year chart of each year's running total, with a table of yearly totals and the change on the year before
      (this year against last year to the same day). Now the cost of ownership (above).
- [x] **Installable on a phone (PWA):** a manifest and icons so it opens like an app from the home screen. *Done
      2026-10-24: favicon (tabs), Apple touch icon, `site.webmanifest` (`standalone`, "Vehicles"); no service worker, as it
      needs the server anyway.*

## Technical improvements

- [x] **Edit conflict warnings now show on every edit page:** the vehicle and owner pages hid "someone changed this
      after you opened it", because the validation summary was inside the prefixed form partials. Fixed and tested.
- [x] **One type per file** throughout, now a rule in CLAUDE.md.
- [x] **Shared DataTables setup:** `data-table.js` and `_DataTableStyles`/`_DataTableScripts` serve both the fuel log
      and the service history, so a new table follows the same pattern.
- [x] ~~**Develop against a local database again,**~~ *Done as Move to the home server's first step: SQL Server in Docker (`compose.yaml`), the tests on it.* Was: instead of the Azure one. It must stay SQL Server, because the
      model relies on it (`rowversion` concurrency, the unique index that counts NULLs as equal, `date` columns,
      retry-on-failure). Support all three platforms, with a setup for each:
  - Windows: SQL Server Express LocalDB (`(localdb)\MSSQLLocalDB`), which comes with Visual Studio or as a small
    separate install.
  - Mac and Linux: SQL Server in a container (Docker or Podman, the `mcr.microsoft.com/mssql/server` image; on Apple
    Silicon it runs under Rosetta in Docker Desktop). Not Azure SQL Edge, which has been retired.
  - Choose by the `ConnectionStrings:VehicleManager` user secret, as now. Document each setup in the README, maybe
    with a `compose.yaml` for the container.
  - Database tests would then run locally too (still as throwaway `test|…` users). Use backup and restore to copy
    real data between the Azure and local databases.
- [x] **Persistent logging, with OpenTelemetry.** Logs only went to the console, so a failed nightly job
      (`ScheduledBackups`, `ScheduledReminders`) or a page exception was lost once the terminal closed. OpenTelemetry
      (OTel) logs, traces and metrics are sent over OTLP, so the destination can change without changing code.
  - [x] Locally, with the Aspire dashboard: `VehicleManager.AppHost` runs the app alongside the dashboard (no Docker
        needed). The app sends telemetry only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, as the AppHost does; plain
        `dotnet watch` and the tests stay console-only. Logs go through `builder.Logging.AddOpenTelemetry`, so existing
        `ILogger` calls are kept; traces cover ASP.NET Core, `HttpClient` (Resend, DVLA, DVSA) and SQL Client; each
        nightly job run is a trace with a span per user. Logs no longer carry registrations or emails, and the DVSA's
        request URLs are redacted in traces.
  - [x] ~~Grafana Cloud~~ The home server's own Grafana instead (no third party): the telemetry stack
        (`deploy/telemetry/`: Alloy into Loki, Tempo and Prometheus) receives OTLP on the server, and the systemd unit
        sets `OTEL_EXPORTER_OTLP_ENDPOINT`. The setup moved into Common.Web for both web apps, and the Aspire AppHost
        went. Grafana's alerting could later cover what `Monitoring/` doesn't.
- [x] **Log more of what matters** (2026-12-05). Sign-ins and access-denied attempts (`AllowedUsers`), restores and imports
      (counts of rows), merges of brands/stations, concurrency conflicts in `TrySaveEditAsync`, and unhandled
      exceptions via the `/Error` page with its request id. *Sign-ins, conflicts and the Error page's reference (the
      trace id; ASP.NET already logs the exception) are in Common.Web, so every web app has them.*
- [x] **Alert on failures.** *Done with the move to the home server (Monitoring/): failed or missing nightly backup and reminder runs alert by email; there's no weekly "all OK", as the heartbeat covers silence.* Email (via Resend) or alert when the nightly backup job fails for any user, instead of
      only logging it. Optionally a weekly "all OK" summary so silence isn't mistaken for success.
- [x] ~~**Health-check endpoint**~~ *Moved to Move to the home server (`/health`).* (`AddHealthChecks` with a database check), if the app is ever hosted somewhere other
      than locally.
- [ ] ~~**CI on GitHub Actions:**~~ *Comes with GreenHedges.HomeServer's CI after the import, with a SQL Server service container so the database tests run there too.* build (0 warnings) and run the unit and page tests on each push. Database tests skip
      without a connection string, so they can stay local.
- [x] **Dependency checks** (2026-12-06): Dependabot (`.github/dependabot.yml`) for NuGet, npm and the CI workflow's
      actions, weekly, minor and patch updates grouped. CI already fails on a NuGet vulnerability advisory.
- [x] **Front-end libraries from npm, not a CDN** (2026-12-06): Bootstrap, Bootstrap Icons, Chart.js, DataTables and
      jQuery validation come from Common.Web's `package.json` (so Dependabot updates them), copied into its
      `wwwroot/lib` at build, rather than from jsDelivr. A compromised CDN could have run script in the signed-in
      pages; that, not exposure, was the real risk (in place of Subresource Integrity hashes on the CDN tags).
- **No security headers or rate limiting** (decided 2026-12-05): the apps are private, reached only by me through
  Tailscale and behind Auth0 and the allowed list, and nobody else can put anything on their pages. The uploads are
  size-limited already (import 10 MB, restore 20 MB, ASP.NET's 30 MB cap).
- [ ] ~~**Deployment**~~ *Replaced by Move to the home server (the home server, not Azure).* Was: if it's ever hosted: Azure App Service with settings in Key Vault or app settings, a managed
      identity for Azure SQL instead of a SQL password, and applying migrations as a deploy step rather than at
      startup.
