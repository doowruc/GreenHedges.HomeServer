# Media server: host setup

The media server trial: **Jellyfin** and **Plex** side by side in Docker, reading the old file server's video and
photo shares (mounted read-only on the host), transcoding on the graphics chip, and published on the **LAN** for the
Roku TVs as well as through Caddy for the tailnet. Plus the **photo job**, which keeps a JPEG copy of the photo share
sized for TVs (no server shows HEIC on Roku), in a share of its own on the old file server. Why it's set up this way, and what the trial should show:
[docs/media-server/PLAN.md](../../docs/media-server/PLAN.md). The details: the comments in
[`jellyfin/compose.yaml`](jellyfin/compose.yaml), [`plex/compose.yaml`](plex/compose.yaml) and
[`photos/media-photos.sh`](photos/media-photos.sh).

**First:** Docker (Libre collector's [HOST-SETUP §9](../libre/HOST-SETUP.md)), Caddy
([deploy/caddy/HOST-SETUP.md](../caddy/HOST-SETUP.md)) and the **RAM upgrade** (done 2026-11-28: 32 GB): each server is capped at 2 GB, the
photo job at 1.5 GB.

| Where | What |
|---|---|
| `/srv/media/{videos,music,photos}` | The old file server's video, music and photo shares, read-only CIFS automounts, owned by `media`. Films and TV are folders in the video share. Its "Extra" shares are private and never mounted |
| `/srv/media/photos-tv` | The photo job's copies: a share of their own on the old file server, mounted read-write. Later a dataset on the home server's drives, at the same path |
| `/etc/media-server/` | `compose.env` (LAN address and ids, for both servers), `smb-credentials` (reader), `smb-credentials-tv` (writer), `photos.env` |
| `/opt/jellyfin`, `/var/lib/jellyfin/{config,cache}` | Jellyfin's compose file; its settings, library database and caches (`media`) |
| `/opt/plex`, `/var/lib/plex/config` | Plex's compose file; its whole state (`media`) |
| `/opt/media-server/media-photos.sh` | The photo job, run by `media-photos.timer` |

## 1. The media user and folders (on the server)

A system user that runs both servers and the photo job, and owns everything they write. You join its group, to read
the copies and the servers' folders without sudo.

```bash
sudo adduser --system --group --no-create-home --home /nonexistent media && sudo usermod -aG media "$USER"
```

```bash
sudo install -d -m 0755 /srv/media /srv/media/videos /srv/media/music /srv/media/photos /srv/media/photos-tv /etc/media-server && sudo chattr +i /srv/media/videos /srv/media/music /srv/media/photos /srv/media/photos-tv && sudo install -d -m 0750 -o media -g media /var/lib/jellyfin /var/lib/jellyfin/config /var/lib/jellyfin/cache /var/lib/plex /var/lib/plex/config
```

`chattr +i` makes the empty mount folders unwritable while nothing is mounted on them, so a missing share can never
fill the NVMe (the mounts sit on top as usual). `lsattr -d /srv/media/*` shows the `i`.

## 2. Packages (on the server)

The photo job's tools: libheif's `heif-convert`, ImageMagick and `exiftool`. `cifs-utils` is likely there already
(the books copy used it). Ubuntu's libheif has no HEVC decoder of its own, and HEIC photos are HEVC: without
`libheif-plugin-libde265`, `heif-convert` is there but fails on every HEIC ("Decoder plugin generated an error").

```bash
sudo apt install cifs-utils libheif-examples libheif-plugin-libde265 imagemagick libimage-exiftool-perl
heif-convert --list-decoders | sed -n '/HEIC/,/JPEG/p'   # lists libde265 under "HEIC decoders"
```

## 3. The shares

**On the old file server:**

- A new share for the **copies** (name in the private notes), on a drive with room for about 30 GB. Its folder goes
  **beside** the other shares' folders, never inside one: inside the photo share, the job would find its own copies
  as photos and copy them again, every night. Keep it out of the old file server's backups too (the copies are
  remade from the originals).
