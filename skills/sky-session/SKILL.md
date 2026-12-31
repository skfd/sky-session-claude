---
name: sky-session
description: Read and drive the user's Claude Code sessions from the command line — list what is unfinished or waiting on them, mark sessions done or abandoned, fork one from an earlier prompt, restart sessions running an older build, close the ones the day is over on, rename one that has drifted from what it is called, resume one in a terminal, start a new one in any folder, or leave a phone-reachable Remote Control session up in every project they worked in lately. Use whenever the user asks about their sessions across projects ("what am I still on the hook for?", "which sessions are stale?", "tick that one off", "clean up my terminals for the day", "fork this from before I asked for X", "open me a session in <repo>", "put my recent projects on my phone"), or when you need to know what is running right now. Windows only; needs Sky Session Claude installed.
---

# sky-session

`SessionCli.exe` reads `~/.claude/projects` and drives the same actions the Sky Session
Claude window drives from a keystroke. Everything it prints is JSON.

```
%LOCALAPPDATA%\Programs\SkySessionClaude\SessionCli.exe
```

That is where `publish.ps1` installs it and where the README suggests putting the two
downloaded exes. If it is not there, try `SessionCli` on PATH. Run `SessionCli help` for the
full surface. If the binary is missing, the app is not installed — say so rather than
guessing at session files by hand.

## The three things a session has

Keep these apart; the CLI does, and conflating them gives wrong answers.

- **Status** — what the *classifier* read from the end of the session file:
  `complete`, `waiting-you`, `waiting-agent`, `cut-off`, `limit`, `error`, `interrupted`.
  Nobody chose it; it is what the last real turn looked like.
- **Disposition** — what the *operator* decided: `done`, `abandoned`, or `none`. Yours to
  set. It never changes the Status: a session marked done keeps whatever it earned.
- **Live** — whether it is open in a terminal *right now*, which build it is on, whether
  Remote Control is connected, and whether restarting it is safe.

`Settled` combines these: complete, marked done, cleared away with `/clear`, or carrying
a standing declaration of `needs-read` or `exhausted` (the
session's own word that it is over, written with `SessionCli state`). A session where the
agent finished and then asked "want me to push?" reads `waiting-you` forever, and a Done
mark or that declaration is what settles it. Declaring state as your last act ends the
transcript on a dangling tool call, so the file reads `cut-off` — expected, and the
standing declaration still settles it.

**`--unfinished` is what to filter on when the question is "what is still outstanding".**
It drops the settled *and* the abandoned — not the same set, because abandoning never
rewrites the Status, so those rows stay honestly unfinished and are still off the hook.
`--disposition abandoned` is how you ask for them back. Unattended sessions — ones nobody
ever spoke in, a program's calls to Claude or a scheduled run — never show in
`--unfinished` either: they report through their own channel or their parent session.
A plain `list` or `--status` still reaches them.

## Reading

```bash
SessionCli list --unfinished          # still on the hook — the useful default
SessionCli list --status waiting-you  # sessions that asked a question and got none
SessionCli list --live                # open in a terminal right now
SessionCli list --stale               # live, but behind the installed build
SessionCli list --project foo --search migration --limit 20
SessionCli show <id>                  # one session in full, plus its fork points
SessionCli live                       # what is running, straight from the registry (fast)
```

`show` is what to run before forking: it lists the prompts the session can branch from,
numbered, which is the `n` that `fork --at-prompt` wants.

## Marking

The user's own verdict, and the app picks it up within a few seconds — no restart.

```bash
SessionCli done <id>...       # ticked off, whatever the file ended on
SessionCli undone <id>...
SessionCli abandon <id>...    # crossed out; keeps its Status, drops out of --unfinished
SessionCli restore <id>...
```

Only mark on the user's say-so. `done` and `abandoned` are judgments about their work, not
inferences you should draw from a transcript.

### Project standing

One level up, a whole project folder can be set aside: is it still worked on at all?

```bash
SessionCli project                                   # what has been set aside
SessionCli project parked prototype-* --note "on hold until the API settles"
SessionCli project done my-website
SessionCli project automated nightly-scraper
SessionCli project active api-server                 # back on the list
```

Names match the folder's leaf name under the project roots (`linkRoots` in
`%APPDATA%\sky-session-claude\settings.json`, default `~/Code`; globs allowed), or pass a path.
`parked` needs `--note`. Anything not active drops out of `--unfinished` and `standby`
and out of the app's default views. `list --projects` carries `Standing` on every row.
Don't infer it from commit dates: sweeps and scheduled jobs make idle repos look fresh.
Only set it on the user's say-so.

