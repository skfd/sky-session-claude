# sky-session reference

Read before writing an `inbox` queue file or a `link`. Moved word for word from SKILL.md.

## inbox

`inbox` is how the morning brief acts on this machine. The brief runs in a sandbox and can
only reach a mounted folder, so it writes a `commands.json` there — `{"issuedAt": ..., "commands":
[{"action": "resume", "id": "abc1234"}, ...]}` — and a scheduled task runs it here. Actions are
`resume`, `restart`, `done`, `undone`, `abandon`, `restore`, `new`; `fork` and `trust` are
refused, nothing carries `--force` or `--trust`, `new` only starts in a folder that already
has sessions in it, and a queue older than `--max-age` (default 120 min) is refused whole.
You will rarely call this — it is the task's job — but this is the format to write when the
user asks for something queued, and `--dry-run` reports what a file would do without the file
being consumed.

## link

**`link` writes an offer instead of asking a question.** A session that spots work belonging
somewhere else can either ask "shall I open a session there?" — and sit `waiting-you`
forever — or just do it, which nobody asked for. A printed `skysession://new?in=...` is the
third option: it outlives this session, so this one can finish. Same for handing back
`link <id>` beside a summary, or `link <id> --done` so the user can close a thread without
opening it.

It only pays where the link survives being written down and a Windows handler exists to
receive it: a local HTML page, a note, a `TODO.md`, terminal output. Chat UIs and GitHub
markdown strip custom schemes to plain text, and a phone has no handler at all — so never
offer one as the only way to do something. `link` refuses a folder no link may open (they
are configured in `%APPDATA%\sky-session-claude\settings.json`, defaulting to `~/Code`)
rather than writing a link that fails at the click.

`new` names its folder **relative** to one of those roots — `?in=my-api`, never an
absolute path, and `..` is refused. Hand `link --new` the real folder you have and it writes
the relative form; do not compose one of these links by hand from a path.
