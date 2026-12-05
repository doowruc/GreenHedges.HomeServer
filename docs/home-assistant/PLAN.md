# Home Assistant: the trial

The plan for trying [Home Assistant](https://www.home-assistant.io/) (HA) on the home server for a few weeks, to see
whether one app and dashboard for the house's smart devices, with automations across brands, is worth one more service
to look after. Nothing in the house changes during the trial: the devices stay on their own hubs and Alexa keeps
working as it does now. If it isn't worth it, removing it is one container and three folders.

**Status:** deployed and set up 2026-11-24, with Hue, the Tapo hub and the Tapo and Kasa Wi-Fi devices (the Tapo plugs
2026-11-28), areas, a
dashboard, the app and a low battery alert, with a cross-brand automation tested and then removed (steps 1-4 and 6 done, step 5 mostly: see "Steps"). **Verdict
(2026-12-05): keep.** The disk-write check passed: HA writes about 1.5 GB a day (see "Verdict").

## Why, and what it should show

Today each brand has its own app (Hue, Tapo, Eufy, and since 2026-11-28 Tado) and Alexa ties them together by voice. The trial should answer:

- **One app:** do I reach for HA's app and dashboard instead of the brand apps, day to day?
- **Automations:** are there automations worth having that Alexa routines can't do (conditions, state, time windows,
  one brand driving another)?
- **Cost:** memory, disk writes and upkeep (HA releases monthly) on the server.

### Verdict (2026-12-05)

**Keep.** The early answers (2026-11-24) said likely keep, subject to the cost; the cost check settled it:

- **One app: yes.** HA's app and the **Home** dashboard control the Hue and Tapo lights together, so it replaces the
  Hue and Tapo apps day to day, and it passes the household test. Alexa stays for voice.
- **Automations: proven.** A Hue switch press drove a Kasa lamp within milliseconds (tested, then removed as not
  wanted in that room), and a low battery alert across both brands runs daily. Automations that Hue can run alone stay
  on the bridge (see "Decided").
- **Cost: small.** **Disk writes**, the main question (the NVMe is at 57% of its rated writes): HA's own container
  wrote 10.2 GB to the NVMe in its first full week (2026-11-28 to 2026-12-05), about **1.5 GB a day**, or roughly
  0.55 TB a year, against the server's usual 16 GB a day. The recorder's database grew to 109 MB. The figure that
  decides is HA's own (its cgroup's `io.stat`), not the drive's total: another trial (the media server) wrote to the
  same drive that week, so the total no longer isolates HA. The rate crept up (1.1, 1.3, 1.5 GB a day) while the
  recorder filled its 10 days of history, and should level off now. **Memory:** the container sits at its 1 GB cap,
  the kernel reclaiming cache, with no out-of-memory kills; HA's own memory is about 580 MB and has grown over the
  week, so it's worth watching (raise the cap to 1.5 GB if it keeps climbing). Upkeep: monthly releases, the first
  (2026.12.0) pinned 2026-12-05.