## Acting

```bash
SessionCli fork <id> --at-prompt 3    # writes the branch; no terminal, original untouched
SessionCli fork <id> --tip            # the official --fork-session, opens a terminal
SessionCli rename <id> [name]         # rename it where it stands; no name = the policy picks
SessionCli rename --self [name]       # rename the session you are running in
SessionCli rename <id> --ask          # pay a small model to read it and name it
SessionCli restart <id>...            # restart in the terminal it already sits in
SessionCli restart --stale            # prints the plan; add --yes to actually do it
SessionCli close <id>...              # quit it, and close the terminal it sat in
SessionCli close --finished           # end of day; prints the plan, add --yes to do it
SessionCli close --dismissed          # terminals archived from the phone; plan, then --yes
SessionCli resume <id>                # open a terminal and resume
SessionCli new --in <path> --trust    # start one, taking its trust prompt for you
SessionCli new --in <path> --prompt "<brief>" --window <w>   # one already working, as a tab
SessionCli standby                    # prints the plan; add --yes to start them
SessionCli standby --since 12h --yes  # a claude rc host per project touched since then
SessionCli trust <id>                 # answer the trust prompt it is sitting on
SessionCli peek <id>                  # read what that terminal is showing right now
SessionCli inbox --run <path>         # run what the morning brief queued in a file
SessionCli link <id>                  # a skysession:// link that reopens that session
SessionCli link <id> --done           # a link that ticks it off
SessionCli link --new <path>          # a link that starts a session in that folder
```

**`restart` types into a terminal the user is not looking at.** It asks Claude to quit
(Ctrl+C, never `/exit` — that would submit a half-typed draft as a prompt), waits, then
types the resume command at the shell underneath. Nothing is focused and nothing is taken
from what the user is doing, but it is still someone's terminal.

`restart --stale` does nothing until `--yes`. Show the plan first and let the user say go.

**`close` is the end of the workday.** It quits a session the same careful way a restart
does, then types `exit` at the shell underneath so the tab goes too rather than leaving an
empty prompt per session (`--keep-terminal` stops at the session). Where restart and close
part is what a mistake costs: a restart puts the session back, so an unfinished one loses
nothing, while a close takes the terminal away — and an open terminal is how unfinished work
announces itself the next morning.

So `close --finished` sweeps only what it can prove is over: the file ended `complete`, or
the user ticked it off, or nobody ever typed into it. Everything else — an error, a rate
limit, a question they never answered — comes back reported with its reason and still
running. Their own mark outranks the classifier, since `done` and `abandoned` both mean they
are not going back; it never outranks the process, so a busy session stays put whatever it
is marked. Like `restart --stale`, it does nothing until `--yes`.

`close --dismissed` sweeps the terminals whose conversation the user archived from the
phone: the row is gone there, but the process is still running here and the desktop app
still lists it. Sky's keeper closes these by itself after thirty quiet minutes, so reach for
the verb when the user asks why an archived session is still showing, or when Sky is not
running. It reports the ones it is holding with the reason, and does nothing until `--yes`.

`close <id>` is the user pointing, so it proceeds on anything the sweep would merely have
asked about — an unfinished session closes when they name it. It resolves ids against the
live registry the way `peek` does, so a terminal opened this morning and never typed into,
which has no session file at all, is still something you can name and close.

