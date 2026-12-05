# <img src="docs/icon.png" width="30" align="top" alt=""> Sky Session Claude

**Sky keeps your Windows PC a dependable home base for Claude Code.** Every project you are working on stays reachable from your phone through sleep, updates and reboots, and one number on the taskbar <img src="docs/tray-count.png" width="24" align="top" alt=""> says how many sessions still need you.

Claude Code's Remote Control lets a phone talk to a session on your PC, but only to a process that is already running, in the folder it was started in. Walk away with nothing running and the phone shows an empty list. Let the machine sleep, update itself or reboot, and what was running is gone. And once a dozen agents are at work across a dozen repos, knowing which finished, which are stuck and which are waiting on an answer from you is a job in its own right.

Sky does that job. It is three things over one shared core:

- **A keeper** that leaves a Remote Control host in every project you have worked in this week, and puts back any that die.
- **A ledger** of every session on the machine: what it was doing, whether it finished, whether it needs you. It reads the transcripts, your own marks, and what each session declared about itself.
- **A command line**, `SessionCli`, that agents, scheduled tasks and the morning brief use to start, restart, close and mark sessions while you are away from the desk.

The window is the view onto all of it when you are at the machine: every session as a card, double-click to jump back in.

## Reachable from your phone

Remote Control is per process, so a project with nothing running is one your phone can neither open nor start a session in. Sky therefore starts with Windows, into the system tray, and puts this week's projects on **standby**: a `claude rc` host in each, as tabs of one Windows Terminal window called `sky-standby`. The phone shows a list of your repos instead of an empty one, every conversation named after its project, every one with the Chrome tools (unless you turn that off).

While Sky runs it looks every minute. A host that died to a network drop or a sleep is typed back into the tab it left; a tab nothing needs any more closes; a host that keeps failing waits longer each time; a host whose project has had no turn for ten days, or has been parked, is taken down once it is serving nothing. Hosts keep their Remote Control environment across restarts and reboots, so yesterday's conversations on the phone still point at a live machine. When Claude Code updates itself in place, `SessionCli restart --stale` brings the hosts onto the new build along with the sessions, without touching one that is busy.

[docs/STANDBY.md](docs/STANDBY.md) has the rest: a host versus a session, what standby passes over and why, the keeper's rules, and the startup entry.

## What still needs you

The number on the taskbar counts the sessions still on the hook. Four things decide whether a session is:

| | Who says | What it can say |
|---|---|---|
| **Status** | the classifier, from the transcript's last real turn | `complete`, `waiting-you`, `waiting-agent`, `cut-off`, `limit`, `error`, `interrupted` |
| **Disposition** | you, with a keystroke or `SessionCli done` | done, abandoned |
| **Declared** | the session itself, as its last act | `runnable`, `blocked`, `needs-read`, `exhausted`, with a one-line note |
| **Settled** | all of the above | complete, ticked done, cleared away with `/clear`, or a standing `needs-read`/`exhausted` |

A session is on the hook while it is not settled, unless you crossed it out, parked its project, or nobody ever sat in it (a scheduled run reports through its own channel). Declarations are what keep the count honest: an agent that finishes and then asks "want me to push?" reads `waiting-you` to the classifier forever, but if it declared `needs-read` on the way out, it has said there is nothing left to do but read.

The count is only as accurate as the declarations, and agents only make them if your `CLAUDE.md` asks them to and a `Stop` hook reminds them. [docs/AGENT-SETUP.md](docs/AGENT-SETUP.md) has the snippet and the hooks to paste.

*Optional:* the same ledger can feed a **morning brief**, if you run one somewhere that cannot read `~/.claude` itself. A scheduled task writes the session list where the brief can read it. The brief writes back a `commands.json` of what you decided over coffee (resume this one, tick that one off, start one in that repo), and `SessionCli inbox` carries it out through the same verbs, with the same refusals, a person at the keyboard would get.

## Driven by agents

Everything the window does, `SessionCli.exe` does without a window, answering in JSON:

```powershell
SessionCli list --unfinished                  # what is still on the hook
SessionCli state <s> --self --note "..."      # a session saying what happens next
SessionCli new --in <path> --prompt "<brief>" # hand work to a new session, already working
SessionCli restart --stale                    # catch every idle session and host up to the installed build
SessionCli close --finished                   # end of day: close what is provably over
SessionCli standby                            # a Remote Control host per recent project
```

A session that spots work belonging in another repo starts a session there with the brief instead of asking you to retype it. Sweeps print their plan and act only on `--yes`, and take only what cannot lose work. Nothing touches the session the command runs in without `--force`. `SessionCli spawn-gate` is a hook that stops agents fanning out into the usage limit, and `skysession://` links let a brief or a `TODO.md` point at a session or start one.

The [`sky-session`](skills/sky-session) skill teaches an agent this surface, and [`rc`](skills/rc) puts a project on your phone by name. Copy both into `~/.claude/skills`. [docs/AGENT-SETUP.md](docs/AGENT-SETUP.md) covers them, the permission line, and the hooks. Every verb is in [docs/CLI.md](docs/CLI.md), and the links are in [docs/LINKS.md](docs/LINKS.md).

