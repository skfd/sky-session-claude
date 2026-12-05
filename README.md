# <img src="docs/icon.png" width="30" align="top" alt=""> Sky Session Claude

A tiny Windows desktop app that shows all your **Claude Code sessions** in one place and lets you jump back into any of them with a double-click.

Claude Code stores every session as a session file (a `.jsonl`) under `~/.claude/projects`. Once you have dozens of them across several repos, finding the one you want — *"which session was I in when I asked it to fix the migration?"* — turns into archaeology. This app scans those session files and lays them out as a filterable list of cards so you can see at a glance what each session was doing, whether it finished, and how full its context got.

![Sky Session Claude — the session list](docs/screenshot.png)

It follows the Windows apps theme, so the same list in dark mode:

![Sky Session Claude — dark mode](docs/screenshot-dark.png)

## What it shows

Each card is one session, four lines tall:

| Line | Meaning |
|---|---|
| **Title** | Session name, plus the repo it belongs to and how long ago it was last worked on |
| **Prompt** *(italic)* | Your most recent message in that session |
| **Recap** | A short summary of what the agent last did, clipped to two lines (hover for the rest) |
| **Meta** | `complete`, `waiting-you`, `waiting-agent`, `cut-off`, `limit`, `error`, `interrupted` · how full the context window is (auto-detects 1M-token sessions) · session file size on disk · then, for a session running right now, the two things only true while it runs: **↻ 2.1.239** if it is on an older build than the one installed, and **RC** if Remote Control is connected to it |

A card whose session is **open in a terminal right now** gets a small green dot before its title. It answers the question you'd otherwise answer by alt-tabbing through terminals — *is this one already up somewhere?* — and marks exactly the cards where a double-click jumps to that window instead of starting a second `claude --resume` against the same session. The dots are polled every few seconds rather than driven by the file watcher, because closing a terminal writes to no session file and a dot left lit would send a double-click looking for a window that is gone.

A session is matched to its process by name, and updating renames the binary out from under the processes still running it — `claude.exe` becomes `claude.exe.old.<timestamp>` so the new build can take the name. Matching `claude` alone therefore lost sight of a session at the exact moment it fell behind, which is when you most want to see it: the dot went out on precisely the sessions worth restarting.

Cards are a fixed height, so one long recap can never push the rest of the list off screen. Unfinished sessions get a coloured stripe down their left edge so your eye lands on the ones still waiting on you; completed ones have none. ("Unfinished" = every Status except `complete`.)

The age is the **last real turn** in the session file, not the file's timestamp on disk. Resuming a session appends bookkeeping records (mode, titles, last prompt) the moment it opens, so a file's last-write time says "just now" even when you opened a session, looked at it, and typed nothing — which is exactly when you most want to know it has been sitting for three weeks. A fork still reads as new, though — the age is floored at the file's own creation time, so a fresh file full of copied records doesn't inherit the age of the conversation it branched from.

