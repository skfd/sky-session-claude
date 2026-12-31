# Next

What is queued for this repo, one item per heading. A session picking up work
starts here; a session finishing one removes it or rewrites it as what is left.

## Terminals archived from the phone are closed: what is left to see (2026-12-30)

Built 2026-12-30 (`DismissedTerminals`), not released: the installed Sky is still v1.18.3,
so its keeper does not do this yet. The user's report was "sessions archived from phone
still displayed in claude code desktop". The two they named were terminal sessions
night-advisors had opened in morning-briefs. Their rows were archived, their links cut,
their processes still running. The user chose: close such terminals automatically.
Rules in [STANDBY.md](docs/STANDBY.md#terminals-archived-from-the-phone).

- The signal is the CLI's own transcript record (code 4090), not the server. The server
  also archives a finished desktop scheduled run's row by itself, an hour after it ends.
- **An archived row stays archived.** Three sessions archived on 12-16 and 12-18 and
  resumed in terminals on 12-21 got the record again 3, 13 and 28 seconds after their
  first reply. That is why the keeper waits thirty minutes. Not tested directly: resume
  an archived session, prompt once, and watch for the record at the end of the turn.
- **Not yet seen from the keeper.** After the release, archive a terminal session on the
  phone and read `standby.log` for `keeper: closed "…"` about half an hour later.
- Six more terminals were in this state on 2026-12-30 (`close --dismissed` lists them).
  Whether to close them was put to the user.
- Not done, and not asked for: ticking the session off (a done mark) when its row is
  archived. A closed one that ended unfinished still shows under `--unfinished`.
- Out of reach: sessions started in the desktop app keep their own archive flag
  (`isArchived` in `%APPDATA%\Claude\claude-code-sessions`), and the app does not read the
  server's. Four were open there with archived rows. Its own setting "Archive inactive
  sessions" (Never, on 2026-12-30) is the nearest thing to a fix.

## Rename still skips terminals that inherited sdk-cli (2026-12-10)

v1.18.2 taught restart and close to reach `sdk-cli` entries that are really terminals
(`LiveSession.ShellParented`), and the launcher no longer passes the entrypoint on. Rename was
left alone: `MainViewModel.Renameable` and `SessionRenamer` still test `Entrypoint == "cli"`,
so the background naming pass skips those tabs. Most of them closed in tonight's sweep. A tab
already open keeps the word across a restart (its shell still holds the variable), so the
case lasts until those shells go. Fix: test `InTerminal` there too, once a rename has been
seen to work on one.

## Sweeps archive their hosts' empty rows: what is left to see (2026-12-07)

Shipped in v1.18.1, installed and running since 19:12 on 2026-12-05. The user chose
to release before the restart test below was run ([STANDBY.md](docs/STANDBY.md#empty-rows-after-a-sweep),
`QuietRows`). The user's rule: mass starts should leave no sessions around, and a single
start (rc, `standby --in`, `restart --host`) keeps its new one. The trigger was 14 empty
`<project>-<word>-<word>` rows on the phone that morning, with these causes:

- **Wi-Fi lost connectivity at 05:04** (WLAN-AutoConfig 4003) and was back by 05:09.
- **From 05:16 all 18 standby hosts were gone.** The keeper put them back in five rounds
  (05:17 to 05:52). Every round died again until the last one held.
- **Only the round that held made rows**, one per host: 18 rows, 4 of which the user
  archived. I archived the other 14 by hand through the API, and all 18 hosts stayed up.

Retirement was not involved.

Still to see:
- **Archiving works end to end.** The keeper put back comentality.com in a new tab at
  21:08 on 2026-12-05 and archived its row, comentality-com-abstract-bonbon, at 21:09.
  The queue emptied after that.
- **A host does come back on a pointer whose row is archived.** Seen at the
  2026-12-15 reboot: nine of the ten hosts standby opened at 18:31 had a pointer
  naming an archived row. All ten came up on the environment they had before, and
  no new empty rows appeared.
- **Environments were not reused on the morning of 12-05**, though they were on
  12-15. address-importer-friend's 00:31 and 05:48 hosts registered different
  environments (env_01Km… and env_01Rew…), and so did night-advisors' 22:55 and
  05:52 hosts (env_01Dw… and env_01KB…). Why that morning differed is unknown.
- **Why the rounds kept dying is unknown.** The network had been back for a while,
  and a ~4-minute "already served" hold does not explain a death 17 minutes later.
  Standby's hosts write no log. The only other day with the same loop is 2026-11-27
  (the reboot test). Giving hosts `--debug-file` would answer it next time.

## Retiring standby hosts: the timer path works (2026-12-05)

Confirmed: the keeper retired power-pages-examiner, crs-guessing-game and
StreetComplete-fast at 00:12 on 2026-12-05 (`keeper: retired ...` in standby.log),
exactly the preview's three. Each tab closed and none was reopened. Still left: the
copy of the rc skill in ~/.claude/skills says hosts are never retired. Copy
skills/rc over it.

## Restore phone/desktop sessions after a reboot (found 2026-11-27)

After a restart every Remote Control conversation showed a crossed-out laptop
in the desktop app. Login standby (`--tray --standby`) had started fresh hosts,
and each fresh host registers a new *environment* on the server. Tested on
guelph-bike-parking that evening (debug logs, `--debug-file`):

- **A conversation is pinned to the environment it was made on.** The
  server's `bridge/reconnect` refuses to move one ("Session does not belong to
  this environment"). A dead environment's conversations are crossed out until
  something serves *that* environment again.
- **New phone conversations go to a dead environment.** Once a folder had
  several, Test, Test 2 and Test 3 all queued on an environment nothing served
  and showed "thinking" forever; a host reusing that one took them at once.
  The phone seems to pick the newest one registered.
- **rc already knows how to come back.** A host writes
  `projects/<folder>/bridge-pointer.json` (environmentId, sessionId); the next
  `claude rc` in that folder logs "Found prior environment … requesting reuse"
  and registers on it, and the server re-queues its conversations. **But only
  when create-session-in-dir is on**: `--no-create-session-in-dir`, which
  standby passes since v1.11.1 (to stop empty sessions), turns the reuse off,
  so every standby host makes a new environment and orphans the old one.
- `claude rc --session-id <id>` also revives an environment, but in
  single-session mode: no new conversations. Not the tool for hosts.
- One host per device+folder: a second gets 409 "already served", and a host
  killed without signing off holds the folder about 4 minutes.
- **Bridged terminal session**: `claude --resume <id> --remote-control`
  reattaches to its own `cse_` id (its transcript has a `bridge-session`
  record). **Desktop-app session**: reconnects when sent a message in the app.

Built (dev, 2026-11-27): `ClaudeLaunch.Host` no longer passes
`--no-create-session-in-dir`, and `restart --host/--stale` drops either form
from standby's hosts, so each folder keeps one environment and standby's hosts
come back on it at login. Stop hosts with the exit gesture, not a kill: a
killed host holds its folder ~4 minutes.

**Reboot of 2026-12-15 (Windows Update, 18:29): the host half works.** All ten
hosts came back on their old environments. What happened to the conversations:

- **Hosted, reconnected:** guelph-parks-layer's by itself at 18:31 (its pointer
  named that conversation). night-advisors' came back at 19:04, most likely
  because it was opened in the app.
- **Hosted, reconnected late:** "Widgets: what's next — sc-open-quests" came
  back at 22:50 under the host that had been up since 18:31, most likely when it
  was opened. So a hosted conversation stays crossed out until then, and that is
  not a fault. Unexplained: the server logged `computer_unreachable` for it at
  18:41:55, ten minutes after that host started.
- **Terminals with Remote Control: all four stayed dead**, because nothing
  reopens them. `SessionCli resume` put each back on its own conversation, with
  the server reading `connected` and no duplicate rows. A question that was open
  on screen does not survive: it comes back as "Interrupted · no answer saved".

Built 2026-12-15 (v1.18.3, `OpenTerminals`): the keeper writes the open Remote
Control terminals to `open-terminals.json` each minute, and a `--standby` start
in a new sign-in reopens the unfinished ones (the user's choice, over all of
them or asking first). A standing `blocked` or `runnable` claim outranks a
`complete` ending; without that, "iPhone dark mode" would have stayed closed.
Rules in [STANDBY.md](docs/STANDBY.md#starting-with-windows).
- Tested on the installed build with a faked restart (a snapshot dated to an
  earlier sign-in, one of the four terminals closed): it reopened that one on its
  own conversation, connected, with no second row, and left the three open ones
  and a finished one alone.
- **Not yet seen across a real reboot.** After the next one, read the `sign-in:`
  lines in standby.log and check each conversation is connected.
- A terminal closed cleanly has its row archived by the CLI, and resuming it
  un-archives it. A restart leaves the row in place, crossed out.

Fallback for anything orphaned: resume as a fresh entry (the title survives
since 748be71).

State left on guelph-bike-parking: the host serves `env_01Pfr…`, where the
phone sends new conversations; Bike lane sits on `env_018o…` and is crossed out
again. The old pointer is in the scratchpad if wanted, not kept.

## A NEXT.md queue in every repo, shown by Sky

"Handoff" came up in 29 prompts and "what's next" in 12 over Sep 8 – Nov 7.
Give each repo one file — this one is the first — that says what is queued,
and let Sky show it beside the session list, so "what's next" in a project is
answered without opening a session. Decide the format (plain headings, or
something with ready/blocked like Beads' `bd ready`) and what Sky shows:
count, first heading, or the lot.

## Smoke tests: ship the quieter keeper log

Shipped in v1.16.0 (2026-11-09): the test gate, `SharedStores`, `SessionCli
doctor` with Sky's heartbeat, and `publish.ps1` relaunching with `--standby`.
The task "Sky Session Claude doctor" runs at 06:45 and 17:30. The release
notes have their slice, taken with the new `--snapshot` flag.

Shipped in v1.17.0: the keeper writes a held reason only when it changes
(`KeeperNotes`), and `standby.log` trims at 1 MB instead of 256 KB. A backoff
still logs every minute, because its countdown changes, so the doctor's
five-minute rule holds.

Changelog slices from now on: `SkySessionClaude.exe --snapshot <png>
--element StatusBar` (or no `--element` for the whole window, `--view
projects` for that view, `--search <text>` to narrow the list to one row)
draws the window with no screen needed. The
whole-window shot shows real session titles, so crop before publishing.

## `/clear`: show an inherited name on the card

`clear-start` is wired as a `SessionStart` hook (matcher `clear`) since
2026-11-09. Optional later: show `TitleInherited` on the card (dimmed name).

## Dropped: the done-check (2026-11-09 to 2026-11-24)

`state exhausted|needs-read` ran the repo's `.claude/sky-check.json` and
recorded the result. Dropped with the user: about 95 checks in 15 days, and
the only failure was false (the dev exe locking its own dll). Whether a
conversation is over says nothing about whether the code works, so tests
belong with merges. It also pushed one session to declare `blocked` to avoid
the run. `DeclarationStore` ignores the old `check` entries in
`declarations.json`.

Left: the installed CLI still has the code until the next release. It runs
nothing now that the repos' `sky-check.json` files are gone.

## Loose ends from settle-by-declaration (2026-11-20)

- `close --finished` (`ClosePolicy`) still judges by Status + disposition
  only: a live terminal whose session declared exhausted reads "idle, but
  unfinished (cut-off)" — offered, never swept. Teaching it
  `Declaration.Settles` means threading the declaration into its callers.
- A needs-read project card opened via `OpenProject` with Hide completed on
  now hides the very session that holds the report (it is settled). Maybe
  OpenProject should drop the filter, or the card should link `StateFrom`.
- Both settle rules (declared-over, unattended — `0df1e6b`) reach the
  installed CLI, the Stop hook and the scheduled export only at the next
  release; until then the installed exe still lists ~129.

## Park projects on purpose: design + catalogue review

Of 160 repos under `~/Code`, 40 of the 80 outside any family had no commit in
30+ days, and 24 of 25 `experiment-*` repos are idle (runner paused since
09-20).

Decided with the user 2026-11-08:
- **Status is declared, not derived.** Last-commit age lies here: ~25 repos
  look 2 weeks fresh only from cross-repo sweeps (GoatCounter, JOSM links,
  title-casing), and 5 are fed by scheduled jobs. Age, sessions and
  sweep/bot detection only *propose* a status during review.
- **Vocabulary:** active / parked / done / automated (a scheduled job keeps
  it alive; off the list, but still flagged if the job breaks). Parked and
  done carry a note: why, and what would wake it.
- **Store:** Sky's own, a `ProjectStatusStore` beside `declarations.json` and
  `dispositions.json`. A CLI verb sets it, globs allowed
  (`park experiment-* --note "runner paused"`), non-git folders too.
  `--projects` carries a `Status` field.
- **Consumers:** Sky's list hides parked/done by default; morning brief,
  `rc`/recent-projects-on-phone, stale sweeps and the palace quest log skip
  them; parking clears a lingering declared state (battle-agents,
  obsidian-personal, historical-presence-map have sat `blocked` 47–59 days);
  the palace draws parked fog distinct from forgotten fog.
- **Families are tagged in the same review pass** (city `*-address-import`,
  `guelph-*`/`toronto-*` layers are all untagged in
  `mind-palace/families.json`); parking a family parks its members.

Built 2026-11-09 (`5a13350`): `SessionCli project <standing> <names>`,
`standings.json`, `Standing` on `--projects` rows; `--unfinished`, standby and
the app's default views and tray count skip set-aside projects. Reaches the
installed CLI in v1.16.0.

Reviewed with the user 2026-11-09: 106 of ~156 repos set aside (40 parked,
47 done, 19 automated; `SessionCli project` lists them with notes). The
`skfd` duplicate went to the Recycle Bin (its one unmerged branch is in
`skfd-profile`), `obsidian`'s notes were committed (it stays active), and
`families.json` gained `address` and `layers` (mind-palace `45cda09`).

Left: the palace reading `Standing` and drawing parked fog apart from forgotten fog;
automated projects whose job breaks still surfacing.

## Know whether the user is asleep (Apple Watch)

The schedule in `~/.claude/CLAUDE.md` says asleep from 00:00, which is the
aim; prompts often run to 02:00. Instead of guessing from the clock: an iOS
Shortcuts personal automation on Sleep Focus on/off (the watch's sleep
schedule drives it) posts `asleep`/`awake` to a small endpoint; SessionCli
reads it, and the scheduler, `stop-check` and push notifications respect it.

Designed with the user 2026-11-08, not started ("not yet"):

- Two facts, three modes. Awake: runs and pings. Asleep away: runs, pings
  held. Asleep at home: quiet, nothing starts and nothing pings.
- One shortcut on Sleep Focus on/off sends both facts: asleep/awake, and
  home = current Wi-Fi is the home network. No separate geofence needed.
- Sleep Focus is schedule + manual toggle + alarm dismissal, not measured
  sleep (HealthKit sleep samples land the next morning).
- `SessionCli presence` -> `{mode, since, source, stale}`; scheduled tasks,
  `stop-check`, push notifications and the Sky tray read it.
- A prompt into any session on this PC counts as awake until the next
  Sleep-on. A state older than ~20h is stale and the clock in
  `~/.claude/CLAUDE.md` takes over.
- Open: the transport. Worker + KV (recommended), an ntfy topic (nothing to
  deploy), or Tailscale (if adopted, the PC becomes reachable directly).

## What `new --prompt` left for later

`new --prompt` and `--window` shipped in v1.15.3-dev (2026-11-09). Two pieces
were left out on purpose:
- **Job objects.** Shipped in v1.17.1 (2026-11-09, `OutsideJob`). A desktop-app Code session's CLI sits in a
  private job (flags `0x800`) that the app ends on quit. When the launcher
  descends from the app, terminals go through `Win32_Process.Create` instead.
  Proven live: after the app restarted, the terminal opened by the dev `new`
  from inside that job survived, and the in-job controls died. Package
  identity does not reach an agent's shell, so the ancestry check is what
  fires. Cowork runs in a VM and is not affected. `SessionCli doctor` has a
  `launch` line saying which way and why.
- **Prompts from the inbox and from links.** The morning brief writes its queue
  from a sandbox, and a link can be clicked from anywhere; letting either
  carry a prompt widens what they can make a session do, so decide the limits
  first.

## `new --trust` missed the trust prompt in a never-opened folder

Seen 2026-11-09 from a Remote Control session (guelph-sidewalks-layer)
starting one in guelph-bike-layer, a repo no Claude session had ever opened:
- `new --in <bike> --prompt-file <brief>` sat on "Do you trust this folder?";
  it reported "had not registered after 30s".
- The same with `--trust` said "No trust prompt appeared within 30s" and
  "had not registered after 30s". The process was alive, no registry entry,
  no transcript, no `hasTrustDialogAccepted` in `~/.claude.json`: the
  prompt was up and was missed. That launch had `--chrome --remote-control`,
  so startup may run past 30 s.
- `new --in <bike> --trust` with no prompt printed nothing at all, exit code
  not checked, and left the prompt up again.
- `trust <pid>` answered "No session matches": trust resolves against the
  registry, and a session at the trust prompt has not registered, so the one
  moment `trust` is needed is the one it cannot address.

The workaround was writing `projects["C:/Users/kk/Code/guelph-bike-layer"]
.hasTrustDialogAccepted = true` into `~/.claude.json` and launching again;
`new --prompt-file` then registered and started. To look at: a longer or
screen-driven wait for `--trust`, `trust` taking a pid or folder for an
unregistered terminal, and why the no-prompt launch printed nothing. Or have
`--trust` just set the flag before launching, since the user asked for it.

## Elsewhere, from the same review (2026-11-08)

Not Sky work; noted here so they are not lost. Each wants its own session.

- **Family knowledge in one place** (address family first). The same facts
  sit in 3–4 project memory stores and drift. Move shared facts to a doc in
  `address-importer-friend`, `@import` it from each city repo's CLAUDE.md,
  keep memory for what is local to one project.
  **Done 2026-11-09:** `address-importer-friend/FAMILY.md` (+ `docs/knowledge/`),
  imported by the engine and 17 city checkouts (not Oakville); duplicated
  memories removed from the engine, Toronto and Guelph stores; the
  out-of-tree import is approved per project in `~/.claude.json`.
- **Fan-out cost.** Decided 2026-11-09: gate only, no model tiering. The week
  to 11-08 split about half subagents (all Opus, mostly ontario-osm grading
  batches), and ~54 agents died mid-task on the 5-hour limit.
  `SessionCli spawn-gate` is built (warn 85%, refuse 95%; README "Spawn
  gate"); shipped in v1.16.0 and wired as a `PreToolUse` hook
  (`Agent|Workflow`) on 2026-11-09. Done.

## `new --trust`: record the trust up front, as standby does

Seen 2026-11-11: kk-init ran `SessionCli new --in <fresh ~/Code folder>
--trust --name ...`. It opened the terminal, then reported "No trust prompt
appeared within 30s" and "It had not registered after 30s". The session
never came up, presumably stuck on the trust dialog. `rc.ps1` (standby) on
the same folder then worked first time, with `TrustRecorded: true`.

The reason: `new --trust` still watches the terminal for the dialog and
answers it (the helper shared with `trust`, Commands.cs ~2276). Standby has
written `hasTrustDialogAccepted` through `SessionCore/ClaudeTrust.cs` since
v1.11.0. Make `new --trust` call `ClaudeTrust` before launching (same backup,
same one-property text edit), and keep watching the screen only as a
fallback if anything. kk-init depends on it for every new project.

**Done 2026-11-17:** `new --trust` now calls `ClaudeTrust.Grant` before the
terminal opens and reports "Folder trust: ..." in its message. The screen
watch runs only if the grant fails. Proven live: kk-init's task-beholder
launch had sat at the dialog from 21:40. The rebuilt CLI on the same folder
recorded trust and registered on the first poll. Two loose ends from the
2026-11-09 item above are still open: `trust` cannot address an unregistered
pid, and the old binary's run printed nothing at all. The registered name
also came back `task-beholder-0f` despite `--name 'Task Beholder'`.

Followed up the same evening:
- **The name is a race, not a bug.** A minute later `~/.claude/sessions/44076.json`
  read `"name": "Task Beholder", "nameSource": "user"`. `new` caught the
  first registry write, which still had the derived name, before the CLI
  applied `--name`. It's cosmetic and fixes itself. If it ever matters,
  `Registered` could re-read once when `nameSource` is `derived` and a name
  was asked for.
- **"Printed nothing" was most likely the caller timing out.** The old slow
  path is a 30 s trust wait plus a 30 s register wait. The 2026-11-17 caller
  gave up at 60 s and its captured output came back empty, though the
  process later exited 0. With trust recorded up front, that path is now
  only the fallback.
- **`trust` on an unregistered pid** matters much less now that
  `new --trust` never meets the dialog. Leave it unless something else
  starts sessions in untrusted folders.