## The window

![Sky Session Claude — the session list](docs/screenshot.png)

Each card is one session: its name, repo and age, your last prompt, what the agent last did, and its status, context fill and size. A green dot means it is open in a terminal right now, and a double-click jumps to that tab; otherwise it resumes the session in a new tab of the `sky` Windows Terminal window, which opens on your second screen if you have one. **F** forks it at the tip or from before any earlier prompt, **Ctrl+R** restarts it in the terminal it already sits in, **D** ticks it done and **X** crosses it out, and **Ctrl+Z** takes a mark back. The list filters by text, status and project, updates live as sessions change, and follows the Windows theme, dark mode included.

Closing the window tucks it into the system tray, where the count keeps running. [docs/WINDOW.md](docs/WINDOW.md) is the full tour.

## Install

1. Download **`SkySessionClaude.exe`** and **`SessionCli.exe`** from the [latest release](https://github.com/skfd/sky-session-claude/releases/latest).
2. Put both in `%LOCALAPPDATA%\Programs\SkySessionClaude`. That's where the skills and the docs expect `SessionCli` to be.
3. Run `SkySessionClaude.exe`. Each exe is a single self-contained file, so no .NET runtime or installer is needed.
4. To have standby come back after a reboot, make Sky start with Windows. Building from source does this for you (`publish.ps1`). With the downloaded exe, run this once:

   ```powershell
   Set-ItemProperty HKCU:\Software\Microsoft\Windows\CurrentVersion\Run 'Sky Session Claude' "`"$env:LOCALAPPDATA\Programs\SkySessionClaude\SkySessionClaude.exe`" --tray --standby"
   ```

   `--tray` starts it without a window. `--standby` puts this week's projects on standby as soon as it has scanned. `startup-remove.ps1` takes it back out.
5. Optionally, set your agents up for it: [docs/AGENT-SETUP.md](docs/AGENT-SETUP.md).

You need Windows 10 or 11 and Claude Code, signed in. Windows Terminal is strongly recommended, because sessions and standby hosts open as its tabs. Sky launches every session with `--remote-control` and `--chrome`. If you don't use the Claude in Chrome extension, turn the second one off in [Sky's settings](docs/AGENT-SETUP.md#4-skys-own-settings).

Windows SmartScreen may warn about an unrecognized app the first time (the binary is unsigned). Click **More info → Run anyway**.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
# Run in-place
dotnet run --project src/SessionApp

# Produce the release single-file exe in dist/ AND refresh the stable install
# under %LOCALAPPDATA%\Programs\SkySessionClaude (what the Start-menu shortcut runs).
# It also registers the skysession:// handler and the start-with-Windows entry.
./publish.ps1

# Just build dist/, leave the installed app alone
./publish.ps1 -SkipInstall
```

## Project layout

The split between the core and the app is "does this need a desktop?", not "is this the model?". Scanning, classifying, forking, deciding whether a restart is safe, typing into someone's terminal, and remembering your marks all work with no window in sight, so they live in the core and both front ends share them. What genuinely needs a desktop — raising a window, picking the right Windows Terminal tab — is the only thing left in the app.

- **`src/SessionCore`** — session scanning, session-file parsing, status detection, live-refresh cache/watcher; the live-session registry and process tree, the console-input writer that restarts a session in place, the fork writer, the restart policy, and the disposition store. `SessionUri` parses `skysession://` links and is the whole security boundary of that feature; `LinkRoots` says which folders one may open a session in; `ClaudeLaunch`, `LaunchLine` and `SessionResume` are the one copy each of how a session is launched, how a folder line is written, and what reopening one means.
- **`src/SessionApp`** — the WPF card list and view model; `SessionWindows` raises the terminal showing a live session; `TrayIcon`/`CountIcon`/`TrayMenu` put the count in the notification area; `LinkHandler` answers a clicked `skysession://` link in a launch that shows no main window and exits; `Theme/` holds the light/dark palettes, the themed control chrome, and the system-theme watcher.
- **`src/SessionCli`** — the headless front end: the JSON scan the morning brief reads, the inbox that runs what it decided, the links it writes, and the verbs an agent drives.
- **`src/SessionCore.Tests`** — unit tests for the core and the CLI's argument parsing.
- **`skills/`** — the `sky-session` and `rc` skills for `~/.claude/skills`.
- **`schedule-add.ps1`** / **`schedule-remove.ps1`** — *optional*, only if you run a morning brief: register/remove the two tasks it needs: the daily one that refreshes `sessions.json` for it to read, and the short-interval one that runs the `commands.json` it writes back.
- **`protocol-remove.ps1`** — take the `skysession://` handler back out; `publish.ps1` puts it in.
- **`startup-remove.ps1`** — stop Sky starting with Windows, and clear the on/off record Settings keeps beside the entry; `publish.ps1` puts it in.

## License

MIT
