# Links: `skysession://`

[← README](../README.md)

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

[URI.md](URI.md) is the design, including the eight rules that keep a registered URL handler
from being an exec surface. `protocol-remove.ps1` takes the registration back out.