**Next:** the full backups (step 8: an off-site copy by a `home-assistant-backup.timer`, its IAM user, healthchecks.io
checks and the Mac's pull, as for FreshRSS; see "Backups"), then the next stage as wanted (the Tado X, Eufy, the ZBT-1).

## Scope

**In:**

- **HA Container** (the official Docker image) on the server, at `https://ha.<home domain>` on the tailnet, through
  Caddy, like the other web apps.
- **Philips Hue**, through the existing Hue Bridge (v2, still supported): HA's built-in Hue integration, local, with
  switch and dimmer presses pushed to HA at once.
- **Tapo**, through the existing H100 hub and the devices on Wi-Fi: HA's built-in TP-Link Smart Home integration,
  local after signing in once with the TP-Link account.
- **The HA app** on the iPhone (and Mac or iPad if wanted), over Tailscale.

**Out, for now** (each is its own decision if the trial goes well):

- **The ZBT-1 Zigbee dongle**: not needed while the Hue bridge is supported. No USB passthrough, no `privileged`.
- **Eufy** doorbell and HomeBase: community integration only (HACS plus an `eufy-security-ws` container), cloud
  dependent and the most fragile part. **The models (checked 2026-11-24):** the doorbell is a **T8210** (Video
  Doorbell S220, the battery 2K model, here run from the old doorbell wires, so it stays charged) on a **HomeBase 2,
  T8010** (also called HomeBase S280). Both are marked "Supported" in eufy-security-client's
  [supported devices list](https://github.com/bropat/eufy-security-client/blob/master/docs/supported_devices.md) (the
  library behind the bridge), with no per-feature notes; Eufy's own HomeBase compatibility guide lists the T8210 on
  the HomeBase 2. Expected: presses, motion, battery and status reliably; snapshots and live view best effort, as
  video goes through the HomeBase over Eufy's peer-to-peer connection, not a local RTSP stream. If taken up: a
  separate Eufy account shared the devices, the `eufy-security-ws` container on HA's network with that account in a
  root-only env file, HACS, the Eufy Security integration, and a DHCP reservation for the HomeBase.
- **Tado X** thermostat (added to the house 2026-11-28, on its Bridge X): HA's built-in Tado integration doesn't
  support Tado X (its docs send it to Matter), and since 2026-01-01 Tado limits its cloud API to a daily quota that
  depends on the subscription (reportedly about 100 calls a day without Auto-Assist; a community figure, not Tado's).
  Two routes, each with a catch:
  - **Matter** (local, no quota): share each device from the Tado app (Matter multi-admin), then add it in HA's app.
    Users report HA can't use the **Bridge X** as its Thread border router, so HA needs its own: an Apple TV or
    HomePod mini (reported the most reliable with Tado), or a USB Thread radio on the server running OpenThread (the
    ZBT-1 could do it with Thread firmware, though then not Zigbee; one user reported a SkyConnect working with Tado).
    With HA Container that also means a Matter Server container (and an OpenThread Border Router container for a USB
    radio), host networking and IPv6: a real change to this design (see "Bridge network, not host network").
    Gives room temperature, target and mode; schedules, presence and open-window detection stay in the Tado app.
    Some users report devices going unavailable in HA while fine in Tado's app.
  - **Cloud**, through the community **ha-tado-x** integration (needs HACS, as Eufy does): no server change and more
    features, but it depends on Tado's cloud and its quota, so only worth it with Auto-Assist.

  Decide after the disk-write check, if HA stays: is there Auto-Assist, and an Apple TV or HomePod? With neither,
  leaving heating in the Tado app is a fair answer.
- **Alexa through HA** (Nabu Casa, or my own skill and Lambda): Alexa keeps its own Hue and Tapo skills.
- **Matter** (except as a route for the Tado X, above), Bluetooth and anything that needs HA's network discovery.

## Known limits to check in the trial

- **Tapo buttons (S200B):** HA's docs say the built-in integration doesn't report presses of hub-connected buttons:
  they show up, but only with connection entities. So "a Tapo button drives Hue lights" may not work through the
  built-in integration. Alternatives, after the trial: the H100 as a **Matter bridge** into HA (needs a Matter Server
  container and host networking), or a community integration. **Found (2026-11-24):** confirmed. The buttons come in
  (battery entities disabled by default) but presses never reach HA: python-kasa found the hub's press log isn't
  readable over the local API, so this won't be fixed in the integration. For HA automations, use Hue buttons and
  dimmers (their presses do come through), or Zigbee buttons on the ZBT-1 later.
- **H100 firmware:** some newer H100 firmware uses an encryption scheme the built-in integration refuses ("Unsupported
  device ... TPAP"). Check whether ours sets up. If not, Tapo waits for a fix or a community integration, and the
  trial carries on with Hue. **Found (2026-11-24):** ours was refused, and set up after turning on **Third-Party
  Compatibility** in the Tapo app, which makes it fall back to a sign-in HA supports. TPAP support itself is still an
  open python-kasa pull request.
- **Disk writes:** HA's recorder writes every state change to SQLite (`home-assistant_v2.db`), and the NVMe is at 57%
  of its rated writes. Watch the writes during the trial (`sysstat` already collects them) and trim the recorder if
  they're high. **Baseline (2026-11-24):** the drive's total written noted (private notes) and the recorder's database
  at 600 KB; compare after a week (about 2026-12-01). The week isn't uniform: from 2026-11-28 the two Tapo plugs'
  energy sensors (power, voltage, current, energy used), which change often, add recorder writes to its last days.
  If writes look high, exclude those sensors from the recorder first. **Checked 2026-12-05:** about 1.5 GB a day from
  HA's own container, plugs included, so nothing excluded (see "Verdict"). Measure HA's own writes, not the drive's
  total, while other services are changing; and `docker stats`' block I/O counts each write once per layer (the
  NVMe, the encrypted root and its volume), so it reads three times the real figure here.
- **Hue dimmer batteries:** most of the dimmer switches reported 0-5% battery on the first day. Check one in the Hue
  app before replacing them: the readings may be stale.

## Design

### Bridge network, not host network

HA's install guide uses **host networking** for device discovery (mDNS, SSDP, DHCP). The trial doesn't need it:

- **Hue:** HA connects to the bridge (by its address) and keeps an event stream open to it. All connections go out
  from HA.
- **Tapo:** HA connects to each device or hub by its address. Also outgoing.
- **Discovery wouldn't work anyway:** `ufw` blocks incoming multicast replies, and I'm not opening LAN ports.

So HA runs like FreshRSS: its own bridge network, only `127.0.0.1:8123` published, and devices added **by address**.
That keeps the house's devices on fixed addresses (DHCP reservations on the router, listed in the private notes).
Host networking comes back only with Matter or Bluetooth.

### The container

- **Image:** `ghcr.io/home-assistant/home-assistant`, pinned to a release (`image:` in the compose file). Upgrading is
  an edit there and a redeploy, after reading the release notes (breaking changes are listed for each release).
  **2026.12.0**, pinned 2026-12-05 (from 2026.11.3): the first upgrade, left until after the disk-write check so a
  restart didn't skew its figures. None of its backward-incompatible changes touch what's in use (Hue, TP-Link, group helpers,
  the HTTP integration); its recorder change is only for a database URL with escaped characters, not the default
  database. Each monthly upgrade is the same check: the release notes' "Backward-incompatible changes" against those
  integrations, then a redeploy.
- **No `privileged`**, no devices, `no-new-privileges`. The official image runs HA as root inside the container; with
  no host networking, devices or `privileged` that is contained like the other Docker services. (The linuxserver image
  can run as a non-root user, but the official image is what HA supports.)
- **Memory:** HA uses about 300-600 MB; capped at **1 GB** (3.6 GiB was available with everything running,
  2026-11-20, on the stock 8 GB; 32 GB since 2026-11-28, about 26 GiB available).
- **Health check:** HA's front page on `127.0.0.1:8123`.
- **Time zone:** `TZ=Europe/London`.

### Folders

| Where | What |
|---|---|
| `/opt/home-assistant` | `compose.yaml` (root) |
| `/var/lib/home-assistant/config` | HA's `/config`: `configuration.yaml`, `.storage/` (integrations, users, credentials such as the TP-Link sign-in), the recorder database, `backups/`. Root 0700 (the container runs as root) |

No `/etc/home-assistant`: HA has no secrets in its environment. Sign-ins and tokens live in `.storage/`, which is why
the backups are encrypted.

### Access

- **Caddy:** a block for `ha` → `127.0.0.1:8123` in `deploy/caddy/Caddyfile`. HA's WebSockets pass through as they
  are, as for Nightscout.
- **HA's HTTP settings** are in the UI since 2026.8 (**Settings → System → Network**; the YAML `http:` block stops
  working in 2027.2). Trust `X-Forwarded-For` from the Docker bridge range, `172.16.0.0/12`, as FreshRSS does: Caddy
  reaches the container through Docker's port proxy. Without it HA refuses proxied requests.
- **Sign-in:** HA's own accounts. The owner account is made in HA's first-run screen. The tailnet is the access
  boundary, as for the other apps.
- **The app:** the HA app's server address is `https://ha.<home domain>`, so the phone needs Tailscale (VPN On Demand
  is already on).

