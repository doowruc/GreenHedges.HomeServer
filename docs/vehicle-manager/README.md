# Vehicle Manager

*Part of [GreenHedges.HomeServer](../../README.md); formerly the private repository `doowruc/VehicleManager`. Code
in `src/VehicleManager/`, tests in `tests/VehicleManager/`, backlog in [TODO.md](TODO.md), and the move onto the home
server in [HOMESERVER-MIGRATION.md](HOMESERVER-MIGRATION.md).*

A .NET 10 Razor Pages app for tracking the vehicles I own and their fuel history.

## Running it

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
cd src/VehicleManager/GreenHedges.HomeServer.VehicleManager
dotnet run
```

The app needs a SQL Server database (Azure SQL, or the [local one in Docker](#local-database-sql-server-in-docker)) and
Auth0 sign-in, so set both up first (see below). Then open
http://localhost:5080. The tables are created on first run, and any pending schema migrations are
applied each time the app starts.

### Logs and traces (Grafana)

The app sends telemetry over OpenTelemetry (OTLP) only when `OTEL_EXPORTER_OTLP_ENDPOINT` is set. On the server, its
systemd unit points it at the telemetry stack ([deploy/telemetry/](../../deploy/telemetry/HOST-SETUP.md)), so its logs,
traces and metrics are in Grafana (**Explore** → **Logs**, **Traces** or **Metrics**, `service_name` =
`VehicleManager`). Plain `dotnet run`/`dotnet watch` and the tests log to the console only; to see telemetry locally,
run the stack on the Mac as in that page's "Updating" section and set the endpoint. Each nightly job run is a trace
with a span per user, with the database, email and DVLA/DVSA calls under it. Logs carry Auth0 user ids rather than
emails or registrations, and registrations are taken out of the DVSA request URLs in traces.

Besides errors, it logs what's worth finding later: each sign-in (a refused one as a warning, with why), restores and
imports with their counts, fuel brand and station merges, and edits refused because someone else changed the record
first (by ids, never names). An unhandled error is logged by ASP.NET; the Error page shows a **Reference**, the
request's trace id, to find it in Grafana (search the logs or **Traces** for it).

## Database (Azure SQL)

Data is stored in an Azure SQL Database (SQL Server). To set one up:

1. In the [Azure portal](https://portal.azure.com), create a **SQL database**. The free offer
   ("Apply free offer" on the create page) is plenty for this app. Create a new server with
   **SQL authentication** and note the admin login and password.
2. On the server's **Networking** page, allow public access and add your client IP address to the
   firewall rules.
3. Store the connection string in user secrets, from the `src/VehicleManager/GreenHedges.HomeServer.VehicleManager` folder:

   ```bash
   dotnet user-secrets set "ConnectionStrings:VehicleManager" "Server=tcp:<server>.database.windows.net,1433;Initial Catalog=<database>;User ID=<login>;Password=<password>;Encrypt=True;Connection Timeout=60;"
   ```

A free or serverless database pauses when idle. The first request after a pause can take up to a
minute while it resumes; the app retries automatically. Azure backs the database up automatically
and can restore it to an earlier point in time.

Every table has audit columns: `AddedDate`, `AddedBy`, `ModifiedDate` and `ModifiedBy` (UTC times
and Auth0 user ids, set automatically when rows are saved), and a SQL Server `rowversion` column,
`RowVersion`. If you save an edit to something that was changed after you opened it (e.g. in
another tab), you're warned instead of overwriting the other change.

## Local database (SQL Server in Docker)

For the tests, and to develop without touching the Azure database, run SQL Server locally in a container. On a Mac,
install [OrbStack](https://orbstack.dev) (`brew install --cask orbstack`, then open it once) or Docker Desktop; the
image is x86 only, so on Apple Silicon it runs under Rosetta (OrbStack does this by default; in Docker Desktop turn
on *Use Rosetta for x86/amd64 emulation*). On Windows, SQL Server Express LocalDB (`(localdb)\MSSQLLocalDB`) works
too.

1. From the repo root, copy `.env.example` to `.env` and set a strong `MSSQL_SA_PASSWORD` (`.env` is git-ignored).
2. Start it (`compose.yaml`: SQL Server 2025 Developer edition, on `localhost:1433` only, data kept in a named volume):

   ```bash
   docker compose up -d --wait
   ```

3. Tell the tests where it is, from the `src/VehicleManager/GreenHedges.HomeServer.VehicleManager` folder (use the password from `.env`):

   ```bash
   dotnet user-secrets set "ConnectionStrings:VehicleManagerTests" "Server=localhost,1433;Database=master;User ID=sa;Password=<password>;TrustServerCertificate=True"
   ```

Then `dotnet test` (from the repo root) runs everything, including the database and page tests. `docker compose stop` stops it; `docker compose down -v` also deletes its data.

**Developing against it** instead of Azure: point the app's own connection string at a database on it (created and
migrated on the next run), then copy your data in with **Backup** from the Azure-backed app and **Restore** into the
local one (sign in as the same user):

```bash
dotnet user-secrets set "ConnectionStrings:VehicleManager" "Server=localhost,1433;Database=VehicleManager;User ID=sa;Password=<password>;TrustServerCertificate=True"
```

This replaces the Azure connection string in your user secrets, so keep a copy of it first. While the app runs
locally against real data, its reminders still send email.

## Signing in (Auth0)

Every page requires signing in with Auth0. In the Auth0 dashboard, create a **Regular Web
Application** and set:

| Setting | Value |
|---|---|
| Allowed Callback URLs | `https://localhost:7080/callback, http://localhost:5080/callback` |
| Allowed Logout URLs | `https://localhost:7080/Account/SignedOut, http://localhost:5080/Account/SignedOut` |

