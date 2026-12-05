# Setting your agents up for Sky

The window and standby work as soon as Sky runs. The rest of Sky depends on your agents
doing their part: the count on the taskbar is only accurate if sessions say when they're
done, and an agent can only drive `SessionCli` if it knows the verbs. Setting that up means
four pieces of Claude Code configuration. Sky doesn't write any of them for you. Add the
ones you want.

Everything below uses this path for the CLI. Change it if you put the exes somewhere else:

```
C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe
```

`publish.ps1` installs both exes there. If you downloaded them from a release, put
`SkySessionClaude.exe` and `SessionCli.exe` in that folder too, since the skills look
there first and then on PATH.

## 1. The skills

Copy the two folders under [`skills/`](../skills) into `~/.claude/skills/`:

- **`sky-session`** teaches an agent the whole `SessionCli` surface: listing what is
  unfinished, marking, forking, restarting, closing, and starting sessions in other repos.
- **`rc`** puts a Remote Control host up in a project by name ("rc my-api"), so your phone
  can open it.

To let agents run the CLI without a permission prompt each time, add this to
`permissions.allow` in `~/.claude/settings.json`:

```json
"PowerShell(& \"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" *)",
"Bash(\"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" *)"
```

## 2. Declarations, in your CLAUDE.md

The classifier reads where each transcript ends. An agent that finishes and then asks
"want me to push?" looks like it's waiting on you, and stays that way. The agent's
declaration fixes that. Paste this into `~/.claude/CLAUDE.md`:

```markdown
## What happens next here

- Every time you stop and hand the turn back to me, your last act is to say what I should
  do with this session:
  `"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe" state <s> --self --note "..."`
  - `runnable` — work is queued and needs nothing from me. Wake it and walk away.
  - `blocked` — held by me, and work follows once I answer. `--note` must name the blocker.
  - `needs-read` — over, but there is a report here worth my eyes.
  - `exhausted` — over, and there is nothing here.
  A declaration expires when I prompt again, so declare again before you stop again.

## Session names

- Rename this session once you know what it is about, and again if the subject genuinely
  changes: `SessionCli rename --self 'Subject — repo'`. Sentence case, under 60 characters,
  subject first so a phone row that cuts off the end still says what it is.
```

## 3. Hooks

These go under `hooks` in `~/.claude/settings.json`. Each hook lets the agent carry on if
it fails, so none of them can stop you working.

```json
"Stop": [{ "hooks": [{ "type": "command", "timeout": 15,
  "command": "\"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" stop-check" }] }],
"SessionStart": [{ "matcher": "clear", "hooks": [{ "type": "command", "timeout": 10,
  "command": "\"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" clear-start" }] }],
"PreToolUse": [{ "matcher": "Agent|Workflow", "hooks": [{ "type": "command", "timeout": 10,
  "command": "\"C:/Users/<you>/AppData/Local/Programs/SkySessionClaude/SessionCli.exe\" spawn-gate" }] }]
```

- **`stop-check`** asks the agent to declare its state if it is about to stop without one.
  Together with step 2, this is what keeps the count accurate.
- **`clear-start`** reminds the agent after `/clear` that it kept the old session's name.
- **`spawn-gate`** refuses new subagents once you are near the 5-hour or weekly usage
  limit. It reads `~/.claude/widget-data.json`, which Claude Code does not write itself.
  Your status line has to save its input there. If your status line is a script, add this
  first line:

  ```bash
  input=$(cat); echo "$input" > "$HOME/.claude/widget-data.json"
  ```

  Without that file the gate lets every spawn through.

## 4. Sky's own settings

`%APPDATA%\sky-session-claude\settings.json` is optional and edited by hand:

```json
{
  "linkRoots": ["~/Code", "D:\\Work"],
  "chrome": false
}
```

- **`linkRoots`** lists the folders your projects live in. `skysession://new` links may only
  open sessions under these folders, and `project` and `rc` look up names in them. Unset,
  the default is `~/Code`.
- **`chrome`**: set it to `false` if you don't use the Claude in Chrome extension. Sessions
  and hosts Sky launches then leave out `--chrome`. Unset, the default is `true`.

## Optional: the morning brief

`schedule-add.ps1` registers two scheduled tasks for a brief that runs somewhere that can't
read `~/.claude` itself, such as a sandboxed agent with one folder mounted. One task writes
`sessions.json`, `sessions-unfinished.json` and `projects.json` next to the script for the
brief to read. The other runs any `commands.json` the brief writes back. If you have no
such brief, skip it. The default task names are `kk-sessions-dump` and `kk-sessions-inbox`,
so pass `-TaskName` and `-InboxTaskName` to use your own. The queue format is in
[CLI.md](CLI.md).
