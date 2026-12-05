# The window

[← README](../README.md)

The session list: every Claude Code session on the machine as a card, filterable, with a double-click back into any of them. The README says where it fits; this is the whole of what it does.

![Sky Session Claude — the session list](screenshot.png)

It follows the Windows apps theme, so the same list in dark mode:

![Sky Session Claude — dark mode](screenshot-dark.png)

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

Status is read from the **last real turn** — the final meaningful record in the session file, after skipping attachment/snapshot noise. The vocabulary below is used throughout the code and docs; the full list lives in [`GLOSSARY.md`](GLOSSARY.md).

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

- **Standby (N)** → the walking-away button; see [STANDBY.md](STANDBY.md).
- **Live updates** → a filesystem watcher refreshes cards automatically as sessions change (toggle off with the **Live** checkbox).
- **Filter** by search text, status, or project; hide completed sessions; scope to the current project or all projects; cap how many sessions load (defaults to **All**, so an old unfinished session can never hide just past a cut-off; drop to 50 → 500 if you want a shorter scan).
- **Mark a session done** (**D**) → ticks off sessions whose work actually landed, whatever the file ended on. The classifier reads the last turn, so an agent that finishes and then asks "want me to push?" leaves `waiting-you`, and hitting Esc once the change is in leaves `interrupted` — both still nag from the list. **D** settles them: the card keeps its real status and gains a green tick, and it drops out of the list with the completed ones until you untick **Hide completed**. A conversation you ended with `/clear` settles the same way on its own: `/clear` carries on in a new session, so nothing will come back to the old one.
- **Abandon a session** (**X**) → crosses out sessions you're *not* going back to. They stay honestly classified as unfinished — abandoning is your judgment, not the classifier's, so it never changes the status. Abandoned cards are hidden until you tick **Show abandoned**, which shows them struck through.
- **Take a mark back** (**Ctrl+Z**, redo with **Ctrl+Y**) → the marks are the one thing in the window the scanner cannot put back for you, and pressing the key again only helps while you still know which card it was. Ctrl+Z walks the last marks back one keystroke at a time, wherever the cards have got to since — which is usually out of sight, because the mark is what hid them. A keystroke over a selection is one step, and it comes back the way it went: press D over a selection where one was already done, one crossed out and one untouched, and the undo gives you those three again rather than clearing all three. The history is this sitting at the window and does not survive closing it, and it restores what *you* saw — a mark an agent made in between is overwritten, because that is what taking your own keystroke back means.

- Both marks are yours, not the scanner's; pressing the same key again clears one. They persist in `%APPDATA%\sky-session-claude\dispositions.json` (migrated from the older `abandoned.json`) and never touch `sessions.json`, which every scan regenerates. The file has more than one writer — the window on a keystroke, `SessionCli done` on an agent's behalf — so a mark is merged into whatever is on disk rather than dumped over it, and a mark made elsewhere lights up on the card within a few seconds without a refresh.

## In the system tray

**Live in the notification area** <img src="tray-count.png" width="30" align="top" alt=""> → Sky sits next to the clock, and the icon is the number rather than a cloud: how many sessions are still on the hook, in the pink of the cloud it replaced — the same count the window title spells out. One colour serves both taskbars, so unlike the window icon there is no day/night pair. Hover for the exact figure (which matters past 99, where the glyph gives up and says `99+`), left-click to bring the window up or tuck it away again, right-click for **Open Sky** and **Exit**.

Closing the window now hides it there rather than quitting: the scan, the file watcher and the three-second poll all carry on behind it, so the number by the clock stays true and coming back costs nothing. **Exit** on that menu is the way out — or `SkySessionClaude.exe --quit` from a script, which signals the instance that is up and is how `publish.ps1` frees the exe before overwriting it.

Windows files a new tray icon into the `^` overflow the first time it sees one. Drag it out onto the taskbar once (or *Settings → Personalisation → Taskbar → Other system tray icons*) and it stays out.

**Sky starts with Windows**, into the tray, **and puts this week's projects on standby**. `publish.ps1` registers it the same way it registers the `skysession://` handler, so the count is by the clock from the moment you sign in — no window in front of whatever else opens at login, because a `--tray` start builds the window and never shows it. It is a normal startup app: *Settings → Apps → Startup* and Task Manager's **Startup** tab both list it, and turning it off there sticks, since Windows records that answer separately from the command and a later publish only rewrites the command. `startup-remove.ps1` takes it out altogether.

What the `--standby` on that entry does is in [STANDBY.md](STANDBY.md#starting-with-windows).

## Dark mode

**Dark mode** → follows the Windows apps theme, title bar included, and switches live when you flip the system setting — no restart, and no in-app toggle to keep in sync. The window and taskbar icon switch too: by night the cloud gets a moon and stars <img src="icon-night.png" width="20" align="top" alt="">.

## Keyboard shortcuts

- **R** — refresh
- **Ctrl+R** — restart the selected session(s) in place
- **A** — hide/show completed sessions
- **D** — mark the selected session(s) done (again to clear)
- **X** — abandon the selected session(s) (again to restore)
- **F** — fork the selected session (at the tip, or from before any earlier prompt)
