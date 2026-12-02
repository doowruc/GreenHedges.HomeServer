# Media server

Films, TV, music and photos for the house's Roku TVs, served from the home server by [Plex](https://www.plex.tv/),
chosen over Jellyfin after trying both side by side (2026-12-02); why, and the trial's results: [PLAN.md](PLAN.md).

- **The files** stay on the old file server for now, shared over SMB and mounted read-only on the home server at
  `/srv/media/videos` (its `Movies`, `Music`, `TV`, `YouTube` and `Theatre` folders are a library each),
  `/srv/media/music` and `/srv/media/photos`; later the home server's own drives, at the same paths.
- **Transcoding** runs on the home server's graphics chip (VA-API), so films with PGS subtitles, which Roku can't
  show, play with the subtitles burnt in. Except 10-bit HEVC, which Plex decodes in software here: those films get a
  text (SRT) subtitle track instead, so the TV plays them as they are.
- **Photos:** a nightly job (`media-photos.timer`, 01:30) keeps a copy of the photo share as JPEGs sized for TVs, in
  a share of its own on the old file server (`/srv/media/photos-tv`), since Plex doesn't show HEIC on Roku. The photo
  library reads the copies.
- **Reached:** on the home LAN for the TVs (through Plex's Roku channel), and on the tailnet at
  `https://plex.<home domain>`.

Setting it up, checking it and removing it: [deploy/media-server/HOST-SETUP.md](../../deploy/media-server/HOST-SETUP.md).

## Day to day

- **New films or photos** on the shares are picked up by the servers' scheduled scans (SMB doesn't report changes), and
  new photos by the nightly job. To see them sooner: the library's ⋯ → Scan Library Files; the photos, `sudo systemctl start --no-block media-photos.service`.
- **The photo job's last run:** `journalctl -u media-photos -n 20` (and its healthchecks.io check).
- **Backups:** Plex's databases and settings nightly at 05:30 (`journalctl -u plex-backup -n 10`, its healthchecks.io
  check "Plex backup"), 7 kept in `/var/lib/plex/backups`, 30 on the Mac, encrypted off-site. Restoring:
  HOST-SETUP.md, "Restoring Plex".
- **A film that won't play** on a TV: Plex's dashboard shows whether it's transcoding, why, and whether in hardware
  ("(hw)"). PGS subtitles always mean a transcode; a text (SRT) track for that film avoids it. A file whose name
  starts with a dot is hidden on Linux, so neither scan sees it.
- **Upgrading Plex:** a new image tag in a PR and a deploy (HOST-SETUP.md, "Upgrading"), never the button in Plex.
