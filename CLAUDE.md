# GreenHedges.HomeServer

The services that run on my always-on home server, in one public repository and one .NET 10 solution
(`GreenHedges.HomeServer.slnx`): the Libre and Weather collectors (`src/Collectors/`), their shared code
(`src/Common/`), and the web apps Vehicle Manager (`src/VehicleManager/`), Pay & Pensions (`src/PayAndPensions/`), Utilities
(`src/Utilities/`) and Presents (`src/Presents/`), each with its own `CLAUDE.md` for working on it. What each does and how it's set up: `README.md`,
`docs/<service>/`, `deploy/<service>/`.

## Build and test

```bash
dotnet build                 # warnings are errors (Directory.Build.props)
dotnet test                  # every project's tests; all must pass
docker compose up -d --wait  # local SQL Server (compose.yaml) for the web apps' database and page tests
```

- Package versions live in `Directory.Packages.props` (central package management); project files have no versions.
- Building needs Node.js (npm) as well as the .NET SDK: Common.Web's build restores the web apps' front-end libraries.
- Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm and the CI actions; merge them like any
  other PR, on green CI.
- CI (`.github/workflows/ci.yml`) builds and runs every test, with its own SQL Server, on each PR and on `main`.
- When fixing a bug, add a test that fails without the fix.

## Web apps' pages

Rules for every web app's pages (each app's `CLAUDE.md` has the rest of its front end):

- **Hover text:** write `title="…"` and nothing else. Common.Web's `tooltips.js` (each layout loads it after
  Bootstrap's script, and `tooltips.css` with the other styles, from `~/_content/GreenHedges.HomeServer.Common.Web/`)
  turns it into a Bootstrap tooltip, never the browser's own, and marks what has one: text gets `has-tip` (a dotted
  underline and the help cursor), an icon `has-tip-icon` (the help cursor). Links, buttons and form controls aren't
  marked; their tooltip just names them. Elements added later (a cloned form row) get theirs too.
- Hover text adds something the text doesn't already say (how a figure was worked out, what an abbreviation means,
  what an icon button does); leave the title off rather than repeat what's showing.
- Put the title on the text it explains, not on a block around it: the tooltip is centred on its element, so on a
  card's label or a table cell it points at the middle of the block, away from the text. In a `div`, `th`, `td`, `dt`
  and the like, put it on a `<span>` around the text (`TooltipPlacementTests` checks every page). A dropdown's toggle
  keeps the browser's title (Bootstrap can't put a tooltip on it).
- Shared front-end files live once in Common.Web's `wwwroot/` (a Razor class library), not copied into each app.
- **Front-end libraries** (Bootstrap, Bootstrap Icons, Chart.js, DataTables, jQuery validation) come from npm, never a
  CDN: Common.Web's `package.json` (exact versions, `package-lock.json` committed; Dependabot updates them), restored
  by its build (`npm ci`) and copied into its git-ignored `wwwroot/lib`. Its `.csproj` lists the files copied
  (`FrontEndLibrary`); pages link them as `~/_content/GreenHedges.HomeServer.Common.Web/lib/<package>/<path>` with
  `asp-append-version="true"`. A new file or package goes in both. `FrontEndLibrariesTests` checks every page.
  Install scripts never run (its `.npmrc`, and the build's `npm ci --ignore-scripts`): keep it that way, as npm worms
  spread through them. Dependabot waits 7 days before proposing a version (`cooldown`), past most hijacked releases.

## Git and pull requests

- Never commit to `main`: one branch and PR per change. Merge only on green CI, with a merge commit, then delete the
  branch (GitHub deletes it on merge; delete the local copy too). I usually review the PR first.
- Commit messages and PRs end with Claude's attribution lines.

## Public repository, private notes

- This repository is public. Nothing personal goes in files, commit messages, PRs or issues: names, hosts, IPs,
  usernames, locations, sensor or station ids, registrations, account or health data, ping URLs, keys or passwords.
- Personal details live in the private notes repo `GreenHedges.HomeServer.Notes`, cloned into `notes/` (git-ignored);
  it commits straight to `main`. Script defaults go in the git-ignored `deploy/local.env`; secrets go in user secrets
  locally and `/etc/<service>/env` on the server, never in the repository.

## Editing files

- When suggesting a command that edits a file, on the Mac or the server, use `ttt` (never `nano`, `vim` or another
  editor). For root-owned files on the server use `sudoedit <file>` (never `sudo ttt` or `sudo nano`); it opens ttt
  through `SUDO_EDITOR`. Setup: README.md, "Editing files".

## The server

- Read `notes/server/SERVER.md` before planning or changing anything that runs on the server, and update it (and push
  the notes) when a service, port, user or folder is added or changed.
- SSH to the server is read-only for Claude: give me the commands for anything needing sudo or that changes the server.
- Never run a deploy script (`deploy/**/*.sh`) to test it, not even `--help`: they really deploy. Check them with
  `bash -n` and by reading.