- A **reader** user that may only **read** the video, music and photo shares, and nothing else (none of the "Extra" shares:
  they're kept private on purpose).
- A **writer** user that may **read and write** the copies' share, and nothing else.

Each with a long random password, saved in your password manager ("Old file server media reader" and "… media
writer"). Two users, so the job that writes can't touch the originals, and the servers can't change anything.

**On the server:** their credentials, in root-only files. Create them empty, then type each password in yourself:

```bash
sudo install -m 0600 /dev/null /etc/media-server/smb-credentials && sudoedit /etc/media-server/smb-credentials
```

```text
username=<the reader user>
password=<its password>
```

```bash
sudo install -m 0600 /dev/null /etc/media-server/smb-credentials-tv && sudoedit /etc/media-server/smb-credentials-tv
```

```text
username=<the writer user>
password=<its password>
```

Then one line per share in `/etc/fstab`, with the old file server's name and the share names from the private notes:

```bash
sudoedit /etc/fstab
```

```text
//<file server>/<video share>  /srv/media/videos  cifs  ro,vers=2.1,credentials=/etc/media-server/smb-credentials,uid=media,gid=media,file_mode=0444,dir_mode=0555,iocharset=utf8,nofail,_netdev,x-systemd.automount,x-systemd.mount-timeout=30  0  0
//<file server>/<music share>  /srv/media/music   cifs  ro,vers=2.1,credentials=/etc/media-server/smb-credentials,uid=media,gid=media,file_mode=0444,dir_mode=0555,iocharset=utf8,nofail,_netdev,x-systemd.automount,x-systemd.mount-timeout=30  0  0
//<file server>/<photo share>  /srv/media/photos  cifs  ro,vers=2.1,credentials=/etc/media-server/smb-credentials,uid=media,gid=media,file_mode=0444,dir_mode=0555,iocharset=utf8,nofail,_netdev,x-systemd.automount,x-systemd.mount-timeout=30  0  0
//<file server>/<copies share> /srv/media/photos-tv  cifs  rw,vers=2.1,credentials=/etc/media-server/smb-credentials-tv,uid=media,gid=media,file_mode=0664,dir_mode=0775,iocharset=utf8,nofail,_netdev,x-systemd.automount,x-systemd.mount-timeout=30  0  0
```

- **`ro`**, and a reader account, for the originals: nothing here can change them. The copies' share is the only one
  mounted read-write, with the writer account (the containers still see it read-only).
- **`x-systemd.automount`**: mounted the first time something looks, so a boot with the old file server off neither
  hangs nor leaves the mount missing for good. The containers see it through `rslave` (compose files).
- **`vers=2.1`**: the newest the old file server offers.
- **A space in a share name** is written `\040` (fstab splits fields on spaces): a share called `My Share` is
  `//<file server>/My\040Share`.

Load them and look:

```bash
sudo systemctl daemon-reload && sudo systemctl restart remote-fs.target && sudo -u media ls /srv/media/videos /srv/media/music /srv/media/photos /srv/media/photos-tv | head -20 && sudo -u media touch /srv/media/photos-tv/.write-test && sudo -u media rm /srv/media/photos-tv/.write-test && findmnt -t cifs
```

The four shares listed as `media`, the write test silent, and `findmnt` showing three `ro` and the copies `rw`.

**Later, the hard drives:** mount their datasets at the same `/srv/media/...` paths (and take these lines out), and the
libraries carry on without a rescan.

## 4. The servers' settings file

Both servers read the same small file: the LAN address they publish on, and the ids they run as. It's written from the
host's own values (check the interface name with `ip -br addr` if it isn't `enp1s0`):

```bash
printf 'LAN_ADDRESS=%s\nMEDIA_UID=%s\nMEDIA_GID=%s\nRENDER_GID=%s\nPLEX_CLAIM=\n' "$(ip -4 -o addr show enp1s0 | awk '{print $4}' | cut -d/ -f1)" "$(id -u media)" "$(id -g media)" "$(getent group render | cut -d: -f3)" | sudo tee /etc/media-server/compose.env && sudo chmod 0644 /etc/media-server/compose.env
```

Check it shows the LAN address and three numbers. The LAN address must be a **DHCP reservation** on the router (it
already is: everything here uses it).

## 5. Jellyfin

**Deploy (on the Mac):**

```bash
deploy/media-server/deploy-media-server.sh jellyfin
```

It ends with the container `healthy`, `GET /health: HTTP 200`, and the graphics chip's driver with its H.264 and HEVC
profiles (`VLD` decode, `EncSlice` encode). No profiles listed: stop and check `/dev/dri/renderD128` and the render
group.

**First run, from the Mac on the LAN** (not over Tailscale: the LAN port is open, so no tunnel is needed), straight
after the deploy, as whoever gets there first becomes the administrator: `http://<server LAN name>:8096`.

1. **Language** English (UK); **administrator** account (save it in your password manager first, "Home server
   Jellyfin").
2. **Libraries** (Jellyfin's paths, not the host's):
   - **Movies:** content type Movies, folder `/media/videos/Movies`.
   - **Music Videos:** content type Music Videos, folder `/media/videos/Music`.
   - **TV:** content type Shows, folder `/media/videos/TV`.
   - **YouTube:** content type Shows, folder `/media/videos/YouTube` (a folder per series, episodes named `s01e01`).
   - **Theatre:** content type Movies, folder `/media/videos/Theatre`.
   - **Music:** content type Music, folder `/media/music` (the music share: MP3 and AAC; its iTunes `.m4p` purchases
     are copy-protected and won't play anywhere but Apple's apps).
   - Only those folders of the video share: its other folders (`West Ham`, `Wildlife Cam`) stay out unless you add a
     library for one later.
   - **Photos:** content type Photos, folder `/media/photos-tv` (the photo job's copies, §7; empty until it has run).
     Not `/media/photos`: the originals have HEIC and Live Photo videos.
   - For each: metadata language English, country United Kingdom; **real-time monitoring off** (SMB shares don't
     report changes: the scheduled scan picks them up); **trickplay images off** (lots of writes and CPU for scrub-bar
     previews).
3. **Remote access:** leave "Allow remote connections" **on** (the tailnet comes through Caddy, which Jellyfin counts
   as remote); automatic port mapping (UPnP) **off**. Nothing is published to the internet either way.

Then, as administrator, **Dashboard**:

- **Playback → Transcoding:**
  - Hardware acceleration **Video Acceleration API (VAAPI)**, device `/dev/dri/renderD128`.
  - Hardware decoding for **H264, HEVC, HEVC 10bit, VP9, VP9 10bit** (not AV1: the chip can't).
  - Hardware encoding **on**. HEVC encoding **off** to start (H.264 suits every Roku).
  - **Tone mapping on** (HDR films with burnt-in subtitles come out in SDR).
  - **Throttle transcodes on**, **delete segments on**.
  - Transcode path: empty, or `/cache/transcodes` (the memory-backed folder). Anything else writes to the NVMe.
- **Networking:** Known proxies: the Jellyfin network's gateway, from
  `sudo docker network inspect jellyfin_jellyfin_net --format '{{(index .IPAM.Config 0).Gateway}}'` (Caddy's requests
  arrive from it). LAN networks: the LAN's range (from the private notes), so the TVs count as local.
- **Users:** an account for each person in the house (passwords in your password manager), not administrators.

**Over the tailnet:** the Caddyfile's `jellyfin` name (§8), `https://jellyfin.<home domain>`, for the phone, iPad and
Mac apps.

**The Roku TVs:** add the **Jellyfin** channel, server `http://<server LAN address>:8096` (the address, in case a TV
can't resolve the LAN name), and sign in.

## 6. Plex

**The claim token** ties the new server to the Plex account and lasts four minutes, so: get one from
<https://plex.tv/claim> (signed in), put it after `PLEX_CLAIM=` in `/etc/media-server/compose.env`, and deploy straight
away:

```bash
sudoedit /etc/media-server/compose.env
```

```bash
deploy/media-server/deploy-media-server.sh plex
```

Once the deploy says `healthy` and `GET /identity: HTTP 200`, **empty `PLEX_CLAIM=`** again (the deploy reminds you).
No restart is needed: the token is only read at the first start, and the next deploy recreates the container without
it.

**Does the plex user get the graphics chip?** The image runs Plex as its own `plex` user (with the media user's ids),
which needs the render group:

```bash
sudo docker compose -f /opt/plex/compose.yaml exec plex id plex
```

The render group's number (from `compose.env`) should be in the list. If it isn't, hardware transcoding can't work:
note it and stop there, as it needs a change to the compose file.

**First run, from the Mac on the LAN:** `http://<server LAN address>:32400/web`, signed in to the Plex account. Give
the server a name (not the old file server's), then the libraries, each its own: **Movies** (type Movies)
`/media/videos/Movies`; **Music Videos** (type Other Videos: Plex has no music video library type, and a Music
library expects audio) `/media/videos/Music`; **TV** (type TV Shows) `/media/videos/TV`; **YouTube** (type TV Shows)
`/media/videos/YouTube`; **Theatre** (type Movies) `/media/videos/Theatre`; **Music** (type Music) `/media/music`; **Photos**
`/media/photos-tv`. Then
**Settings**, with **Show Advanced** on:

- **Remote Access: disabled.** Nothing is published to the internet.
- **Network:** Custom server access URLs `https://plex.<home domain>:443` (the tailnet, through Caddy, §8); Secure
  connections **Preferred**; no IP addresses allowed without auth.
- **Transcoder:** Use hardware acceleration when available **on**, hardware-accelerated video encoding **on**, HDR
  tone mapping **on**; Transcoder temporary directory `/transcode` (the memory-backed folder).
- **Library:** Scan my library periodically **on** (daily); Run a partial scan when changes are detected **off** (SMB
  doesn't report changes).
- **General / privacy:** turn off what you don't want sent to Plex (crash reports, usage data).

**The Roku TVs:** the **Plex** channel, signed in to the Plex account: the new server shows beside the old one. Pick it
by name.

**The old file server's Plex** stays until the trial is decided (PLAN.md, step 9): don't remove its libraries yet.

## 7. The photo job

A healthchecks.io check, "Media photos", period **1 day**, grace **6 hours** (the first run takes hours). Then its
settings file, with the ping URL typed in yourself:

```bash
sudo install -m 0600 /dev/null /etc/media-server/photos.env && sudoedit /etc/media-server/photos.env
```

```text
HEARTBEAT_PING_URL=https://hc-ping.com/<uuid>
```

(See [`photos/photos.env.example`](photos/photos.env.example) for the optional settings.) Install it (on the Mac):

```bash
deploy/media-server/deploy-media-server.sh photos
```

That enables the nightly timer (01:30) but doesn't run it. **First, a dry run**, which only counts:

```bash
sudo -u media /opt/media-server/media-photos.sh --dry-run
```

`<n> photos on the share, 0 copies; <n> to convert, 0 to delete`. At about 0.3-0.6 MB a copy, check the copies'
share has room (about 48,000 photos is 15-30 GB). Note the count in the private notes.

**Then the first run**, now rather than at 01:30 (it carries on if you log out):

```bash
sudo systemctl start --no-block media-photos.service && journalctl -u media-photos -f
```

Ctrl+C stops following, not the job. When it's done: `systemctl status media-photos` (`status=0/SUCCESS`) and the
check green. Once the photo libraries have scanned, look at a few photos you know on a TV: the right way up, in date
order, HEIC ones included. After that it runs nightly, converting only new and changed photos.

**A photo that won't convert** (a damaged file) doesn't stop the others, but fails the run, and so every night's run
until it's fixed or taken off the share: `journalctl -u media-photos` names it (`Could not convert …`).

**If a run says a share "isn't mounted":** the old file server was off or unreachable; the run stopped without
touching anything. It runs again the next night, or start it once the server is back.

**If a run says "would delete … copies":** the share was probably empty or half-mounted. Check `ls /srv/media/photos`;
if photos really were deleted, run it once with `PHOTOS_MAX_DELETE_PERCENT=100` set
(`sudo -u media env PHOTOS_MAX_DELETE_PERCENT=100 /opt/media-server/media-photos.sh`).

## 8. Caddy

The Caddyfile has the `jellyfin` and `plex` names. Load it (on the Mac):

```bash
deploy/caddy/deploy-caddy.sh
```

Then from a tailnet device: `https://jellyfin.<home domain>` shows Jellyfin's sign-in, `https://plex.<home domain>/web`
Plex's.

## 9. Check

**Both running, and their memory:**

```bash
sudo docker compose -f /opt/jellyfin/compose.yaml ps && sudo docker compose -f /opt/plex/compose.yaml ps && sudo docker stats --no-stream jellyfin-jellyfin-1 plex-plex-1
```

**The LAN ports, on the LAN address only** (plus `127.0.0.1` for Caddy):

```bash
sudo ss -tlnp | grep -E ':(8096|32400)\b'
```

**A transcode in hardware:** play a film with a PGS track on a Roku TV, with the subtitles on. Jellyfin: Dashboard →
Active devices → the stream's info shows the transcode reason (subtitle) and the video codecs; the log line for it
(`sudo docker compose -f /opt/jellyfin/compose.yaml logs --since 5m | grep -i vaapi`) shows VA-API. Plex: Dashboard
shows the stream as `Transcode (hw)`. And the graphics chip busy, the CPU not:

```bash
cat /sys/class/drm/card1/device/gpu_busy_percent && top -bn1 | head -15
```

The test set (PLAN.md, "Before it starts" and step 7) and its results go in the private notes.

## Upgrading

- **Jellyfin:** pick a release from <https://github.com/jellyfin/jellyfin/releases> and read its notes; change the
  `image:` tag in `jellyfin/compose.yaml` (the full tag from Docker Hub) and run
  `deploy/media-server/deploy-media-server.sh jellyfin`.
- **Plex:** pick a tag from <https://hub.docker.com/r/plexinc/pms-docker/tags>, change `plex/compose.yaml`, run
  `deploy/media-server/deploy-media-server.sh plex`.
- **The photo job:** `deploy/media-server/deploy-media-server.sh photos` after a change.

## Removing one (when the trial decides)

The loser, on the server (`jellyfin` or `plex`):

```bash
sudo docker compose -f /opt/plex/compose.yaml down --rmi all && sudo rm -rf /opt/plex /var/lib/plex
```

Then its block out of `deploy/caddy/Caddyfile` and Caddy redeployed, its compose file out of the repository, and
`SERVER.md` updated. Its LAN port goes with the container.

**Everything** (if neither stays): both servers as above; then
`sudo systemctl disable --now media-photos.timer && sudo rm /etc/systemd/system/media-photos.{service,timer} && sudo systemctl daemon-reload`,
`sudo rm -rf /opt/media-server /etc/media-server`, the four `/etc/fstab` lines (then `sudo systemctl daemon-reload`
and a reboot, which leaves the shares unmounted), `sudo chattr -i /srv/media/* && sudo rmdir /srv/media/* /srv/media`
and `sudo deluser media`. On the old file server: the copies' share and the two users. The originals are untouched.
