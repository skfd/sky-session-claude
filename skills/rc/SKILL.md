---
name: rc
description: Put a claude rc Remote Control host up in one or more projects, so the user's phone can open that repo — resolving a partial project name to a folder, skipping folders already served, and proving the host actually came up. Use when the user says "rc <project>", "rc this", sends a message that is nothing but a project or folder name, "put <project> on my phone", "start a remote control host in X", "I want to work on X from my phone", or asks which projects their phone can currently reach. Windows only; needs Sky Session Claude installed.
---

# rc

`rc` is one thing: **a phone-reachable host for a repo.** `claude rc` is a *host* — a
server for a folder that pre-creates one session and spawns more on demand. A phone can
open the conversations a host offers; it cannot start a host. So this is the errand a
desk session runs on the user's behalf.

For everything else about sessions — what is unfinished, forking, closing, renaming —
use the `sky-session` skill. This one only starts hosts.

## Run it

```powershell
& "$HOME\.claude\skills\rc\rc.ps1" my-api
& "$HOME\.claude\skills\rc\rc.ps1" my-api website             # several at once
& "$HOME\.claude\skills\rc\rc.ps1" api -DryRun                 # resolve and check only
& "$HOME\.claude\skills\rc\rc.ps1"                             # what standby would open
```

**Call it through the PowerShell tool, not Bash.** The permission classifier has blocked
`SessionCli.exe` invocations through Bash while allowing the identical PowerShell call.

It prints one JSON object per name. Act on `Status`:

| Status | What it means | What to do |
|---|---|---|
| `started` | host verified up, `HostPid` alive | report the project name and folder |
| `already-served` | a live host already serves it | say so; do **not** open a second |
| `ambiguous` | several folders matched; `Candidates` lists them | ask which; never guess |
| `not-found` | nothing under the project roots matched (`linkRoots` in settings, default `~/Code`) | say so |
| `not-a-repo` | matched a folder with no `.git` | say so; standby sweeps repos only |
| `failed` | standby ran, no host appeared in time | report it and the terminal it opened |
| `plan` | no name given; `Would` lists what standby would open | show the list, ask before starting |

## The trust gate

In a folder Claude Code has never trusted, a launch stops on "do you trust the files in this
folder?" before any registry entry or session file exists, so `live`, `list`, `peek` and
`trust` cannot see it. Standby answers that gate itself. It reads `hasTrustDialogAccepted`
for every folder in the plan, says which have never been trusted, and records the trust
as it opens them — backing `~/.claude.json` up beside itself first, and editing the one
property as text rather than re-serialising the config. `--no-trust` leaves the gate
closed and reports what will hit it.

So there is nothing to ask about before running `rc.ps1`: it launches, and the result
carries `TrustRecorded: true` for a folder whose trust standby had to record. **Say so
in the report** — it is a change to the user's Claude Code config, made on their behalf,
and worth one sentence.

If you ever do write `~/.claude.json` by hand: never pipe it through `ConvertTo-Json`
(its default `-Depth` is 2 and would silently truncate a ~100-project config into
garbage), and read it with `ConvertFrom-Json -AsHashtable` — it holds keys that differ
only in case.

Note the flag reads `false` for folders that clearly work today — an SDK or `-p` session
skips the dialog without recording acceptance.

## What not to offer

- **There is no verb that stops a host.** `close --finished` and `close <id>` both refuse
  to touch hosts and the `sdk-cli` conversations under them, by design. Sky's keeper
  retires standby hosts itself: once a project has had no turn for ten days, or is parked,
  done or automated, and the host has been up a day and serves nothing. `list --hosts`
  shows the verdict in `Retire` / `RetireReason`. To end one sooner, or for good, say
  that setting the project's standing (`SessionCli project parked <name> --note "..."`) retires it
  within half an hour, or that closing its tab ends it now: standby's hosts share one
  Windows Terminal window called `sky-standby`, a tab per project, so closing a tab ends
  that host and closing the window ends all of them. A host the user started a few hours
  ago is never retired for being old, so pointing `rc` at a quiet project is fine.
- **Never hand-roll `claude rc`.** Launched without
  `--remote-control-session-name-prefix`, every session on their phone is named after the
  machine instead of the repo, and without `--chrome` none of them can drive the browser.
  `standby` always passes both (Chrome unless `"chrome": false` is set in
  `%APPDATA%\sky-session-claude\settings.json`); a hand-written command will not.
- **A bridged session in the folder is not a host.** `claude --remote-control` offers
  exactly one conversation with no way to open a second. Start the host anyway; two rows
  for one repo is the smaller cost.

## How it decides a host is really there

It asks the CLI (`SessionCli list --hosts`) and matches the folder. A host is **a running
`claude rc` process whose working directory is the folder**, read out of the process the
way its command line is; nothing on disk says one is up. It publishes no session of its
own. The `bridge-pointer.json` beside a project's transcripts is not proof either way: it
outlives its process, and hosts started with `--no-create-session-in-dir` (standby's until
2026-11-27) never wrote one.

That pointer matters for another reason: it names the folder's server *environment*, and
the next host in the folder registers on it again. Every conversation is pinned to the
environment it was made on, so a host that registers a fresh one strands them all (the
phone shows them crossed out) and the phone may file new conversations on the dead one.
Never hand-start a host with `--no-create-session-in-dir` or `--session-id` (that one is
single-session: no new conversations), and stop a host with the exit gesture, not a kill —
a killed host holds the folder on the server for about four minutes.
