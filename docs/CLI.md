# SessionCli

[← README](../README.md)

Everything the window does, **`SessionCli.exe`** does from a command line — no window, no UI, output as JSON. It shares `SessionCore` with the app, so the two agree on how a session's status is classified, when a restart is safe, and where your marks live; there is no second implementation of any of it to drift.

That covers two rather different callers. Some tools (like the morning brief) run in a sandbox that can't read `~/.claude/projects` directly, and just want the list: a scheduled task on the host runs `SessionCli.exe --json <path>` to refresh a file the sandbox can then read — see `schedule-add.ps1` — and `inbox` carries what the brief decided back the other way. And an agent sitting in one session can look at all the others, and act on them.

```powershell
# Reading
SessionCli                          # every session as JSON (same as `list`)
SessionCli list --unfinished        # only what is still on the hook — the useful default
SessionCli list --status waiting-you --project foo --search migration
SessionCli list --live              # open in a terminal right now
SessionCli list --stale             # live, but behind the installed build (hosts too)
SessionCli list --hosts             # every Remote Control host, behind or not, and whether Sky would retire it
SessionCli show <id>                # one session in full, with its fork points
SessionCli live                     # what's running, straight from the registry
SessionCli peek <id>                # what a live session's terminal shows right now

# Marking — yours, not the classifier's; the app picks these up within seconds
SessionCli done <id>...             # and undone, abandon, restore

# Acting
SessionCli fork <id> --at-prompt 3  # writes the branch; no terminal, original untouched
SessionCli fork <id> --tip          # the official --fork-session, in a new terminal
SessionCli restart <id>...          # restart in the terminal it already sits in
SessionCli restart --stale          # prints the plan; add --yes to actually do it
SessionCli restart --host <project> # one Remote Control host, by folder or name
SessionCli close <id>...            # quit it, and close the terminal it sat in
SessionCli close --finished         # end of day; prints the plan, add --yes to do it
SessionCli close --dismissed        # the terminals archived from the phone; same two steps
SessionCli resume <id>              # open a terminal and resume
SessionCli resume <id> --force      # end whatever holds it, then resume
SessionCli new --in <path> --trust  # start one, and take its trust prompt for you
SessionCli new --in <path> --prompt "<brief>" --window <w>  # one already working, as a tab in <w>
SessionCli standby                  # a Remote Control host per recent project
SessionCli trust <id>               # answer the trust prompt a session is sitting on
SessionCli inbox --run <path>       # run what the morning brief queued in a file
```

`resume` refuses when a session is already open, and it is right to: two `--resume`s of one conversation are two processes writing one file. But that check reads the registry, and the registry only holds sessions that got far enough to write an entry — a CLI that starts and then hangs holds a terminal nothing in the registry knows about. Every verb then calls it "not open in a terminal", and the session is stranded with no way back through the tool that stranded it.

So the holder is looked up by command line as well: a resumed session carries `--resume <id>` from the moment the process exists, whether or not startup ever finishes. `resume` says which of the two found it — *already open in a terminal (pid 36988)* versus *running (pid 51380) but never registered — it may be stuck starting up* — and `--force` ends the holder and resumes in the terminal it vacated. Unlike `restart` it does not ask Claude to quit first: a hung process is precisely the one that will not answer a Ctrl+C. The conversation is on disk either way, so a kill costs only what lived in the process — a turn in flight, an unsent draft — which is why it takes `--force` to say so.

`peek` reads a live session's screen — the visible window of its console, borrowed the same way a restart borrows it, with nothing focused and nothing typed. It answers the question the session file cannot: a terminal blocked on Claude Code's "do you trust this folder?", a permission it is waiting to be granted, a draft sitting in its input box — none of that is written anywhere until it is answered. It resolves ids against the live registry rather than the projects folder, so a session that has been opened but not yet typed into (which has no file at all) can still be looked at.

`close` is the end of the workday: it asks a session to quit, then types `exit` at the shell underneath so the tab goes too rather than leaving you an empty prompt per session (`--keep-terminal` stops at the session). It asks the same question a restart does — nothing in flight, nothing half-typed, no approval pending — and then the one a restart never has to. A restart puts the session back; a close takes it away, and an open terminal is how unfinished work announces itself in the morning. So `--finished` sweeps only what it can prove is over: the file ended complete, or you ticked it off, or nobody ever typed into it. Idle-but-unfinished — an error, a rate limit, a question you never answered — is reported with the reason and left where it is. Your own mark outranks the classifier, since `done` and `abandoned` both mean you are not coming back; it never outranks the process, so a busy session stays put whatever you marked it. Like `peek`, `close <id>` resolves ids against the live registry, so a terminal opened this morning and never used — which has no file at all — is something you can name and close.