A session you have come back to shows both sittings: **`2 days ago → 1h ago`** — worked on two days ago, then again an hour ago. A pause of over an hour between turns is what separates one sitting from the next. Both dates are real turns, so opening a session (or answering Claude Code's restore prompt) moves neither; hover for the exact times, and for when it was last opened.

## How Status is decided

Status is read from the **last real turn** — the final meaningful record in the session file, after skipping attachment/snapshot noise. The vocabulary below is used throughout the code and docs; the full list lives in [`docs/GLOSSARY.md`](docs/GLOSSARY.md).

- **Operator** — you, the human who types prompts. **Agent** — Claude, doing the work. (These stay distinct from the raw JSON `user`/`assistant` roles, which are more overloaded than they look.)
- A `user`-role record is one of three **turns**: an **operator turn** (you typed text), a **tool-result turn** (a `tool_result` came back), or a **harness turn** (tooling injected it — `<system-reminder>`, `/clear`, `<task-notification>`).
- A **close-out** is a terminal operator turn that thanks rather than asks ("thank you", "all good"). It reads as done — though usually the agent has already replied, so the session is `complete` regardless.

So: last real turn is an agent turn → `complete` (or `waiting-you` if it ends in a question); an operator/harness turn → `waiting-agent`; a stalled tool step → `cut-off`; an error/limit record → `error`/`limit`.

## What it does

- **Double-click a card** → if that session is already open in a terminal (the ones wearing a green dot), jumps to that window; otherwise opens a new PowerShell terminal in that repo and runs `claude --resume <id>`, dropping you straight back into the session. (In Windows Terminal it lands on the exact tab: the session's console title names it, and the right window and tab are found by that name. Two sessions idling under the same title are indistinguishable, so that case settles for raising the window.)
- **Copy resume command(s)** → copies the resume command for every selected card to the clipboard.
- **Fork a session** (**F**) → branch the selected session into a new one, picking where it branches off: **at the tip** (the official `claude --resume --fork-session`) or **from just before any earlier prompt**. The from-a-point fork writes a new session file containing only the conversation up to that moment (session records form a `uuid`/`parentUuid` tree, so the app copies the chosen record's ancestry under a fresh session id) and resumes it — handy for "back to before I asked it to do X, but keep the original too". The original session is never modified; a fork you don't like is just a session file you delete. Note the record format is internal to Claude Code, so a future CLI version could change it — worst case a fork fails to resume, the original is always safe.
- **Restart a session** (**Ctrl+R**), or **Restart stale (N)** for all of them at once → Claude Code updates in place, so every session keeps the build it started with and a dozen terminals start asking to be restarted at the same moment. This does it for you, *in the terminal the session is already sitting in*: it borrows that terminal's console the same way the green dot does, asks Claude to quit, and types the resume command at the shell underneath. No window is raised and nothing is taken from whatever you are doing. A session with Remote Control connected comes back with it — `/remote-control` is per-session and dies with the process, so the resume asks for it again, and the restart is only reported done once the session says it reconnected. It also comes back under the same name: the CLI names a session from its folder plus a suffix drawn fresh at every launch and never revisits it, so a restart used to be the one thing that changed a session's name — and changed it to something no more meaningful than before. The relaunch supplies the name instead, taking it from the session's own title where it has one (*Add retry logic to address-vault download*) and falling back to the folder and the session id prefix (`address-vault-f2`) for a terminal that was opened and never used. A name you set yourself is left alone.

  The exit is Ctrl+C, not `/exit`, because of the input box: `/exit` typed into a box that already holds something you half-wrote appends to it and sends the lot as a prompt, while the first Ctrl+C throws the draft away unsent.

  **Restart stale** takes only the sessions where nothing can be lost: running an older build, idle for a while, and finished. Everything else is offered on its own card with the reason it was skipped — a turn in flight, a question waiting on you (that unsent draft exists in no file, so nothing outside the process can see it), a session running under the desktop app or the SDK where there is no terminal of ours to drive, or one stopped mid tool step. The count in the button is what it will actually restart, and what it skipped is reported rather than passed over in silence.
- **New terminals open on your second screen.** Every terminal Sky opens — a resume, a new session, a fork, the standby window — goes to the screen that is not the primary one (with two of those, the one already holding the most terminals), in the first free slot of a cascade down from its top-left corner. That takes Windows Terminal, which is the only terminal that can be told where to open; with one screen, Windows places the window as it always has. Sessions share one window rather than getting one each: the first opens a Windows Terminal window called `sky` there, and every later resume, new session, fork or revive is a tab in it, wherever you have dragged it since. Standby's hosts keep their own `sky-standby` window.
- **Standby (N)** → the walking-away button, and the window's copy of `SessionCli standby` (below). Remote Control is per process, so a project with nothing running is a project your phone cannot open and cannot start one in either; this leaves a `claude rc` host in every repo you have worked in this week, so the phone shows your projects instead of an empty list. The count is what it would open under the filters the list is showing. Clicking states the plan first — the projects, when each was last worked in, and the ones passed over with the reason — and the dialog is what `--yes` is on the command line: nothing it touches can lose work, but a host per project is worth being told about before they land. They land in *one* Windows Terminal window, a tab named for each repo — sixteen console windows is a desktop you cannot use afterwards, and one window is also the stop lever a host otherwise lacks: close a tab to end that host, close the window to end them all. Without Windows Terminal on the machine it falls back to the window per project it used to open. It shares its gate with **Restart stale**: one sweep at a time, since they share the one status line. It also runs itself at sign-in — see below.
  - **Standby stays up.** A host can die under you — a network drop, a sleep — and its tab stays up looking alive, because the PowerShell standby opened it in is still sitting at a prompt. So for as long as Sky runs, once a minute it checks whether a project from this week has lost its host, and if one has it puts it back without asking: typed into the tab the dead host left (the dead host's last words stay above the new one's), or a new tab when there is none. A dead tab nothing needs any more — a project with a live host again, or one that has fallen out of the week — gets `exit 0` and closes. A folder whose host keeps going down waits longer each time (two minutes, doubling to an hour; half an hour up wipes the slate), so a host that cannot connect does not get relaunched every minute. The keeper records folder trust only when Sky was started with `--standby` (the Run entry); otherwise a never-trusted project waits for the button. Nothing is touched on the first look — a host missing, or a tab dead, has to be so on two looks a minute apart — because `SessionCli restart --stale` leaves exactly that picture for a second or two between quitting a host and typing it back. A `--multi` instance does not keep anything. The button and `SessionCli standby` reuse and close dead tabs the same way. What the keeper did, and what it held off on and why, goes in `%APPDATA%\sky-session-claude\standby.log`.
- **Live updates** → a filesystem watcher refreshes cards automatically as sessions change (toggle off with the **Live** checkbox).
- **Filter** by search text, status, or project; hide completed sessions; scope to the current project or all projects; cap how many sessions load (defaults to **All**, so an old unfinished session can never hide just past a cut-off; drop to 50 → 500 if you want a shorter scan).
- **Mark a session done** (**D**) → ticks off sessions whose work actually landed, whatever the file ended on. The classifier reads the last turn, so an agent that finishes and then asks "want me to push?" leaves `waiting-you`, and hitting Esc once the change is in leaves `interrupted` — both still nag from the list. **D** settles them: the card keeps its real status and gains a green tick, and it drops out of the list with the completed ones until you untick **Hide completed**. A conversation you ended with `/clear` settles the same way on its own: `/clear` carries on in a new session, so nothing will come back to the old one.
- **Abandon a session** (**X**) → crosses out sessions you're *not* going back to. They stay honestly classified as unfinished — abandoning is your judgment, not the classifier's, so it never changes the status. Abandoned cards are hidden until you tick **Show abandoned**, which shows them struck through.
- **Take a mark back** (**Ctrl+Z**, redo with **Ctrl+Y**) → the marks are the one thing in the window the scanner cannot put back for you, and pressing the key again only helps while you still know which card it was. Ctrl+Z walks the last marks back one keystroke at a time, wherever the cards have got to since — which is usually out of sight, because the mark is what hid them. A keystroke over a selection is one step, and it comes back the way it went: press D over a selection where one was already done, one crossed out and one untouched, and the undo gives you those three again rather than clearing all three. The history is this sitting at the window and does not survive closing it, and it restores what *you* saw — a mark an agent made in between is overwritten, because that is what taking your own keystroke back means.

- Both marks are yours, not the scanner's; pressing the same key again clears one. They persist in `%APPDATA%\sky-session-claude\dispositions.json` (migrated from the older `abandoned.json`) and never touch `sessions.json`, which every scan regenerates. The file has more than one writer — the window on a keystroke, `SessionCli done` on an agent's behalf — so a mark is merged into whatever is on disk rather than dumped over it, and a mark made elsewhere lights up on the card within a few seconds without a refresh.
- **Live in the notification area** <img src="docs/tray-count.png" width="30" align="top" alt=""> → Sky sits next to the clock, and the icon is the number rather than a cloud: how many sessions are still on the hook, in the pink of the cloud it replaced — the same count the window title spells out. One colour serves both taskbars, so unlike the window icon there is no day/night pair. Hover for the exact figure (which matters past 99, where the glyph gives up and says `99+`), left-click to bring the window up or tuck it away again, right-click for **Open Sky** and **Exit**.

  Closing the window now hides it there rather than quitting: the scan, the file watcher and the three-second poll all carry on behind it, so the number by the clock stays true and coming back costs nothing. **Exit** on that menu is the way out — or `SkySessionClaude.exe --quit` from a script, which signals the instance that is up and is how `publish.ps1` frees the exe before overwriting it.

  Windows files a new tray icon into the `^` overflow the first time it sees one. Drag it out onto the taskbar once (or *Settings → Personalisation → Taskbar → Other system tray icons*) and it stays out.

  **Sky starts with Windows**, into the tray, **and puts this week's projects on standby**. `publish.ps1` registers it the same way it registers the `skysession://` handler, so the count is by the clock from the moment you sign in — no window in front of whatever else opens at login, because a `--tray` start builds the window and never shows it. It is a normal startup app: *Settings → Apps → Startup* and Task Manager's **Startup** tab both list it, and turning it off there sticks, since Windows records that answer separately from the command and a later publish only rewrites the command. `startup-remove.ps1` takes it out altogether.

  The entry also carries `--standby`: once the first scan is in, Sky runs the **Standby** sweep unasked — the same plan the button states, opened without the dialog, because at sign-in nobody is there to answer it. The phone therefore shows your recent projects from the moment the machine is up, and the `sky-standby` Windows Terminal window appearing a short while after the desktop is that happening (it waits fifteen seconds first, for Wi-Fi). Putting the flag on the entry is what the dialog's **Open** is for a click, given in advance: nothing it opens can lose work, and a folder Claude Code has never been trusted with gets the trust recorded on the way past, as the dialog would have said before you clicked. It is a flag of its own, not a consequence of `--tray`, so the plain relaunch `publish.ps1` does after an install never grants trust unasked (the keeper above still puts back any host that is missing within a minute or so, as it does on any start); `SkySessionClaude.exe --standby` from anywhere does the same sweep with the window showing. To keep the tray start but not the sweep, edit the Run entry (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value *Sky Session Claude*) back to `--tray` alone — a later publish will put it back.

- **Dark mode** → follows the Windows apps theme, title bar included, and switches live when you flip the system setting — no restart, and no in-app toggle to keep in sync. The window and taskbar icon switch too: by night the cloud gets a moon and stars <img src="docs/icon-night.png" width="20" align="top" alt="">.

### Keyboard shortcuts

- **R** — refresh
- **Ctrl+R** — restart the selected session(s) in place
- **A** — hide/show completed sessions
- **D** — mark the selected session(s) done (again to clear)
- **X** — abandon the selected session(s) (again to restore)
- **F** — fork the selected session (at the tip, or from before any earlier prompt)

## Install

1. Download **`SkySessionClaude.exe`** from the [latest release](https://github.com/skfd/sky-session-claude/releases/latest).
2. Run it. That's it — it's a single self-contained file, no .NET runtime or installer required.

Windows SmartScreen may warn about an unrecognized app the first time (the binary is unsigned). Click **More info → Run anyway**.

## Build from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
# Run in-place
dotnet run --project src/SessionApp

# Produce the release single-file exe in dist/ AND refresh the stable install
# under %LOCALAPPDATA%\Programs\SkySessionClaude (what the Start-menu shortcut runs)
./publish.ps1

# Just build dist/, leave the installed app alone
./publish.ps1 -SkipInstall
```

## Headless mode

Everything the window does, **`SessionCli.exe`** does from a command line — no window, no UI, output as JSON. It shares `SessionCore` with the app, so the two agree on how a session's status is classified, when a restart is safe, and where your marks live; there is no second implementation of any of it to drift.

That covers two rather different callers. Some tools (like the morning brief) run in a sandbox that can't read `~/.claude/projects` directly, and just want the list: a scheduled task on the host runs `SessionCli.exe --json <path>` to refresh a file the sandbox can then read — see `schedule-add.ps1` — and `inbox` carries what the brief decided back the other way. And an agent sitting in one session can look at all the others, and act on them.

```powershell
# Reading
SessionCli                          # every session as JSON (same as `list`)
SessionCli list --unfinished        # only what is still on the hook — the useful default
SessionCli list --status waiting-you --project foo --search migration
SessionCli list --live              # open in a terminal right now
SessionCli list --stale             # live, but behind the installed build (hosts too)
SessionCli list --hosts             # every Remote Control host, behind or not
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

`trust` answers Claude Code's "do you trust the files in this folder?" — the dialog a session stops on before it will start in a folder Claude Code has not seen. It is the only verb that types an answer into a conversation rather than at the shell around it, so it is the narrowest one here: it presses Enter, on that one dialog, and only when it can see the dialog with "Yes, I trust this folder" selected. That check is the point rather than politeness — the second option is "No, exit", so the same keystroke on a screen where the selection has moved closes the session instead of trusting the folder. Anything it will not answer comes back with the screen and nothing typed. `new --in <path> --trust` makes sure a session it starts never reaches that dialog: before the terminal opens it records the trust in `~/.claude.json`, the same text edit and backup standby makes, so a launch into a fresh repo comes up ready to work. Only if that write fails does it fall back to watching the new terminal for up to 30s and answering the dialog the way `trust` does.

`new --prompt` is how a session hands work to another one rather than asking you to open a terminal and retype the brief: the new session starts already working on it (`--prompt-file` reads the brief from a file). A prompt is text somebody wrote, and on its way to `claude.exe` it crosses `cmd`, sometimes Windows Terminal, then Windows PowerShell — each with characters it acts on: `%PATH%` expands, a quote ends the command early, a `;` splits the tab in two, a curly apostrophe closes the string. So a command carrying any of them travels as `-EncodedCommand`, and the prompt is quoted the way PowerShell 5.1 hands a native program its arguments; quotes, ampersands, semicolons, backslashes, newlines and both apostrophes arrive byte for byte. About 2,500 characters fit on a command line once encoded — past that, put the brief in a file in the repo and point the prompt at it. `--window <name>` opens it as a tab of that Windows Terminal window instead of a window of its own, so a batch lands together. Either way `new` then waits for the session to register and reports its id and pid, found by the process that was not there before rather than by name: a session can register under its folder-derived name and take the chosen one a moment later.

`new` is the one verb that names no session, because the id it would name does not exist until the CLI writes its first record. It opens a terminal in a folder at a fresh `claude` prompt — `--in` defaults to the folder you are in, `--name` to whatever the CLI derives — and the session joins `list` under its own id once you have typed something into it.

`standby` is the verb for walking away from the desk. Remote Control is per process, so a project with nothing running is a project your phone cannot open — and there is no way to start one *from* the phone either. That asymmetry is the whole reason this verb exists: everything else here can wait until you are back, and this one has to happen before you leave. It reads recency off the transcripts and leaves a Remote Control host running in each project you have worked in lately, so the phone shows a list of your repos instead of an empty one.

**A host, not a session** — the difference matters and the two wear nearly the same words. `claude --remote-control` is one interactive session in a terminal that happens to be bridged; `claude rc` is a server for a folder, which spawns a session there each time the phone asks for one. A host also registers an *environment* on the server, and every conversation it serves is pinned to that environment for good — so standby lets the host keep it: the host writes it into `bridge-pointer.json` beside the project's transcripts, and the next host in that folder (after a restart or a reboot) registers on it again, which is what keeps yesterday's conversations from showing a crossed-out laptop. The price is the host's pre-created session, which comes back as an empty row only when that pointer has gone stale. Standby starts the second kind, because the phone is where second thoughts happen: a session per project caps you at one conversation per repo, and starting another is precisely the thing a phone cannot do for itself. The costs are real and worth knowing — a host has no terminal you can walk up to and type in, and the conversations it spawns are `sdk-cli`, the kind `close` refuses to sweep. Reaching one *particular* existing conversation is still `resume <id>`, and a plain bridged session in one folder is still `new --in <path>`.

Every session a host spawns is named after its project — `sky-session-claude-wondrous-seal` — because standby passes the repo as `--remote-control-session-name-prefix`. Left to itself the prefix is the machine's hostname and every row on the phone reads `cc-pc-sorted-stallman`, which tells you nothing about which repo you are about to type into. That flag is the whole difference between a usable phone list and an unusable one.

Every host also runs with `--chrome`, and so does every session Sky opens, because Claude drives the browser here all the time. The "Enabled by default" setting in `/chrome` does not cover it: a host's conversations run under `--print`, and without the flag they start with no Chrome tools at all. `rc` hands the flag down to each conversation it spawns, so it goes on the host.

Like the other sweeps it prints its plan and does nothing until `--yes` — not because anything is at risk (everything it touches is something it just made) but because the plan is also the count of hosts about to start. They open as tabs in a single Windows Terminal window called `sky-standby`, one `wt` invocation for the whole run: sixteen invocations would each find no window by that name, each make one, and leave you with four. Tomorrow's standby joins the same window if it is still up, and closing a tab is how you stop one host — the one gesture the `rc` skill otherwise has to say does not exist. `--since` sets how far back "lately" reaches, written the way you say it (`7d`, `12h`, `90m`; a week by default), and `--recent <n>` caps how many come up.

What it declines to open, it reports. A repo a host is already serving is passed over rather than doubled up, and finding those is the subtle half: **a host publishes no session of its own** — only the conversations it spawns do, and those come and go, so a served folder with nothing open looks exactly like an empty one in the session registry. Nor does a file settle it: `bridge-pointer.json` outlives the host that wrote it, so a folder with one can be empty, and hosts from before pre-creation was back on never wrote one. What proves a host is the host itself — a running `claude rc` process whose working directory is the folder, read out of the process the way its command line already was. On this machine three of the twenty-two hosts up had no pointer under them; all twenty-two had a working directory.

A live host is the *only* thing that counts, and the registry gets no say in either direction. It used to: any session with Remote Control connected passed its folder over, which sounds right and is not, because reaching a folder is not what standby is for. A repo held by a bridged `claude --remote-control` terminal shows exactly one conversation on the phone and no way to open a second — the state this verb exists to get you out of, read as a reason not to. Now a host opens beside it, and since the terminal is not in the way, the plan does not mention it either.

A repo that has since been deleted is reported rather than `cd`-ed into, because a shell that cannot reach a folder stays where it started. And two kinds of folder are not projects at all: the worktrees an agent makes under a repo's `.claude`, which are the newest folders on disk at exactly the moment they stop being folders, and anything without a `.git` — a home folder, the folder every repo sits under, wherever a terminal happened to be open when a question came up. Those look exactly like projects in a transcript, with the same recency and often more sessions than the real ones, and they cost a row each on a screen that is nothing but rows. All of it is reported with the reason rather than dropped quietly, and none of the rules apply to `--in <path>`, where you are pointing and pointing beats any rule about it.

One thing standby does not do is clean up after itself. `claude rc` will not ask about trust — it says to run `claude` in the folder once and stops — so a folder Claude Code has never seen gets no host, which the plan says out loud rather than pretending otherwise. And at the other end of the day, `close --finished` cannot take a host away: hosts are invisible to it and their conversations are deliberately protected. Ending the hosts is still a thing you do by hand.

`SessionCli help` prints the lot, including the `list` filters (`--disposition`, `--limit`, `--top`, `--newest-per-project`, `--context-window`, `--json <path>`).

A session id can be shortened to any unique prefix, like a short commit sha — resolved by a directory walk, so acting on one named session never pays for a scan of all of them. Every verb answers with the same `{ Ok, Action, Message, Items }` envelope and sets an exit code to match, and every acting verb takes `--dry-run`.

Two things these verbs will not do without being told twice, because they drive real terminals:

- **`restart --stale` and `close --finished` state their plan and stop.** They only act on `--yes`. Each sweep takes only the sessions where nothing can be lost — provably idle, and either stale or over — and reports each one it left with the reason, exactly as the button does.
- **Nothing touches the session the command is running inside** without `--force`. An agent restarting its own session kills itself mid-sentence — and for a host that reaches one level further, since quitting a host takes down the conversation the command is running in with it.

`restart --stale` sweeps the `claude rc` hosts too, which is the only way they ever get updated: a host is started once and left for days, and it publishes no registry entry, so there is no version on it to compare — the signal is that an update has renamed its binary out from under it. A host has nothing of its own to lose, so what decides it is every conversation it spawned. Busy, or publishing no state at all, and the host is left alone; waiting on you or only just idle, and it is offered but never swept; serving nothing — which most hosts are, most of the time — and it is the safest thing in the sweep. It comes back on the command line it was already running, so a bare `claude rc` you started by hand does not return wearing standby's flags. The one thing a standby host gains on the way back is `--chrome`, which is how hosts opened before it was passed get it; one that says `--no-chrome` keeps saying so.

`list --stale` answers the same question without doing anything about it, and it counts the hosts in — they are the harnesses least able to say they have fallen behind. They come back in their own `Hosts` array rather than as rows among the sessions, because a host has no status, no context and no session id, and filling those in with blanks is the conflation the whole vocabulary exists to avoid. Each one carries how long it has been up, how many conversations it is answering for, the verdict the sweep would reach and why, and the line that puts it back. `--hosts` asks for them on their own, current ones included, and the two compose the way the words do — `--hosts` says to include them, `--stale` goes on narrowing, so both together is the ones behind. Without either flag there is no `Hosts` array at all: every other listing is about sessions, and the twice-daily dump the morning brief reads keeps meaning exactly what it did.

`restart --host <project>` is the same thing for one host you point at, named by its folder or its project — a host has no session id to give. Pointing is you deciding, so it acts on the spot rather than printing a plan, does not care whether that host is behind, and proceeds on anything the policy merely wanted to ask about. It still refuses what it cannot do safely, and it still will not quit the host serving the session it is running in without `--force`.

Ctx% switches to a 1M budget for sessions detected on the extended context window: either a turn exceeded 200k tokens, or the session ran on the model configured with the `[1m]` suffix in `~/.claude/settings.json` (transcripts don't record the window themselves).

The pre-verb command line still works exactly as it did — `SessionCli --json <path> --top 50` emits the same fields in the same order, with the new ones (`Disposition`, `Settled`, `Live`) appended where no reader of named fields will notice.

### The brief's inbox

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

### From an agent

`~/.claude/skills/sky-session/` teaches an agent the surface above, and — more usefully — the distinction the tool is built on that a transcript alone won't teach: **Status** is what the classifier read from the file, **Disposition** is what you decided, **Declared** is what the session itself said happens next, and **Settled** is the three combined — complete, Done, cleared away, or a standing `needs-read`/`exhausted` declaration. Filtering on Settled is what answers "what am I still on the hook for?" without the noise of sessions that ended on a question you've long since acted on, or that declared themselves over as their last act and have read `cut-off` ever since.

### Spawn gate

`SessionCli spawn-gate` is a `PreToolUse` hook for `Agent|Workflow`. It reads the account's 5-hour and weekly usage from the status line's `~/.claude/widget-data.json`. From 85% it lets a spawn through with a warning; from 95% it refuses, and tells the agent to work inline or stop. That way a fan-out doesn't launch into the limit and have its agents die mid-task, paid for and lost. `--warn N` and `--deny N` move the two lines. Any failure lets the spawn through.

```json
"PreToolUse": [{ "matcher": "Agent|Workflow", "hooks": [{ "type": "command",
  "command": "\"C:/Users/kk/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" spawn-gate", "timeout": 10 }] }]
```

## Links

`publish.ps1` registers **`skysession://`**, so a link can reference a session or start one.
Three verbs, and no more — the ones a bad link would want (`fork`, `restart`, `trust`,
`close`) are refused by name rather than merely unimplemented.

```
skysession://resume/<id>      reopen it in a terminal, or raise the one already showing it
skysession://done/<id>        tick it off; the running window comes forward showing the tick
skysession://new?in=<folder>  start one in a folder, after a confirmation
```

`SessionCli link <id>` writes them — add `--done` for the second, or `link --new <path>` for
the third. It checks what a click will check, so a folder no link may open is refused while
you are writing the link rather than weeks later by whoever clicked it.

**`new` names its folder relative to a root, never absolutely** — `?in=address-vault`, not
`?in=C:\Users\kk\Code\address-vault`. `link --new` takes the real folder you are looking at
and does that translation for you. A link that cannot say where the filesystem starts cannot
name another drive, a UNC share or the device namespace, so that whole class of walk-past is
gone by construction rather than by a list of prefixes someone remembered to forbid — and
`..` is refused outright on top of it. A name that exists under two roots is refused as
ambiguous rather than resolved to the first, the same way a session id prefix is.

The point of a link rather than a command is that it survives being written down. A morning
brief listing what is still on the hook can put one beside each item; a `TODO.md` or a code
comment can point at the conversation that was halfway through the migration. What it will
not survive is a sanitizer: chat UIs and GitHub markdown allowlist `http`/`https`/`mailto`
and render a custom scheme as dead text, and a phone has no Windows handler at all. A local
HTML page opened in a browser is the surface this is for — Chrome asks once per origin and
then remembers.

Where `new` may open a session is configuration, in
`%APPDATA%\sky-session-claude\settings.json` beside the marks and the names:

```json
{ "linkRoots": ["~/Code"] }
```

That defaults to `~/Code` when the file is absent, and an empty list turns `new` off. A file
that is there and unreadable allows nothing rather than falling back — the default is wider
than whatever you had narrowed it to.

`docs/URI.md` is the design, including the eight rules that keep a registered URL handler
from being an exec surface. `protocol-remove.ps1` takes the registration back out.

## Project layout

The split between the core and the app is "does this need a desktop?", not "is this the model?". Scanning, classifying, forking, deciding whether a restart is safe, typing into someone's terminal, and remembering your marks all work with no window in sight, so they live in the core and both front ends share them. What genuinely needs a desktop — raising a window, picking the right Windows Terminal tab — is the only thing left in the app.

- **`src/SessionCore`** — session scanning, session-file parsing, status detection, live-refresh cache/watcher; the live-session registry and process tree, the console-input writer that restarts a session in place, the fork writer, the restart policy, and the disposition store. `SessionUri` parses `skysession://` links and is the whole security boundary of that feature; `LinkRoots` says which folders one may open a session in; `ClaudeLaunch`, `LaunchLine` and `SessionResume` are the one copy each of how a session is launched, how a folder line is written, and what reopening one means.
- **`src/SessionApp`** — the WPF card list and view model; `SessionWindows` raises the terminal showing a live session; `TrayIcon`/`CountIcon`/`TrayMenu` put the count in the notification area; `LinkHandler` answers a clicked `skysession://` link in a launch that shows no main window and exits; `Theme/` holds the light/dark palettes, the themed control chrome, and the system-theme watcher.
- **`src/SessionCli`** — the headless front end: the JSON scan the morning brief reads, the inbox that runs what it decided, the links it writes, and the verbs an agent drives.
- **`src/SessionCore.Tests`** — unit tests for the core and the CLI's argument parsing.
- **`schedule-add.ps1`** / **`schedule-remove.ps1`** — register/remove the two tasks the morning brief needs: the daily one that refreshes `sessions.json` for it to read, and the short-interval one that runs the `commands.json` it writes back.
- **`protocol-remove.ps1`** — take the `skysession://` handler back out; `publish.ps1` puts it in.
- **`startup-remove.ps1`** — stop Sky starting with Windows, and clear the on/off record Settings keeps beside the entry; `publish.ps1` puts it in.

## License

MIT