### Backups

For the trial, HA's own **automatic backups**: nightly, a few kept, in `/var/lib/home-assistant/config/backups`,
**encrypted** with HA's backup key. Save the key (HA's "emergency kit") in 1Password when backups are set up: without
it a backup can't be restored. Everything set up in HA (the integrations, areas, light groups, the dashboard and the
automation) lives in `.storage/`, so it's in these backups. It took about a day to set up and could be redone if the server's disk
were lost, so during the trial there's no off-site copy, heartbeat or Mac pull.

**Now HA stays** (step 8): the usual set, like FreshRSS, built on HA's own backups rather than making another. A
nightly `home-assistant-backup.timer` (06:30, after HA's own backup, which HA times itself between about 05:00 and
05:40) runs `deploy/home-assistant/backup.sh`: it takes HA's newest backup and fails unless it's under 20 hours old,
readable, encrypted and includes HA, so a night HA's own backup didn't run alerts too; copies it to
`/var/lib/home-assistant/backups` (7 kept) for the Mac's pull (09:25, 30 kept); and uploads an `age`-encrypted copy
(on top of HA's own encryption, so restoring off-site is the same as for every other service) with its own write-only
IAM user in the off-site stack. Two healthchecks.io checks, the backup's and the pull's. Setup and restoring:
`deploy/home-assistant/HOST-SETUP.md`, "Backups" and "Restoring".

## Steps

Done so far is marked **(done)**, with what was found.

1. **(done) PR: the deploy files.** `deploy/home-assistant/` with `compose.yaml`, `deploy-home-assistant.sh` (copy, validate,
   pull, start, check `127.0.0.1:8123` answers; in the style of `deploy-freshrss.sh`) and `HOST-SETUP.md`;
   `docs/home-assistant/README.md`; the `ha` block in the Caddyfile; the README's list of services.
2. **(done) Server (my commands):** create `/opt/home-assistant` and `/var/lib/home-assistant/config`; run
   `deploy-home-assistant.sh`; run `deploy-caddy.sh`.
3. **(done) First run, in the browser:** owner account (password in 1Password); home location, units and time zone;
   the HTTP proxy settings; automatic backups and their key in 1Password. Backups go to "This system", HA's only local
   choice (no path to pick).
4. **(done) Integrations:** Hue (by the bridge's address; press the bridge's button to pair); TP-Link (the H100 and
   each Wi-Fi device by address, with the TP-Link account typed into HA's form). Note in the private notes which
   devices came in and which didn't.
   - **Hue:** found by Philips' online discovery; the bulbs, rooms, zones, scenes and dimmer switches came in, and the
     rooms became HA areas. Four spare bulbs (not plugged in) are disabled in HA rather than left unavailable.
   - **Tapo:** the hub after turning on Third-Party Compatibility (see "Known limits"), then every Wi-Fi bulb and switch
     (and a Kasa bulb) by address; after the hub, no further sign-in was asked for. Each needed a **DHCP reservation**
     on the router first, at the address it already had. Areas assigned by hand, as the Tapo devices brought none.
   - **Tapo plugs (done 2026-11-28):** two P110s that run the Christmas lights, so they're on the network only in
     season (out of season HA shows them unavailable, which is harmless). Reserved and added by address like the
     others, with two differences: they'd been offline when Third-Party Compatibility was turned on, so it had to be
     toggled off and on in the Tapo app before HA would talk to them, and then each asked for the TP-Link account
     sign-in (entered in HA's own form). Each sits in its room's area; on the dashboard they're one **Christmas
     lights** switch group, in a seasonal section at the top of the House view. Each P110 also brings energy
     sensors, which add recorder writes (see "Known limits", disk writes).
5. **(mostly) The app** on the iPhone, a dashboard and a first few automations.
   - **The app (done):** on the iPhone, the iPad and the Mac, each signed in at `https://ha.<home domain>`. Each
     registers with HA as a device, which gives HA a notification service for it (`notify.mobile_app_<device>`).
   - **Dashboard (done):** a **Home** dashboard, the default for all users: a **House** view with a section per room
     and a **Batteries** view (Hue dimmers and Tapo buttons). One button per thing that's switched together: a room
     with one bulb shows the bulb; a room whose bulbs always go together shows a group (a Hue room, or an HA group);
     no individual bulbs from those. Section headings and icons are copied from the areas, so they're updated by hand
     when an area changes. The built-in Overview is left as HA makes it.
   - **Groups (HA light groups):** for Tapo bulbs that are always switched together, as Tapo groups don't reach HA:
     the kitchen's nine, and the two in each of two rooms. They're helpers (**Settings → Devices & services →
     Helpers**), each in its room's area, and HA-only: Alexa and the Tapo app don't see them. Hue rooms are already
     groups (HA shows each as a light), so Hue needs none.
   - **Renames:** done in the Hue or Tapo app, so Alexa gets them too, in sentence case ("Kitchen light A1", "Office
     light", "<room> lights" for a group). **Hue** renames reach HA by themselves; **Tapo** renames need the device's
     TP-Link entry reloaded (the device's ⋮ → Reload). Neither renames HA's areas, which are renamed in HA to match the
     Hue rooms, or the dashboard's headings. HA's own groups are renamed in HA. Entity IDs keep their old names, and
     the dashboard refers to IDs, so it keeps working.
   - **First automation (done): low battery alert.** Every day at 18:00, if any battery sensor is below 20% (the Hue
     dimmers report a percentage) or any battery binary sensor reports low (the Tapo buttons only say normal or low),
     one notification to the iPhone's app listing them; nothing on days with none. It picks batteries by **device
     class**, not a list, so new battery devices are included without editing it. Tested 2026-11-24: the notification
     arrived. Neither brand's app does this across both brands.
   - **Second automation (tested, then removed): a Hue switch drives a Kasa lamp.** The room's two Hue dimmer
     switches (the older RWL021: On, dim up, dim down, Off) also controlled its Kasa lamp: On and Off switched it, and
     the dim buttons stepped it 10% (held: kept stepping). HA shows each button as an **event entity**; the automation
     triggered on those and acted on `short_release` (and `repeat` for dimming), ignoring the `initial_press` that
     comes first. The switches still controlled their Hue rooms; the lamp only followed while HA was up. Tested
     2026-11-24: On and Off reached the lamp within milliseconds of the press reaching HA. That **proves the trial's
     "one brand driving another"**: neither brand's app can use a Hue switch press to drive a Kasa light.
     **Removed the same evening:** in that room the switches are for the wall lights, which are rarely used, while the
     lamp is usually on and controlled by Alexa, so the buttons also switching the lamp would be confusing. The pattern
     stays available for a room where it fits.
   - **To do:** more automations as they come up.
6. **(done) Notes:** `SERVER.md` (port 8123, folders, the service row, history) and the device addresses in the
   private notes, with the devices' names in HA, the areas and the dashboard.
7. **(done 2026-12-05) Decide: keep** (see "Verdict"). 2026.12.0 pinned 2026-12-05. Next: backups as above, then the next
   stage as wanted: Tapo buttons, the Tado X, Eufy, Alexa or the ZBT-1.
8. **Backups** (now HA stays): `backup.sh`, `home-assistant-backup.service` and `.timer`, `backup.env.example`, the
   deploy script installing them, the `<stack>-home-assistant` user in the off-site stack, and `home-assistant` in the
   Mac's backup pull; then the server and Mac setup in `HOST-SETUP.md`, "Backups", and the private notes.

## Removing it

On the server: `sudo docker compose -f /opt/home-assistant/compose.yaml down --rmi all`, then delete
`/opt/home-assistant`, `/var/lib/home-assistant`, `/etc/home-assistant` and the backup timer; take the `ha` block out of the Caddyfile and redeploy Caddy; take
it out of `SERVER.md`. Nothing in the house needs undoing: the hubs, devices and Alexa were never changed.

## Decided

- HA Container, not HA OS (HA OS wants the whole machine).
- Hue stays on its bridge; the ZBT-1 waits.
- Alexa unchanged.
- **Name:** `ha.<home domain>` (2026-11-24).
- **Trial backups:** HA's own only; the full set only if HA stays (2026-11-24).
- **Backups once kept** (2026-12-05): copy HA's own encrypted backup rather than make another; `age` on the off-site
  copy as well, like every other service; a check each for the backup and the Mac's pull.
- **Claude through HA's MCP Server** (2026-11-24): HA's **Model Context Protocol Server** integration is on, and
  Claude Code connects to `https://ha.<home domain>/api/mcp` (signing in through HA's OAuth). It needs HA's own URL
  set (**Settings → System → Network**, the local network URL `https://ha.<home domain>`), or HA's OAuth metadata has
  no issuer and the sign-in fails. It offers HA's Assist tools (control devices, read their state), not settings:
  areas, the dashboard and device setup were done through HA's own websocket API in the browser.
- **Hue's own automations stay on the bridge** (2026-11-24): e.g. a light on around sunset and off around sunrise
  (randomised). The bridge runs them itself, without the internet (only its clock sync needs it); in HA the same
  automation would also depend on the server, Docker, HA and the network, with the bridge still doing the switching.
  HA sees each as a switch (pause or resume it from HA). Move one to HA only when it needs something Hue can't do: a
  Tapo device, a sensor, or who's home.