**Remote Control sessions are never closed, and "close everything" does not include them.**
`claude rc` — the host answering the user's phone — publishes no session of its own, and the
conversations under it are `sdk-cli`, so neither form of `close` will touch either. They read
as `interactive` in the registry, so it is the entrypoint that protects them, not the kind.
Ending a phone conversation from the desk is not cleanup.

**`standby` is the leaving-the-desk verb.** Remote Control is per process, so a project with
nothing running is a project the user's phone cannot open — and a phone cannot start one
either. `standby` leaves a `claude rc` host running in each project worked in lately
(`--since 7d` by default, `--recent <n>` to cap it, `--in <path>` for one folder), so the phone
shows their repos instead of an empty list.

Standby starts `claude rc` hosts, never bridged sessions, and always names them after the
repo; the rc skill says why, and why a host is never hand-started.

It sweeps projects, so it takes only folders that are git repos — a home folder or the folder
every repo sits under looks exactly like a project in a transcript and costs a row on a phone
screen that is nothing but rows. `--in <path>` is the user pointing and skips that rule.

Like `restart --stale` and `close --finished`, it prints its plan and does nothing until
`--yes` — show the user the list first. Nothing it does can lose work, but the plan is also
the count of terminals about to appear on their desktop, and a week of work can be a dozen
projects.

**Hosts.** A folder is served when a running `claude rc` has it as its working directory
(`list --hosts`). `bridge-pointer.json` proves nothing either way. A bridged
`claude --remote-control` session is not a host and does not stop standby. Hosts and their
`sdk-cli` conversations are invisible to `close`, so no verb ends one; closing its tab in the
`sky-standby` window does. The rc skill has the detail.

**`rename` is the one verb you may reach for unasked**, because it is the only one that
cannot lose anything: a restart drops a pending approval, `trust` can close a session,
answering a question puts words in the user's mouth. A name is just a name. It is also the
one verb that acts on your own session freely -- `--self` needs no `--force`, since renaming
yourself costs nothing where restarting yourself kills you mid-sentence.

With no name given it asks the naming policy, which is the same answer the app's background
pass would reach. Give a name only when the user gave you one, or when you are the session
and its subject has genuinely changed.

**Only `cli` sessions act on it.** The desktop app and the SDK publish the pipe, accept the
message and do nothing; the failure says so. Those sessions get their name when something
next launches them, so there is nothing to retry.

`--ask` is the one thing here with a real cost, though not a bill: `claude -p` is Claude Code
headless, so under a subscription login nothing is invoiced per call. What it spends is ten to
fifteen seconds of waiting and a slice of the account's rate-limit window -- the same window
this session is drawing from. It is refused outright when a free source could have named the
session, so it is safe to offer; it is still a spend, so offer rather than assume.

`peek` returns the visible screen of a live session's terminal in `Screen`. Reach for it
when a session is running but nothing is happening, and before reporting that a session is
"idle" — idle at a trust prompt, at a permission request, or with a half-typed draft in the
box are different situations, and only the screen tells them apart. It reads and never
types: answering what you find there is the operator's call, so show them the screen and
ask. It resolves against the live registry, so a session with no file yet still works.

`trust` is the only verb that types an answer into a conversation. It presses Enter on
Claude Code's "do you trust the files in this folder?" dialog and nothing else, and only
when it can see that dialog with the yes option selected — the other option is "No, exit",
so an unchecked Enter closes the session. Add `--trust` to `new` to have a launch into a
fresh folder take that prompt on the way up. Both report the screen; neither answers a
permission request or any other prompt, which stay the operator's to decide.

