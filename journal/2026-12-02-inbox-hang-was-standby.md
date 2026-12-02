# 2026-12-02 — the 14,060 s kk-sessions-inbox run was Modern Standby, not a hang

task-beholder flagged run `20261126T185901526-66544`: started 18:59:01, ended 22:53:14,
exit 0, 0.73 CPU-s. Brief: find what `inbox --run` waited on and bound it.

## Timeline (beholder samples, laid against System log Kernel-Power events)

| time | event | run |
|---|---|---|
| 18:24:15 | machine enters Modern Standby | |
| 18:58:59 | brief wake, then back into standby (session 106→107→108) | |
| 18:59:01 | task fires during that blip | t=0 |
| 18:59:04 | standby takes hold, connectivity off | last sample t=2.4, 14.8 MB |
| 22:36:14 | exits standby | samples resume t=13032.9 |
| 22:36:21 | enters sleep | last sample t=13042.9 |
| 22:52:01 | resumes | samples resume t=13986 |
| 22:52:08 | three heavy StartWhenAvailable catch-ups start (Guelph layers, ontario-flags, 19–54 CPU-s each) | WS climbs 23 → 56 MB in steps (page-in) |
| 22:53:14 | exits 0 on its own | t=14060 |

Awake time for the run: ~3 s + ~10 s + ~73 s ≈ 85 s, the last stretch on a machine paging back
in and running three heavy jobs. No other task started between 18:59 and 22:52, as expected
for a sleeping machine.

## Code path

Nothing was queued: `commands.last.json` and `commands-result.json` are still the 2026-10-11
run, so the run took the `!File.Exists(input)` early return in `Commands.Inbox`. `Cli.Run`
does nothing before dispatch but set the output encoding. The waits reachable from a queued
command (register 30 s, trust prompt, closer, reviver) all have deadlines; the three
`Console.In.ReadToEnd()` calls belong to hook verbs (`stop-check`, `clear-start`,
`spawn-gate`) and are not reachable from inbox.

No code change: a timeout inside a frozen process cannot fire either.

## Task Scheduler

- ExecutionTimeLimit was already PT10M (backups `~/Code/.task-backups/kk-sessions-inbox.2026-11-20.xml`
  and `...2026-11-23-before-headless.xml`).
- It did not stop the run because the run finished by itself after ~85 s awake. How the limit
  treats sleep time can't be read from history: the TaskScheduler/Operational log is disabled.
- The ~48 "missed" ticks fell while the machine slept; they were not blocked by this instance.

## For task-beholder

`wall_s` counts standby and sleep. A gap between samples far larger than the sampling interval
(here 2.4 → 13032.9 s) marks a suspended machine; report awake time or flag such runs.
