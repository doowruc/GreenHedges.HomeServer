# Home Assistant: host setup

[Home Assistant](https://www.home-assistant.io/) (HA Container, the official image) in Docker: one container
on `127.0.0.1:8123`, at `https://ha.<home domain>` through Caddy, with the Hue bridge and the Tapo hub and devices added
by address, and a nightly backup that copies HA's own off-site and to the Mac. Why it's set up this way:
[docs/home-assistant/PLAN.md](../../docs/home-assistant/PLAN.md).
The details: the comments in [`compose.yaml`](compose.yaml).

**First:** Docker (Libre collector's [HOST-SETUP §9](../libre/HOST-SETUP.md)) and Caddy
([deploy/caddy/HOST-SETUP.md](../caddy/HOST-SETUP.md)). It needs about 300-600 MB of RAM (capped at 1 GB). The Hue bridge
and the Tapo hub and Wi-Fi devices need **fixed addresses**: DHCP reservations on the router (list them in the private
notes), since HA adds the Tapo devices by address (local discovery doesn't get past `ufw`).

## 1. Folders (on the server)

```bash
sudo install -d -m 0755 /opt/home-assistant && sudo install -d -m 0711 /var/lib/home-assistant && sudo install -d -m 0700 /var/lib/home-assistant/config
```

HA runs as root in the container, so its config folder is root's. HA keeps its users, sign-ins and tokens in its own
`.storage/` folder, not in its environment; `/etc/home-assistant` holds only the backup's settings.

**Then set up the backup** ("Backups" below, steps 1-3): the deploy script installs it too, and stops if its folder or
settings are missing.

## 2. Deploy (on the Mac)

```bash
deploy/home-assistant/deploy-home-assistant.sh
```

It pulls the image, starts the container (HA's first start takes a minute or two) and ends with its state,
`GET /manifest.json: HTTP 200` and `Not onboarded yet`. Then load the Caddyfile, which has the `ha` name:

```bash
deploy/caddy/deploy-caddy.sh
```

## 3. First run, in the browser

**Through an SSH tunnel, not Caddy, the first time.** Until HA is told to trust Caddy, it refuses any request that comes
through a proxy (HTTP 400). From the Mac:

```bash
ssh -N -L 8123:127.0.0.1:8123 "$COLLECTORS_SSH"
```

(or your usual `user@host`), then open <http://localhost:8123>. Whoever onboards first becomes the owner, so do it
straight after the deploy.

1. **Create my smart home:** your name, a username and password (save them in your password manager first, "Home server
   Home Assistant").
2. **Location:** the home location, time zone **Europe/London**, units **metric**, currency **GBP**. These stay in HA,
   not here.
3. **Analytics:** leave everything off.
4. **Devices found:** skip; integrations come in §5.

Then **let Caddy in**: **Settings → System → Network**, the HTTP server settings (since HA 2026.8 they're here, not in
`configuration.yaml`): turn on **use X-Forwarded-For** and add **`172.16.0.0/12`** as a **trusted proxy**. Caddy
reaches the container through Docker's port proxy, so requests come from the bridge gateway, in that range. Saving
restarts HA. Then close the tunnel (Ctrl+C) and open `https://ha.<home domain>` from a tailnet device: it should show
HA's sign-in.

## 4. Backups, in the browser

**Settings → System → Backups → Set up backups:**

- **Automatic:** daily, keep **7**, location **This system**: the only local choice, with no path to pick. It's HA's
  `backups` folder, `/var/lib/home-assistant/config/backups` on the host. (The other locations are cloud or network
  storage.)
- **Include:** settings and history.
- **Encryption key:** HA makes one. Download the **emergency kit** and save it in your password manager ("Home server
  Home Assistant backup key"): **without it a backup can't be restored.**

The nightly `home-assistant-backup.timer` then copies the newest of these off-site and for the Mac ("Backups" below).
**Keep the automatic backups on, encrypted:** the copy fails if HA's newest backup is more than 20 hours old (one missed night) or isn't
encrypted.

## 5. Integrations, in the browser

**Settings → Devices & services → Add integration:**

- **Philips Hue:** HA usually **finds the bridge** itself, through Philips' online discovery service (a request going
  out, so `ufw` doesn't stop it); otherwise enter its address. Press the round button on the bridge when HA asks. The
  bulbs, rooms, scenes and switches come in. Switch and dimmer presses show as events, for automations.
- **TP-Link Smart Home:** first, in the **Tapo app**, turn on **Third-Party Compatibility** (under Me → Third-Party
  Services). Newer Tapo firmware signs in with TPAP, which HA's integration (python-kasa) doesn't support yet, and is
  refused with `Unsupported device ... encrypt_type='TPAP'`; with the setting on, the devices fall back to a sign-in HA
  supports. Then enter the **H100's** address and your TP-Link account (typed into HA's form; HA keeps it in
  `.storage/`). The hub's devices come in with it. Then the same again for each Tapo device on Wi-Fi (bulbs, plugs) by
  its address.
  - **S200B buttons** come in, but **can't report presses**: the hub's press log isn't readable over the local API. Their
    battery entities are disabled by default (HA's diagnostic entities): enable them under **Settings → Entities**
    (search "battery", select them, enable).
  - If a Tapo device goes **unavailable** after a firmware update or when a device is added, turn Third-Party
    Compatibility off and on again.

Note in the private notes what came in and what didn't.

## 6. The app

Install **Home Assistant** (the companion app) on the iPhone, and on the iPad or Mac if wanted. Server address
`https://ha.<home domain>` (enter it by hand: discovery won't find it), then sign in. It works wherever Tailscale is on
(VPN On Demand).

## 7. Check

**On the server:**

```bash
sudo docker compose -f /opt/home-assistant/compose.yaml ps && sudo docker stats --no-stream homeassistant-homeassistant-1
```

`healthy`, and its memory use. HA's own log is **Settings → System → Logs** (or `sudo docker compose -f
/opt/home-assistant/compose.yaml logs --since 1h homeassistant`).

**Disk writes** (the NVMe is at 57% of its rated writes, at about 16 GB a day before HA). Note the drive's total now and
again after a week:

```bash
sudo smartctl -A /dev/nvme0 | grep "Data Units Written" && sudo du -h /var/lib/home-assistant/config/home-assistant_v2.db
```

One data unit is 512,000 bytes. If HA adds a lot, keep fewer days of history (`recorder: purge_keep_days:` in
`configuration.yaml`, default 10) or leave the chattiest sensors out of the recorder.

## Upgrading

Pick a release from <https://github.com/home-assistant/core/releases> and read its notes' "Backward-incompatible
changes". Change the `image:` tag in `compose.yaml` and run `deploy/home-assistant/deploy-home-assistant.sh` again.
HA can make a backup first: **Settings → System → Backups → Backup now**.

## Backups

Every night at 06:30, [`backup.sh`](backup.sh) (run by `home-assistant-backup.timer`) takes HA's newest automatic
backup (§4: HA makes it at a time it picks, so far between about 05:00 and 05:40), checks it's recent (under 20 hours, so one missed night fails),
readable to the end, encrypted and includes HA itself, copies it into `/var/lib/home-assistant/backups`
(`home-assistant-<time>.tar.gz`, 7 kept), uploads an `age`-encrypted copy to the off-site bucket under
`home-assistant/`, and pings healthchecks.io, which emails if a night fails or is missed. The Mac pulls the local copies
daily at 09:25 (30 kept).

The copy is HA's own backup tar, gzipped only so its name matches the other services' (its parts are already compressed
and encrypted, so it barely shrinks). It holds everything HA restores: settings, `.storage/` (integrations, sign-ins,
areas, dashboards, automations) and the history database. **It's encrypted with HA's backup key** everywhere (the
emergency kit in your password manager); the off-site copy is `age`-encrypted on top, as every service's is. HA doesn't
stop for it, and the copy doesn't touch HA.

### 1. Off-site user (on the Mac)

The off-site stack ([deploy/aws](../aws/README.md)) has a write-only user for Home Assistant, `<stack>-home-assistant`.
Update the stack (the parameters keep their values):

```bash
aws cloudformation deploy --region eu-west-2 --stack-name greenhedges-offsite --template-file deploy/aws/offsite.yaml --capabilities CAPABILITY_NAMED_IAM
```

Then create its access key ("Application running outside AWS") in the console, **IAM → Users →
`greenhedges-offsite-home-assistant` → Security credentials → Create access key**, straight into your password manager
("Home server Home Assistant off-site key").

### 2. Heartbeats

In healthchecks.io, add a check "Home Assistant backup": period **1 day**, grace **2 hours**. Copy its ping URL. Add a
second, "Home Assistant Pull Backup", for the Mac's pull (as the other services have; step 5).

### 3. Folders, group and settings (on the server)

The backups folder, readable by you (group `homeassistant`) for the Mac's pull, and the settings folder:

```bash
sudo groupadd --system homeassistant && sudo usermod -aG homeassistant "$USER" && sudo install -d -m 2750 -g homeassistant /var/lib/home-assistant/backups && sudo install -d -m 0750 /etc/home-assistant
```

The bucket, region and `age` public key are the ones the other services use; copy them from FreshRSS's backup settings:

```bash
sudo install -m 0600 /dev/null /etc/home-assistant/backup.env && sudo grep -E '^OFFSITE_(BUCKET|REGION|AGE_RECIPIENT)=' /etc/freshrss/backup.env | sudo tee /etc/home-assistant/backup.env > /dev/null
```

Then add the access key and the backup check's ping URL, pasted from your password manager and healthchecks.io
([`backup.env.example`](backup.env.example) has the names):

```bash
sudoedit /etc/home-assistant/backup.env
```

```ini
OFFSITE_ACCESS_KEY_ID=AKIA…
OFFSITE_SECRET_ACCESS_KEY=…
HEARTBEAT_PING_URL=https://hc-ping.com/<uuid>
```

### 4. Deploy and the first backup

On the Mac (it installs the script and timer, restarts HA only if its image changed, and shows the next run):

```bash
deploy/home-assistant/deploy-home-assistant.sh
```

Then, on the server, run a backup now:

```bash
sudo systemctl start home-assistant-backup.service && journalctl -u home-assistant-backup -n 10 --no-pager
```

It shows `Backed up home-assistant-….tar.gz (…): HA's … (Automatic backup …, …, HA …)`, then `Off-site copy uploaded:
s3://…/home-assistant/home-assistant-….tar.gz.age`, and the healthchecks.io check turns green.

### 5. The Mac's pull

On the Mac:

```bash
deploy/mac/install-backup-pull.sh home-assistant
```

It installs the launchd job (09:25 daily, into `~/Backups/HomeAssistant`) and prints one line. Add that line to
`~/.ssh/authorized_keys` for your user on the server (`ttt ~/.ssh/authorized_keys`; it limits the key to read-only rsync
of `/var/lib/home-assistant/backups/`, which you can read through the `homeassistant` group). Put the pull check's ping
URL in its file:

```bash
ttt ~/.config/home-assistant/backup-ping-url
```

Then try it once, straight away so you can allow it in Little Snitch:

```bash
~/.local/bin/home-assistant-pull-backups
```

It ends `ok: newest is home-assistant-….tar.gz`, and the pull's check turns green.

## Restoring

From one of HA's own backups on the server (`/var/lib/home-assistant/config/backups`), or one downloaded from **Settings
→ System → Backups**: on a fresh install, at step 1 of §3 choose **Upload backup** (or pick one already in the backups
folder) instead of creating a new home, and give it the **encryption key** from the emergency kit.

From one of this backup's copies (`/var/lib/home-assistant/backups` on the server, or the Mac's in
`~/Backups/HomeAssistant`), unzip it to HA's own tar first, on the Mac:

```bash
gunzip -k home-assistant-<time>.tar.gz
```

Or from the off-site copy: download `home-assistant/home-assistant-<time>.tar.gz.age` from the bucket (it may first
need restoring from Glacier Deep Archive, up to 12 hours), then decrypt and unzip it on the Mac with the `age` private
key from your password manager:

```bash
age -d -i <key file> home-assistant-<time>.tar.gz.age | gunzip > home-assistant-<time>.tar
```

Then upload that `.tar` as above (**Upload backup**, with the encryption key).

## Removing it

On the server:

```bash
sudo docker compose -f /opt/home-assistant/compose.yaml down --rmi all && sudo rm -rf /opt/home-assistant /var/lib/home-assistant
```

Then `sudo systemctl disable --now home-assistant-backup.timer && sudo rm /etc/systemd/system/home-assistant-backup.* && sudo rm -rf /etc/home-assistant`,
take the `ha` block out of `deploy/caddy/Caddyfile` and redeploy Caddy, and take HA out of `SERVER.md`. Nothing in
the house needs undoing: the hubs, devices and Alexa are untouched.