`close --dismissed` sweeps a different set: the terminals whose conversation you archived from the phone. Archiving there cuts the link and leaves the process running, and Sky's keeper closes those by itself once the archive has stood for thirty minutes with nothing typed since ([STANDBY.md](STANDBY.md#terminals-archived-from-the-phone)). This verb is the same sweep by hand, for when Sky is not running or you want to see what it is holding and why. It asks nothing about how the session ended, because archiving was your answer to that.

`trust` answers Claude Code's "do you trust the files in this folder?" — the dialog a session stops on before it will start in a folder Claude Code has not seen. It is the only verb that types an answer into a conversation rather than at the shell around it, so it is the narrowest one here: it presses Enter, on that one dialog, and only when it can see the dialog with "Yes, I trust this folder" selected. That check is the point rather than politeness — the second option is "No, exit", so the same keystroke on a screen where the selection has moved closes the session instead of trusting the folder. Anything it will not answer comes back with the screen and nothing typed. `new --in <path> --trust` makes sure a session it starts never reaches that dialog: before the terminal opens it records the trust in `~/.claude.json`, the same text edit and backup standby makes, so a launch into a fresh repo comes up ready to work. Only if that write fails does it fall back to watching the new terminal for up to 30s and answering the dialog the way `trust` does.

`new --prompt` is how a session hands work to another one rather than asking you to open a terminal and retype the brief: the new session starts already working on it (`--prompt-file` reads the brief from a file). A prompt is text somebody wrote, and on its way to `claude.exe` it crosses `cmd`, sometimes Windows Terminal, then Windows PowerShell — each with characters it acts on: `%PATH%` expands, a quote ends the command early, a `;` splits the tab in two, a curly apostrophe closes the string. So a command carrying any of them travels as `-EncodedCommand`, and the prompt is quoted the way PowerShell 5.1 hands a native program its arguments; quotes, ampersands, semicolons, backslashes, newlines and both apostrophes arrive byte for byte. About 2,500 characters fit on a command line once encoded — past that, put the brief in a file in the repo and point the prompt at it. `--window <name>` opens it as a tab of that Windows Terminal window instead of a window of its own, so a batch lands together. Either way `new` then waits for the session to register and reports its id and pid, found by the process that was not there before rather than by name: a session can register under its folder-derived name and take the chosen one a moment later.

`new` is the one verb that names no session, because the id it would name does not exist until the CLI writes its first record. It opens a terminal in a folder at a fresh `claude` prompt — `--in` defaults to the folder you are in, `--name` to whatever the CLI derives — and the session joins `list` under its own id once you have typed something into it.

`standby` is the verb for walking away from the desk: a Remote Control host in every project you have worked in lately. It has a page of its own, [STANDBY.md](STANDBY.md).

`SessionCli help` prints the lot, including the `list` filters (`--disposition`, `--limit`, `--top`, `--newest-per-project`, `--context-window`, `--json <path>`).

A session id can be shortened to any unique prefix, like a short commit sha — resolved by a directory walk, so acting on one named session never pays for a scan of all of them. Every verb answers with the same `{ Ok, Action, Message, Items }` envelope and sets an exit code to match, and every acting verb takes `--dry-run`.

Two things these verbs will not do without being told twice, because they drive real terminals:

- **`restart --stale`, `close --finished` and `close --dismissed` state their plan and stop.** They only act on `--yes`. Each sweep takes only the sessions where nothing can be lost — provably idle, and either stale or over — and reports each one it left with the reason, exactly as the button does.
- **Nothing touches the session the command is running inside** without `--force`. An agent restarting its own session kills itself mid-sentence — and for a host that reaches one level further, since quitting a host takes down the conversation the command is running in with it.