`inbox` (the morning brief's queue file) and `link` (skysession:// offers): read
`reference.md` in this folder before writing either.

`new` opens a terminal in a folder at an empty `claude` prompt, so the user starts the
conversation — or, with `--prompt "<brief>"` (or `--prompt-file <path>`), one that starts
already working on the brief. That is the way to hand work to another session when the user
asked for one: never hand-roll `wt`/`cmd`/`Win32_Process` launch lines, which break on
quoting and on the terminal dying with the job that started it. Any text is safe in the prompt
(it is encoded past cmd and Windows Terminal); about 2,500 characters fit, so for a longer
brief write it into a file in the repo and point a short prompt at it. A brief that asks the
new session to discuss before building is worth saying outright, since it starts unattended.
`--window <name>` opens it as a tab of that Windows Terminal window, so a batch lands in one
window — use one fresh name per batch.

`new` waits for the session to register and returns its id and pid in `Items` (found by the
new pid in the folder, not by name). Without a prompt `list` and `show` only find it once
something is typed. `--in` defaults to the folder you are in, so pass it explicitly when the
user means a different repo. `--name` is worth setting when they will want to find the
session on a phone; leave it off and the CLI derives one from the folder.

**A session in a folder Claude Code has not been trusted in stops before it starts**, on
"Is this a project you trust?". It has written no registry entry and no session file at
that point, so `live`, `list` and `peek` cannot see it at all — the terminal is only
findable by its command line (`Get-CimInstance Win32_Process`). Trust is the operator's
decision: say the folder is waiting on it and ask, rather than answering for them.

Every launch here — `new`, `resume`, `restart`, `fork` — carries `--remote-control`, so a
session started for the user is one they can answer from a phone, and `--chrome`, so it can
drive the browser. Every `standby` host carries `--chrome` too, which is what the phone's
conversations inherit. That is the CLI's doing, not something to add by hand. A host that
predates it gets the flag when it next comes back (`restart --stale`, `restart --host <p>`).
A user without the Claude in Chrome extension turns it off with `"chrome": false` in
`%APPDATA%\sky-session-claude\settings.json`; then no launch or host carries it.

## Rules

- **Ids take any unique prefix**, like a short sha. Ambiguity is an error, not a guess.
- **`--dry-run` works on every acting verb.** Use it when unsure.
- **Nothing touches the session you are running inside** without `--force`. Restarting your
  own session kills you mid-sentence — if a user asks for that, tell them to do it from the
  app or another session rather than reaching for `--force`. `rename --self` is the exception
  and needs no flag: a name is the one thing you can change about yourself safely.
- **A restart or a close is refused when anything could be lost**: a turn in flight, a
  pending approval, a session stopped mid tool step, one running under the desktop app or
  the SDK. The reason comes back with the item; report it rather than retrying.
- **Never sweep on the user's behalf.** `restart --stale` and `close --finished` both print
  their plan and stop; `--yes` is theirs to say, not yours to add.
- Every verb returns `{ Ok, Action, Message, Items }`. Exit code 0 means it did what was
  asked. Naming a session and getting nothing back is exit 1.

## Recipes

**"What am I still on the hook for?"**
```bash
SessionCli list --unfinished
```
Read `Status`, `Project`, `LastPrompt` and `Recap`. Group by project; lead with the ones
whose Status is `waiting-you`, since those are blocked on the user personally.

**"Anything stale?"**
```bash
SessionCli live
```
`Stale: true` means it is running an older build than `Installed`. Then
`SessionCli restart --stale` to show the plan, and `--yes` once they agree.

**"Clean up my terminals, I'm done for the day."**
```bash
SessionCli close --finished
```
Show what it would close and what it would leave, with the reasons — the left-behind list is
the more useful half, since it is tomorrow's work. Then `--yes` once they agree. If they want
one of the unfinished ones gone too, `close <id>` takes it; if they want it ticked off first,
`done <id>` makes it part of the sweep.

**"Take me back to before I asked for X."**
```bash
SessionCli show <id>          # find the prompt number
SessionCli fork <id> --at-prompt <n>
```
The fork is a new session file; the original is never modified. Hand back the resume
command from the result.