Then store its settings in user secrets, from the `src/VehicleManager/GreenHedges.HomeServer.VehicleManager` folder:

```bash
dotnet user-secrets set "Auth0:Domain" "<your-tenant>.auth0.com"
dotnet user-secrets set "Auth0:ClientId" "<client id>"
dotnet user-secrets set "Auth0:ClientSecret" "<client secret>"
dotnet user-secrets set "AllowedEmails" "me@example.com; someone@example.com"
```

`AllowedEmails` lists who may use the app (separate addresses with `;` or `,`; case doesn't
matter). Signing in isn't enough: the account's email must be on the list **and verified** in
Auth0, otherwise you see an "Access denied" page. Changes to the list apply on the next request.
If you create a user in the Auth0 dashboard, make sure its email ends up verified (e.g. via the
verification email).

Each signed-in user has their own owners, vehicles and fill-ups, and can't see anyone else's.

**Data from before per-user data was added** belongs to nobody until it's claimed. Name who
should get it, then sign in as that person (sign out first if you're already signed in):

```bash
dotnet user-secrets set "ExistingDataOwner" "me@example.com"
```

On that user's next sign-in (with that email verified and on the allow-list) all unclaimed
owners and vehicles, with their fill-ups, become theirs. After that the setting does nothing and
can be removed.

User secrets are only read in Development. Elsewhere, use environment variables
(`ConnectionStrings__VehicleManager`, `Auth0__Domain`, `Auth0__ClientId`, `Auth0__ClientSecret`,
`AllowedEmails`, `ExistingDataOwner`, `Resend__ApiKey`, `Resend__From`). The app won't start
without them.

### Running behind a proxy (the home server)

Setting it up on the server, step by step: [deploy/vehicle-manager/HOST-SETUP.md](../../deploy/vehicle-manager/HOST-SETUP.md).
The systemd unit sets the address (`127.0.0.1:5080`), the keys folder and the backup folders; the env file holds the rest.

On the server the app listens on localhost only and is published on the tailnet by Caddy (`deploy/caddy/`), which
handles HTTPS:

- **Address:** ASP.NET listens on `localhost` by default; set the port with `ASPNETCORE_URLS=http://127.0.0.1:<port>`.
- **Forwarded headers:** `X-Forwarded-Proto` and `X-Forwarded-For` are trusted from a proxy on the same machine only,
  so the app sees the original `https://…` address (which Auth0's callback needs) and the caller's tailnet address.
- **Keys:** set `DataProtection__KeysFolder` (e.g. `keys`, under the working directory) so the keys protecting the
  sign-in cookie and forms survive restarts and deploys. Without it, ASP.NET keeps them in the user profile.
- **Health:** `GET /health` answers `Healthy` (200) when the database is reachable, else `Unhealthy` (503), without
  signing in.

### Alerts and heartbeat

Shared with the home server's collectors. Each is off until configured (environment variables on the server, user
secrets locally):

```
Alerts__ResendApiKey=re_...
Alerts__From=VehicleManager <alerts@example.com>
Alerts__To__0=you@example.com
Heartbeat__PingUrl=https://hc-ping.com/<uuid>
```

| Email subject | Meaning |
|---|---|
| **Database unreachable** | The database hasn't answered for 5 minutes. Pages and the scheduled jobs fail until it's back. |
| **Morning reminders failing** | The latest morning MOT/tax check and reminder run failed for some users, or none has completed for 26 hours. |

Each PROBLEM email is followed by one RESOLVED email, including across restarts (open alerts are kept in
`alert-state.json` in the working directory). Job alerts wait while the database is failing. The heartbeat pings
healthchecks.io every 5 minutes while the database answers, so a stopped app, server or database shows there.
`--test-alert` (e.g. `dotnet run -- --test-alert`) sends a test email and exits. The checks run outside Development
only (set `Alerts:Monitor` to `true` to try them locally): they ask the database every minute, which would keep a
pausing Azure database awake. Thresholds:
`Alerts:DatabaseDownAfter`, `Alerts:JobOverdueAfter` in `appsettings.json`.

Auth0 posts the sign-in result back to the app, which needs `Secure` cookies. Chrome, Edge and
Firefox allow those on `http://localhost`, but Safari doesn't. If you use Safari, run the https
profile instead: `dotnet watch -lp https`, then open https://localhost:7080.

As a second layer on top of the allow-list, disable sign-ups (and any social connections you
don't use) for the application in Auth0.

## Features

**Owners** – managed from **Owners** in the navigation bar. Names must be unique, and an owner
can't be deleted while they still own vehicles. Each can have their driving licence's driver number (16 characters,
checked against the GB format and stored without spaces) and its date of first issue; the list shows how many years
they've held it.

**Claims** (on an owner's page: click their name in **Owners**) – each insurance claim the owner made: the vehicle
(any of yours, previous ones too), the date, the type (accident, for now), who was at fault (the owner, the other
party, or both), its total value, and the policy it was on. The policy is optional, for claims from before the
policies recorded; it must be the owner's and cover the date, and the form picks the one that covered the vehicle then.
The page counts the claims in the last 5 years and how many were at fault (what insurers ask), and a policy's page lists
its claims. An owner with claims can't be deleted; deleting a vehicle deletes its claims (dispose of it instead to keep
them); deleting a policy keeps its claims, without the policy.

**Pre-renewal** (from an owner's page, or the Insurance page) – what a renewal quote asks for, for one policyholder:
the renewal date (when their current policy finishes, or a date you choose), the claims to declare if the insurer asks
about the last 3, 4 or 5 years (a claim counts if it's within that many years before the renewal date; one exactly that
long before doesn't), how many full years they'll have held their licence by then, and their driver number, in full, in
its usual 5/6/5 groups and in the five sections comparison sites ask for, each with a copy button. The same follows
for each owner who is a named driver on their current policy (or latest, if none is in force), so a partner's claims
and licence are there too.
Below them come the vehicles on the policy (those still on it at its end; with no policy, the owner's current ones),
for the current value quotes ask for: the mileage now (the latest odometer reading moved on at its recent rate, to the
nearest 100), the estimated miles per year at that rate (also to the nearest 100), copy buttons for them and the registration, links to the Parkers, Auto Trader and What Car? valuation
pages, a form to save a value (date, mileage, value, type: private, retail, trade or part exchange; an optional
grade: poor, average or good; and source), and a table of the latest values by type and grade: each site's figure,
their average, and the previous round's average with the change. A round is the values within 30 days of its newest
one, so this year's lookups are compared with last year's.

**Vehicles** – owner, type, fuel type, make, model, registration number, registration date, the date the registration transferred (from the V5C), purchased date and price,
when the MOT, tax and service are next due (see [Reminders](#reminders-mot-tax-insurance-and-service); insurance comes
from its policies), and how often it's serviced (every so many months and/or miles).

**Previous vehicles** – **Dispose of** on a vehicle's page records how it went (sold, part exchanged, written off or
scrapped), when, and optionally what it fetched (sale price, part-exchange value, insurance payout or scrap value;
with the purchase price, the page shows what it lost). It can't go before it was bought or before its last fill-up.
From that date it has no due dates or reminders, isn't looked up with the DVLA or DVSA, has no dashboard card, isn't
offered for new fill-ups or insurance policies (or carried over on a renewal), and can't have a fill-up after it.
Its history stays: its page, fill-ups, services, MOTs, policies and the spend charts. The Vehicles list shows it under
**Previous vehicles** (collapsed). If it's still on a policy past that date, its page says so. **Undo disposal**, on
the same page, makes it current again.

**Service history** (per vehicle, on its page) – each service's date, mileage, garage and garage location, and
whether it was under a previous owner (e.g. from the service book). That's ticked for you when the date is before the
vehicle's purchased date. The list is sortable and searchable, 10 to a page, and its Notes column has badges: "Previous
owner", and in red, when a service was later than the interval after the one before it (e.g. "3 months late",
"5,000 miles over"). The
form starts from today and the latest odometer reading, and suggests garages (and their locations) used before.
For a service whose mileage wasn't recorded, **Estimate** (next to the mileage, once there's a date) fills in an
estimate from the vehicle's other odometer readings (fill-ups, MOTs, other services, expenses, and 0 at first registration):
in proportion between the readings either side of the date, or, before or after all of them, at the rate the miles
were going up at that end. It says what it went by, so you can check it before saving, and ticks **Mileage
estimated**, which shows as an "Estimated mileage" badge in the list. Estimated mileages aren't used for other estimates.
When you add the vehicle's latest service, the next service's due date and mileage are worked out from it and the
service interval (e.g. serviced 01/10/2026 at 45,000 miles, every 12 months or 10,000 miles → next due 01/10/2027
or at 55,000 miles). An interval that isn't set leaves that due value alone. Adding an older service, or deleting
one, doesn't change them; editing the latest one's date or mileage works them out again.

**Expenses** (per vehicle, on its page) – what's spent on it besides fuel and insurance, one invoice or receipt at a
time: date, supplier or garage (suggested from those used before, including service garages), optional invoice number,
mileage (optional, as invoices often leave it out, with the same **Estimate** button as services; a mileage read off
the odometer counts as a reading for the estimates, the trend and pence per mile) and notes. Each has
one or more **lines**, in the invoice's order: kind (labour, part or fee), category (MOT, servicing, repair, tyres,
disposables such as wipers and washer fluid, tax, breakdown cover or other), description, optional part number, quantity, net amount
and VAT. The net amount is the line's total before VAT, as printed (not a unit price), and the VAT is as printed too
(it's rounded line by line, and an MOT has none); **20%** fills it in from the net amount. The form shows the
running net, VAT and total, to check against the invoice. So a garage bill for an MOT and new brakes is one expense
with an MOT labour line, a repair labour line and a part line per part; a year's tax is one fee line. A tax line
also says how long it **covers** (12, 6 or 1 months: a monthly direct debit is a line a month). Parking, tolls and
cleaning aren't categories: they're the cost of using a vehicle, not of having it. The
Expenses tab lists them (sortable and searchable, with the last 12 months / all time switch and their total), and
each one's description opens all its lines. Insurance isn't a category: premiums are on the policies.

An expense can be for one of the vehicle's **MOT tests** (the **MOT test** choice on the form, with the DVSA set up).
With an MOT line on the invoice, the form picks the test on its date or in the 14 days before (a retest or the
paperwork can come later), until you pick one yourself; choosing a test fills in an empty mileage from the test's
reading. The MOT tab then shows what each test cost, e.g. "Garage: MOT £50.00 · other work £120.00", which opens the
expense's lines, and the expense's lines say which MOT it was for. If the DVSA drops a test, its expenses stay,
without the link.

In the same way, an expense can be for one of the vehicle's **services** (the **Service** choice, picked for a
Servicing line; a service's estimated mileage fills in as an estimate). The service history's **Cost** column shows
each linked expense's total, which opens its lines. Deleting a service keeps its expenses, without the link.

**Insurance** (**Insurance** in the navigation bar) – policies belong to an owner (the policyholder), with the
vehicles they cover recorded against them. Each policy has its start and end (date and time, as on the schedule: UK
policies switch over at a set minute, e.g. 00:00 to 23:59 a year later), insurer, policy number, cover (comprehensive;
third party, fire and theft; or third party only), premium, total excess, no claims bonus (years, and whether it's
protected), named drivers (ticked from your other owners, plus any others typed in) and notes. A renewal keeps the
named drivers. A new policy's form starts at 00:00 today and ends at 23:59 the day before a year
on. The Insurance page
lists them all (or one owner's), newest first, marking the ones in force "Current" and those yet to start "Upcoming".
A policy's own page shows the vehicles it covers and when. **Switch vehicle** records a change of car part way
through: the old car's cover ends when the new one's starts, with the insurer's adjustment (a charge, or minus a
refund). **Add vehicle** puts another car on it alongside (a multi-car policy). **Renew** starts the next policy where
it ends (00:00 the next day, after an end at 23:59), for a year, with the same owner, insurer, cover, excess, drivers,
protection and the cars on it at its end, and a year more no claims bonus (change it if you claimed).

A vehicle's insurance renewal date is the last day of the latest policy it's on when that policy ends (the day
before, for one ending at 00:00), so its badge, the dashboard and the reminders count down to it, and a car switched
off a policy (e.g. sold) isn't reminded about it. The vehicle page's **Insurance** tab lists the policies that
covered it, with links to them. The insurance cost chart (on the Insurance page, and each vehicle's tab) has a line
per vehicle: each point its time on a policy, costing its share of the premium (by time on the policy, so a car on
for 8 months of 12 costs two thirds, and two cars on all year half each) plus its own adjustment. It switches between
that (**Actual**, the default) and the same rate for a year (**Per year**), so a few months on a policy compares
fairly. An owner holding policies can't be deleted. Restoring a backup made before policies existed works, but its
typed-in insurance renewal dates are dropped: add the policies instead.

Registration numbers are normalised to upper case and must be unique (per user). Vehicles that existed before
owners were added are assigned to an "Unassigned" owner; rename it or reassign the vehicles.

**Fuel Log** (per vehicle) – date, fuel brand and station, litres, cost per litre, optional
voucher discount per litre, and trip computer figures (average MPG, trip miles, range, odometer).
The brand and station start blank (with suggestions as you type), and the form shows the total cost,
real MPG and odometer change as you type. For a **split fill-up** (topped up at two stations),
click **Add another station** to record each brand and station in order; lists show them as
"Shell + Sainsbury's" / "Meadowbank + Hill Top".

**Partial fill-ups:** tick **Partial fill** when you don't fill to full, and don't reset the trip computer. A partial
fill-up shows a *Partial* badge and has no real MPG or pence per mile of its own; the next full fill-up's cover
everything since the last full tank (its trip miles over its litres plus the partial ones', and the same for cost),
with hover text giving the tank's litres and cost. Its form's preview adds the partial litres too. Averages leave out
the latest partial fill-ups until a full one follows them, and the MPG chart's dash line skips them. Fill-ups are full
unless ticked, so imports and earlier backups are full fill-ups.

**Odometer checks:** as you type, the form warns when the odometer is lower than the previous fill-up's, higher than
the next one's (adding or editing an older fill-up), or more than 10 miles away from the trip miles' change since the
last full fill-up (where the trip was reset). Saving a reading like that brings the form back once with the warnings
and a **Save anyway** button; change anything checked and it's checked again. Nothing is refused, as a reading can be
right (e.g. after a replaced instrument cluster).

**Fuel Brands** – under **Manage** in the navigation bar (per user): rename, merge duplicates (e.g. a
misspelling) into the right one, or delete unused ones. Each fuel brand has its own **Stations** page
(e.g. Fuel Brands › Shell) to rename, merge or delete that brand's stations. Every station belongs to a
brand, so one location can have several stations (e.g. Riverside for Asda and for Morrisons); a fill-up
records the station, and its brand comes from the station. New brands and stations are added by typing
them on a fill-up; names match ignoring case. The fill-up form suggests every brand; the station box
is enabled once a brand is entered and suggests only that brand's stations (none for a new brand). If a station is rebranded, record it as a new station so earlier fill-ups keep the old brand.
Merging a fuel brand moves its stations to the other brand, combining any with the same name.

**Calculated figures** (not stored, always worked out from the raw data):

| Figure | Formula |
|---|---|
| Total cost | litres × (price per litre − voucher) |
| Real MPG | trip miles ÷ (litres ÷ 4.54609) – UK gallons; after partial fill-ups, their litres too |
| Dash vs real | trip computer MPG − real MPG (red = dash is optimistic) |
| Pence per mile | total cost ÷ trip miles (fuel only; the dashboard's is the cost of ownership); after partial fill-ups, their cost too |
| Average MPG | total miles ÷ total gallons (weighted, not an average of averages), over full fill-ups with their tanks |

**Dashboard** – a **Coming up** list of anything due within 30 days (or overdue), the **cost of ownership**, then one
card per vehicle with its due dates, MPG, cost of ownership, pence per mile, odometer and last fill-up (for the last 12
months or all time). Cost of ownership is three
things: **fuel** (fill-ups), **maintenance** (expense lines for servicing, repairs, tyres, disposables and other) and
**annual** costs (MOT, tax and breakdown cover lines, and each vehicle's share of its insurance). Annual costs are
spread over what they cover, by day: insurance over the policy, a tax line over its months, MOT and breakdown cover
over the year from the invoice, and only the part up to today counts. Its bars show each month (last 12 months) or
year (all time) stacked by the three, for all vehicles or the one chosen; a year-on-year chart shows each year's
running total, and a table each year's fuel, maintenance, annual and total, its pence per mile, and the change on the
year before (this year against last year to the same day). **Pence per mile** is the cost of ownership over the miles
driven, from the odometer readings (fill-ups, MOTs, services and expenses, not estimated mileages; the mileage between readings
goes up evenly by day). It covers only the time between the first and last readings and the first and last fill-ups
(so MOTs from before the fuel log don't add miles with no fuel), while the vehicle was yours, and the costs over that
time: a fill-up counts towards the miles before it, the fuel it puts back. It needs readings at
least 28 days apart.
**Vehicle page** – due dates (coloured by how soon they are), then tabs: **Fuel** (last-12-months / all-time stats, an MPG and fuel-price chart, and the full log),
**Services** (the service history), **Expenses**, **MOT** (with the DVSA set up) and **Insurance** (the policies that covered it, its cost chart, and its values, to edit or delete).
The address bar follows the tab (`?tab=insurance`), so a refresh stays on it.
**Fuel Log page** (`/FuelLog`) – all fill-ups, filterable by vehicle and year.
**On a phone** – in Safari, **Share → Add to Home Screen** gives a "Vehicles" icon (the car from the menu bar)
that opens it like an app, without the browser's toolbars. Browser tabs and bookmarks show the same icon.
**Light / dark mode** – follows your system setting by default; pick Light, Dark or System from the
account menu (top right) under **Theme**. The choice is remembered per browser.

## Reminders (MOT, tax, insurance and service)

Each vehicle has four optional due dates: MOT, tax and service, set on its edit form, and insurance renewal, the
last day of its latest insurance policy (see Insurance above).
They show on the vehicle's page and dashboard card and, when due within 30 days or overdue, in the dashboard's
**Coming up** list.

**Service by mileage** – a service can also be due at a mileage, and is due at the date or the mileage, whichever
comes first. The mileage's date is estimated from the odometer readings: fill-ups, MOT tests (with the DVSA set up),
and services and expenses whose mileage was read rather than estimated. It's the average miles per day over
the last 6 months (or all the readings, if the recent ones span less than 28 days). It's shown with "≈", e.g.
"Service ≈06/11/2026 · in 30 days · 43,000 mi", and moves as you add fill-ups, services and expenses or MOT checks bring in new tests; the vehicle page shows the recent
miles per month. Without two odometer readings at least 28 days apart there's no estimate yet. Reminders for a
mileage go once each, however much its estimated date moves.

**Email reminders** – every morning at 07:00 UK time, each user who has set a reminder email address under
**Settings** is emailed about anything due in 30 days, and again 7 days before (once each; a date first
entered closer than that, or already overdue, gets one reminder). Changing a date, e.g. adding next year's
insurance policy, starts its reminders afresh.

**MOT and tax lookups** – the MOT and tax dates can be filled in from the DVLA and DVSA: when a vehicle is
added without them, from **Check MOT and tax** on the vehicle's page, and every morning before the reminders.
Tax (and the MOT, as a fallback) comes from the DVLA's
[Vehicle Enquiry Service](https://developer-portal.driver-vehicle-licensing.api.gov.uk/apis/vehicle-enquiry-service/vehicle-enquiry-service-description.html);
the MOT from the DVSA's [MOT History API](https://documentation.history.mot.api.gov.uk/) (the latest test's
expiry, or a new vehicle's first MOT date). A vehicle declared off the road (SORN) has no tax date. Both are
free but need registering, and both are optional: without them, type the dates in.

With the DVSA set up, each check also brings in the vehicle's **MOT history**, shown on the MOT tab of its
page: every test, passed or failed, with its mileage, expiry and any defects and advisories.

```bash
# DVLA Vehicle Enquiry Service: the API key from the DVLA
dotnet user-secrets set "Dvla:ApiKey" "<api key>"

# DVSA MOT History API: all four from the DVSA's registration email
dotnet user-secrets set "MotHistory:ClientId" "<client id>"
dotnet user-secrets set "MotHistory:ClientSecret" "<client secret>"
dotnet user-secrets set "MotHistory:ApiKey" "<api key>"
dotnet user-secrets set "MotHistory:TokenUrl" "https://login.microsoftonline.com/<tenant id>/oauth2/v2.0/token"
```

Elsewhere, use `Dvla__ApiKey` and `MotHistory__…`. The DVSA settings are all or none: the app won't start
with only some of them. To try the DVLA's test service, also set `Dvla:BaseUrl` to
`https://uat.driver-vehicle-licensing.api.gov.uk/`. A lookup that fails (or doesn't know the registration)
leaves the dates as they were, and the vehicle page says why.

## Importing Fuel2.xlsx

1. Add your vehicles first (e.g. the Mercedes, the Yaris and the A-Class).
2. Go to **Import**, upload the spreadsheet and check the preview.
   Each worksheet becomes one vehicle; sheets are auto-matched to vehicles by name where it is
   unambiguous (a sheet called "Mercedes" with two Mercedes cars has to be picked manually).
3. Click **Import**.

The importer reads the header row (`Date, Brand, Location, Litres, Per Litre, [Voucher], Range,
Miles, MPG, Odometer`) and ignores the spreadsheet's calculated columns. A split fill-up is written
with `+` in both columns, in the same order (`Bx + By` / `Lx + Ly`). Re-importing is safe:
fill-ups already present (same vehicle, date and litres) are skipped, so you can re-upload an
updated spreadsheet to pick up just the new rows.

## Backup and restore

Under **Manage**:

- **Backup** downloads all your data (owners, vehicles with their due dates, fuel brands, stations, fill-ups, services, expenses, insurance policies and MOT tests) as a
  compressed JSON file, `vehicle-manager-backup-<date>.json.gz`. Other users' data isn't included.
- **Restore** replaces **all** your data with a backup's. It accepts the `.json.gz` file or the plain
  `.json` inside it. The file is checked before anything is changed, and the restore runs in one
  transaction, so if it fails your data is left as it was. Restored rows keep their original audit
  dates and "added by" values, and become yours, so a backup can also be restored into another account.

Settings (in the account menu, top right) aren't part of a backup. Backups aren't emailed: the nightly database
backups below are the scheduled copies.

Reminder emails are sent through [Resend](https://resend.com). Create an API key (sending access is enough) and
verify the domain you'll send from, then store both in user secrets, from the `src/VehicleManager/GreenHedges.HomeServer.VehicleManager` folder:

```bash
dotnet user-secrets set "Resend:ApiKey" "re_..."
dotnet user-secrets set "Resend:From" "Vehicle Manager <reminders@example.com>"
```

The app won't start without them (elsewhere, use `Resend__ApiKey` and `Resend__From`). Reminders are scheduled
inside the app (Coravel) at 07:00 UK time, so the app must be running then; if several copies are running (e.g. locally
and deployed), each one sends.

### Database backups (the home server)

Separately from those per-user downloads, the whole database is backed up each night at 03:30 (server time), as the home
server's collectors are, through `GreenHedges.HomeServer.Common`:

1. SQL Server writes a full backup (`BACKUP DATABASE … WITH CHECKSUM, COPY_ONLY`: every page's checksum is checked as
   it's read) to `vehiclemanager-latest.bak` in a folder it shares with the app, overwriting the last one.
2. The app copies it to `backups/vehiclemanager-<UTC time>.bak.gz` (gzipped; 7 kept).
3. Each new one is encrypted with `age` and uploaded to the off-site bucket under `vehiclemanager/`
   ([deploy/aws](../../deploy/aws/README.md): IAM user `<stack>-vehicles`), and the Mac pulls the folder daily
   (`deploy/mac/install-backup-pull.sh vehicle-manager`).

"Backups failing" and "Off-site backup failing" emails follow after 36 hours without a good one. Settings (environment
variables on the server):

```
Backup__Enabled=true
Backup__SqlServerFolder=/var/opt/mssql/backups        # the shared folder as SQL Server sees it (in its container)
Backup__SqlServerFolderOnHost=/var/lib/sqlserver/backups   # the same folder as the app sees it
Offsite__Bucket=<bucket>
Offsite__Region=eu-west-2
Offsite__AccessKeyId=AKIA…
Offsite__SecretAccessKey=…
Offsite__AgeRecipient=age1…
```

SQL Server writes the file readable by its owner and group only, so the shared folder gives new files its group,
`sqlbackups` (the setgid bit), and the app's account joins that group: see
[deploy/sqlserver/HOST-SETUP.md](../../deploy/sqlserver/HOST-SETUP.md). Backups are off by
default (`Backup:Enabled`), so development and the tests don't take them. Locally, `compose.yaml` shares
`.sqlserver-backups/` (git-ignored) the same way, for the backup test.

**Restore test** (once after setting up, then occasionally): decrypt and unzip a copy, put the `.bak` in the shared
folder, and check it as SQL Server's `sa` (the local container is fine):

```sql
RESTORE VERIFYONLY FROM DISK = '/var/opt/mssql/backups/restored.bak' WITH CHECKSUM;
RESTORE FILELISTONLY FROM DISK = '/var/opt/mssql/backups/restored.bak';
```

**Restoring** over the live database: stop the app, then as `sa`
`RESTORE DATABASE [<database>] FROM DISK = '…/restored.bak' WITH REPLACE` (add `MOVE` clauses for the file names from
`FILELISTONLY` when restoring into a different server or name), start the app. Data entered since that backup is lost.

## Project layout

```
src/VehicleManager/GreenHedges.HomeServer.VehicleManager/
  Models/        EF Core entities: Owner, Vehicle, FuelEntry, FuelEntryStop, FuelBrand, FuelStation, ServiceRecord, Expense + ExpenseLine, UserSettings,
                 SentReminder, MotTest + MotDefect
  ViewModels/    View (output) and input models used by the pages, with the calculated figures
  Data/          AppDbContext (EF Core + SQL Server), Migrations/
  Services/      FuelStatsService, FuelImportService (reads .xlsx via ClosedXML), FuelStops, BackupFile + BackupService,
                 Reminders + ReminderEmailer + ScheduledReminders (due-date reminders), VehicleLookup + DvlaClient +
                 MotHistoryClient (MOT and tax dates from the DVLA and DVSA), MotTests (stored MOT history),
                 Telemetry (OpenTelemetry setup)
  Monitoring/    AppHealth + VehicleManagerAlertMonitor: database probes, scheduled jobs' runs, alerts and the heartbeat
  Pages/         Dashboard, Owners/*, Vehicles/* (and each vehicle's Services/* and Expenses/*), FuelLog/* (log + fill-up pages), Import/*, Backup/* (backup + restore), Settings/*, FuelBrands/* (and each brand's Stations/*),
                 Account/* (sign in/out)
tests/VehicleManager/GreenHedges.HomeServer.VehicleManager.Tests/
  Unit/, Data/, Pages/   unit, database and in-memory page tests; Infrastructure/ holds the helpers
src/Common/GreenHedges.HomeServer.Common.Web/   shared with the other web apps: Auth0 sign-in for allowed emails, audit
                 columns and per-user saving, optimistic concurrency, migrations, /health, the nightly SQL Server backup,
                 OpenTelemetry
```

Bootstrap, Bootstrap Icons, Chart.js, DataTables and jQuery validation come from npm (Common.Web's `package.json`,
kept up to date by Dependabot) and are served by the app itself, not a CDN.

## Tests

```bash
dotnet test
```

`GreenHedges.HomeServer.VehicleManager.Tests` has unit tests, database tests and page tests. The page tests run the whole
app in memory, signed in as a test user. The database and page tests need the local SQL Server (see
[Local database](#local-database-sql-server-in-docker)): each run creates its own throwaway database there
(`VehicleManager_Tests_<time>_<id>`), migrated from scratch, and never uses the app's database or Azure SQL. Each
test also acts as its own throwaway `test|…` user. Test databases more than an hour old are dropped by the next run.
Without `ConnectionStrings:VehicleManagerTests` the database and page tests are skipped.

## Database migrations

The schema is managed with EF Core migrations in `src/VehicleManager/GreenHedges.HomeServer.VehicleManager/Data/Migrations`, applied
automatically at startup. The `dotnet-ef` tool is pinned in `dotnet-tools.json`; restore it once with:

```bash
dotnet tool restore
```

After changing a model or `AppDbContext`, add a migration from the `src/VehicleManager/GreenHedges.HomeServer.VehicleManager` folder:

```bash
dotnet ef migrations add <Name> --output-dir Data/Migrations
```

Review the generated file, then run the app to apply it (or `dotnet ef database update`).
To undo the last migration before it has been applied anywhere, use `dotnet ef migrations remove`.

## Notes

- Dates and currency use the en-GB culture (dd/MM/yyyy, £).
