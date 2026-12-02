# Media server: host setup

The media server: **Plex** in Docker, reading the old file server's video, music and photo shares (mounted read-only
on the host), transcoding on the graphics chip, and published on the **LAN** for the Roku TVs as well as through Caddy
for the tailnet. Plus the **photo job**, which keeps a JPEG copy of the photo share sized for TVs (Plex doesn't show
HEIC on Roku), in a share of its own on the old file server. Plex was chosen over Jellyfin after a trial of both
(2026-12-02); why it's set up this way, and the trial: [docs/media-server/PLAN.md](../../docs/media-server/PLAN.md).
The details: the comments in [`plex/compose.yaml`](plex/compose.yaml) and
[`photos/media-photos.sh`](photos/media-photos.sh).

**First:** Docker (Libre collector's [HOST-SETUP §9](../libre/HOST-SETUP.md)), Caddy
([deploy/caddy/HOST-SETUP.md](../caddy/HOST-SETUP.md)) and the **RAM upgrade** (done 2026-11-28: 32 GB): Plex is capped at 2 GB, the
photo job at 1.5 GB.

| Where | What |
|---|---|
| `/srv/media/{videos,music,photos}` | The old file server's video, music and photo shares, read-only CIFS automounts, owned by `media`. Films and TV are folders in the video share. Its "Extra" shares are private and never mounted |
| `/srv/media/photos-tv` | The photo job's copies: a share of their own on the old file server, mounted read-write. Later a dataset on the home server's drives, at the same path |
| `/etc/media-server/` | `compose.env` (LAN address and ids, for Plex), `smb-credentials` (reader), `smb-credentials-tv` (writer), `photos.env` |
| `/opt/plex`, `/var/lib/plex/config` | Plex's compose file; its whole state (`media`) |
| `/opt/media-server/media-photos.sh` | The photo job, run by `media-photos.timer` |

## 1. The media user and folders (on the server)

A system user that runs Plex and the photo job, and owns everything they write. You join its group, to read the
copies and Plex's folders without sudo.

```bash
sudo adduser --system --group --no-create-home --home /nonexistent media && sudo usermod -aG media "$USER"
```

```bash
sudo install -d -m 0755 /srv/media /srv/media/videos /srv/media/music /srv/media/photos /srv/media/photos-tv /etc/media-server && sudo chattr +i /srv/media/videos /srv/media/music /srv/media/photos /srv/media/photos-tv && sudo install -d -m 0750 -o media -g media /var/lib/plex /var/lib/plex/config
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
writer"). Two users, so the job that writes can't touch the originals, and Plex can't change anything.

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

## 4. Plex's settings file

A small file: the LAN address Plex publishes on, and the ids it runs as. It's written from the
host's own values (check the interface name with `ip -br addr` if it isn't `enp1s0`):

```bash
printf 'LAN_ADDRESS=%s\nMEDIA_UID=%s\nMEDIA_GID=%s\nRENDER_GID=%s\nPLEX_CLAIM=\n' "$(ip -4 -o addr show enp1s0 | awk '{print $4}' | cut -d/ -f1)" "$(id -u media)" "$(id -g media)" "$(getent group render | cut -d: -f3)" | sudo tee /etc/media-server/compose.env && sudo chmod 0644 /etc/media-server/compose.env
```

Check it shows the LAN address and three numbers. The LAN address must be a **DHCP reservation** on the router (it
already is: everything here uses it).

## 5. Plex

**Deploy (on the Mac):**

```bash
deploy/media-server/deploy-media-server.sh plex
```

It ends with the container `healthy` and `GET /identity: HTTP 200`.

**The claim** ties the new server to the Plex account. Plex reads a claim token only at its first start, when it has
no token of its own, and a token lasts four minutes, so it's quickest as one command on the server: get a token from
<https://plex.tv/claim> (signed in), run this, and paste the token at the prompt. It recreates the container with the
token, checks the claim (`claimed="1"`), and empties `PLEX_CLAIM=` again whatever happens:

```bash
read -rp "Claim token: " t && sudo sed -i "s|^PLEX_CLAIM=.*|PLEX_CLAIM=$t|" /etc/media-server/compose.env && sudo docker compose -f /opt/plex/compose.yaml up -d --force-recreate && sleep 30 && curl -s http://127.0.0.1:32400/identity | grep -o 'claimed="[01]"'; sudo sed -i 's|^PLEX_CLAIM=.*|PLEX_CLAIM=|' /etc/media-server/compose.env
```

`claimed="0"`: the token expired first; run it again with a fresh one.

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
- **Network:** Custom server access URLs `https://plex.<home domain>:443` (the tailnet, through Caddy, §7); Secure
  connections **Preferred**; no IP addresses allowed without auth. **LAN Networks:** the LAN's range and Docker's,
  `<LAN range>,172.16.0.0/12` (the LAN range from the private notes). Behind Docker, Plex can't tell the TVs are local
  without it, and treats them as remote: the dashboard's bandwidth graph shows them as Remote, and remote-streaming
  limits could apply. (Plex's log labels requests `(WAN)` either way.)
- **Transcoder:** Use hardware acceleration when available **on**, hardware-accelerated video encoding **on**, HDR
  tone mapping **on**; Transcoder temporary directory `/transcode` (the memory-backed folder).
- **Library:** Scan my library periodically **on** (daily); Run a partial scan when changes are detected **off** (SMB
  doesn't report changes). Generate intro and credits video markers **as a scheduled task** (not "…and when media is
  added"): detecting them decodes every title, several CPU cores for a few minutes each, so it belongs in the overnight
  maintenance window (Scheduled Tasks, 02:00-05:00), not straight after a big scan. Video preview thumbnails **never**
  (the biggest job of all, and lots of writes).
- **Each video library** (⋯ → Edit Library → Advanced): Collections **Hide collections but show their items**. Most of
  the MP4 films carry iTunes tags whose Album is the film's title, and Plex makes each Album a collection, so without
  this most of them show twice, as the film and as a one-film collection. At least Movies and Music Videos.
- **Privacy:** turn off what you don't want sent to Plex (crash reports here; usage data isn't among the server's settings:
  look in the Plex account's settings).

**The Roku TVs:** the **Plex** channel, signed in to the Plex account; pick this server by name (the app remembers the
last server it used). In the app's own settings, **Allow DTS-MA on**: without it the app won't direct play films with
DTS-HD MA audio, and Plex converts their audio to Dolby Digital Plus.

**The old file server's Plex:** turn it off once this one is set up, so the TVs can't go back to it.

## 6. The photo job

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

## 7. Caddy

The Caddyfile has the `plex` name. Load it (on the Mac):

```bash
deploy/caddy/deploy-caddy.sh
```

Then from a tailnet device: `https://plex.<home domain>/web` shows Plex's sign-in.

## 8. Check

**Running, and its memory:**

```bash
sudo docker compose -f /opt/plex/compose.yaml ps && sudo docker stats --no-stream plex-plex-1
```

**The LAN port, on the LAN address only** (plus `127.0.0.1` for Caddy):

```bash
sudo ss -tlnp | grep -E ':32400\b'
```

**A transcode in hardware:** play a film with a PGS track on a Roku TV, with the subtitles on. Plex's Dashboard shows
the stream as `Transcode (hw)`, and the graphics chip is busy, the CPU not:

```bash
cat /sys/class/drm/card1/device/gpu_busy_percent && top -bn1 | head -15
```

**10-bit HEVC** is the exception: Plex's own graphics drivers can't decode it on this chip, so a 10-bit HEVC film that
needs a transcode (PGS subtitles, mostly) is decoded and encoded in software, most of the CPU for the whole film. Give
those films a text (SRT) subtitle track instead (PLAN.md, "Decided"): with it the TV draws the subtitles and plays the
file as it is.

## Upgrading

- **Plex:** pick a tag from <https://hub.docker.com/r/plexinc/pms-docker/tags>, change `plex/compose.yaml`, run
  `deploy/media-server/deploy-media-server.sh plex`. Never Plex's own "update available" button: an update inside
  the container is lost when it's recreated.
- **The photo job:** `deploy/media-server/deploy-media-server.sh photos` after a change.

## Removing Jellyfin (after the trial, 2026-12-02)

Once, on the server: the container, its image and its folders. Its LAN port (8096) goes with the container.

```bash
sudo docker compose -f /opt/jellyfin/compose.yaml down --rmi all && sudo rm -rf /opt/jellyfin /var/lib/jellyfin
```

Then Caddy redeployed without its block (§7), and `SERVER.md` updated.

## Removing it all

If Plex goes too: `sudo docker compose -f /opt/plex/compose.yaml down --rmi all && sudo rm -rf /opt/plex /var/lib/plex`;
then `sudo systemctl disable --now media-photos.timer && sudo rm /etc/systemd/system/media-photos.{service,timer} && sudo systemctl daemon-reload`,
`sudo rm -rf /opt/media-server /etc/media-server`, the four `/etc/fstab` lines (then `sudo systemctl daemon-reload`
and a reboot, which leaves the shares unmounted), `sudo chattr -i /srv/media/* && sudo rmdir /srv/media/* /srv/media`
and `sudo deluser media`; the `plex` block out of the Caddyfile and Caddy redeployed. On the old file server: the
copies' share and the two users. The originals are untouched.