`restart --stale` sweeps the `claude rc` hosts too; [STANDBY.md](STANDBY.md#keeping-hosts-current) says how a host is judged, and what `list --stale --hosts` and `restart --host` report.

Ctx% switches to a 1M budget for sessions detected on the extended context window: either a turn exceeded 200k tokens, or the session ran on the model configured with the `[1m]` suffix in `~/.claude/settings.json` (transcripts don't record the window themselves).

The pre-verb command line still works exactly as it did — `SessionCli --json <path> --top 50` emits the same fields in the same order, with the new ones (`Disposition`, `Settled`, `Live`) appended where no reader of named fields will notice.

## The brief's inbox

The scheduled task that writes `sessions.json` gave the morning brief a way to *read* your sessions, and nothing else. Whatever you decided at 7am — resume that one, tick this one off, it's dead, drop it — you carried back to the machine yourself and re-typed. `inbox` is that channel's return path: the brief writes a `commands.json` into the same folder it reads `sessions.json` from, and a scheduled task on the host runs `SessionCli inbox --run <path>` to carry it out. `schedule-add.ps1` registers both halves — the daily scan out, and the inbox back every five minutes, running interactively because the whole point is a terminal you can see.

The point of using the folder rather than a port is that there is nothing to defend. No listener, no token, no firewall rule, and nothing a web page you happen to be browsing can reach — the only writers are the sandbox that already has the folder mounted and processes already running on this machine. It also means the brief can be read anywhere, including on a phone that has no way to reach this machine at all: the decisions ride back in a file and land when the task next fires.

```json
{
  "issuedAt": "2026-08-23T07:12:00+01:00",
  "source": "dispatch",
  "commands": [
    { "action": "resume",  "id": "abc1234" },
    { "action": "done",    "id": "def5678" },
    { "action": "abandon", "id": "9f0e1a2" },
    { "action": "new",     "in": "C:\\Users\\kk\\Code\\address-vault" }
  ]
}
```

The file is written by an agent in one shot, with no chance to see an error and correct it before tomorrow, so the parser is forgiving about spelling — `action`/`verb`/`do`, `id`/`session`/`sessionId`, `in`/`folder`/`path`/`cwd`, an array with no wrapper — and unforgiving about everything that decides what runs. Guessing a field name wrong should cost a re-read; guessing an action wrong would cost someone's terminal.

Three rules follow from the caller not being in the room:

- **Nothing runs twice.** The queue is moved to `commands.last.json` *before* the results are written to `commands-result.json`, so a task firing every minute finds an empty inbox on the second minute. A missing file is success, not an error — the ordinary case is that nobody queued anything, and a task that logged a failure every minute for being asked to do nothing would be switched off within a week.
- **Nothing runs late.** A queue older than `--max-age` (default 120 minutes) is refused whole. The failure that prevents is specific: the machine is off when the brief writes, and a week later a boot opens six terminals acting on decisions about sessions that have all moved on.
- **Nothing is trusted.** No queued command carries `--force` or `--trust`, `fork` and `trust` are not actions the inbox will run at all, and `new` may only start in a folder that already has sessions in it. That last one is an allowlist nobody has to maintain, because it is a list of places you have already worked — a queue can open a session in any of your repos and in none of the places that are not.

Every command runs through the very verb a person would have typed, which is the point: it inherits their refusals — the session this process is running in, a terminal that still holds the session, a restart that cannot be taken safely — rather than re-deciding any of it against a second, worse copy of the rules. What the verbs report as skipped comes back with the reason attached, so a brief that says *restart 0, skipping 1* also says why.

## From an agent

`~/.claude/skills/sky-session/` teaches an agent the surface above, and — more usefully — the distinction the tool is built on that a transcript alone won't teach: **Status** is what the classifier read from the file, **Disposition** is what you decided, **Declared** is what the session itself said happens next, and **Settled** is the three combined — complete, Done, cleared away, or a standing `needs-read`/`exhausted` declaration. Filtering on Settled is what answers "what am I still on the hook for?" without the noise of sessions that ended on a question you've long since acted on, or that declared themselves over as their last act and have read `cut-off` ever since.

## Spawn gate

`SessionCli spawn-gate` is a `PreToolUse` hook for `Agent|Workflow`. It reads the account's 5-hour and weekly usage from the status line's `~/.claude/widget-data.json`. From 85% it lets a spawn through with a warning; from 95% it refuses, and tells the agent to work inline or stop. That way a fan-out doesn't launch into the limit and have its agents die mid-task, paid for and lost. `--warn N` and `--deny N` move the two lines. Any failure lets the spawn through.

```json
"PreToolUse": [{ "matcher": "Agent|Workflow", "hooks": [{ "type": "command",
  "command": "\"C:/Users/kk/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" spawn-gate", "timeout": 10 }] }]
```
