<#
  rc.ps1 - find a project and put a claude rc Remote Control host up in it.

  Prints one JSON object per name, with a Status the caller acts on:
    already-served  a live host is serving that folder; nothing was started
    started         a host came up, and was verified alive
    not-found       nothing under the root matched
    ambiguous       several matched; Candidates lists them
    not-a-repo      matched a folder that is not a git repo
    failed          standby ran but no host appeared within the timeout

  Each result also carries TrustRecorded: true when Claude Code had never been
  trusted with that folder, which standby records for itself as it opens (it
  backs up ~/.claude.json first) — worth saying out loud.

  Read-only except for launching hosts and the trust standby records for a
  folder it is opening. -DryRun makes it read-only entirely.
#>
[CmdletBinding()]
param(
  [Parameter(Position = 0, ValueFromRemainingArguments = $true)]
  [string[]] $Names,

  # Where projects live. Unset, it is the linkRoots in
  # %APPDATA%\sky-session-claude\settings.json, the folders SessionCli itself
  # treats as project roots, or ~/Code when that file names none.
  [string[]] $Root,

  [switch] $DryRun,

  # Seconds to wait for a host process to appear in the folder.
  [int] $TimeoutSeconds = 45
)

$ErrorActionPreference = 'Stop'

$cli = Join-Path $env:LOCALAPPDATA 'Programs\SkySessionClaude\SessionCli.exe'
if (-not (Test-Path $cli)) {
  $onPath = Get-Command SessionCli -ErrorAction SilentlyContinue
  if (-not $onPath) {
    throw "SessionCli not found at $cli or on PATH - Sky Session Claude is not installed."
  }
  $cli = $onPath.Source
}

if (-not $Root) {
  $settings = Join-Path $env:APPDATA 'sky-session-claude\settings.json'
  if (Test-Path -LiteralPath $settings) {
    try {
      $linkRoots = (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).linkRoots
      $Root = @($linkRoots | Where-Object { $_ } | ForEach-Object { ($_ -replace '^~', $HOME) -replace '/', '\' })
    } catch { }
  }
  if (-not $Root) { $Root = @(Join-Path $HOME 'Code') }
}

function Resolve-Project([string] $query) {
  if (Test-Path -LiteralPath $query -PathType Container) {
    return @{ Folder = (Resolve-Path -LiteralPath $query).Path }
  }
  $existing = @($Root | Where-Object { Test-Path -LiteralPath $_ -PathType Container })
  if ($existing.Count -eq 0) {
    return @{ Error = "no project root exists ($($Root -join ', '))" }
  }
  $dirs = $existing | ForEach-Object { Get-ChildItem -LiteralPath $_ -Directory -ErrorAction SilentlyContinue }
  $exact = @($dirs | Where-Object { $_.Name -ieq $query })
  if ($exact.Count -eq 1) { return @{ Folder = $exact[0].FullName } }
  $part = @($dirs | Where-Object { $_.Name -like "*$query*" })
  if ($part.Count -eq 1) { return @{ Folder = $part[0].FullName } }
  if ($part.Count -gt 1) { return @{ Candidates = @($part | ForEach-Object { $_.Name }) } }
  return @{ NotFound = $true }
}

# The CLI's own view of the hosts: a running `claude rc` whose working directory
# is the folder. Nothing on disk says a host is up - it publishes no session, and
# a host with no session yet writes no bridge-pointer.json either - so the
# process is the only record, and the CLI is the one that knows how to read it.
# Returns the live pid, or $null.
function Get-LiveHostPid([string] $folder) {
  try {
    $j = & $cli list --hosts | ConvertFrom-Json
    $wanted = $folder.TrimEnd('\')
    $row = @($j.Hosts | Where-Object { $_.Folder.TrimEnd('\') -ieq $wanted }) | Select-Object -First 1
    if ($row) { return $row.Pid }
  } catch { }
  return $null
}

# The discriminating flag. Missing key means Claude Code never ran there, which
# gates the same way an explicit false does.
function Test-FolderTrusted([string] $folder) {
  $configPath = Join-Path $HOME '.claude.json'
  if (-not (Test-Path -LiteralPath $configPath)) { return $false }
  # -AsHashtable is required: the config holds keys differing only by case.
  $cfg = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json -AsHashtable
  $wanted = $folder -replace '\\', '/'
  foreach ($k in $cfg.projects.Keys) {
    if ($k -ieq $wanted) { return [bool] $cfg.projects[$k].hasTrustDialogAccepted }
  }
  return $false
}

# The name the user's phone will show for this folder, from the CLI's own view
# of hosts. A host publishes no session of its own, so `live` cannot answer this.
function Get-HostProject([string] $folder) {
  try {
    $j = & $cli list --hosts | ConvertFrom-Json
    $row = @($j.Hosts | Where-Object { $_.Folder -ieq $folder }) | Select-Object -First 1
    if ($row) { return $row.Project }
  } catch { }
  return $null
}

$results = New-Object System.Collections.Generic.List[object]

if (-not $Names -or $Names.Count -eq 0) {
  # No name given: report what standby would open, and change nothing. The
  # --yes is the user's to say, so this never passes it.
  $plan = & $cli standby | ConvertFrom-Json
  # Items carries the skipped folders too; only the ones it would run matter.
  $would = @($plan.Items | Where-Object { $_.Message -like 'would run:*' } | ForEach-Object { $_.Name })
  $results.Add([pscustomobject]@{ Query = '(none)'; Status = 'plan'; Message = $plan.Message; Would = $would })
  $results | ConvertTo-Json -Depth 6
  return
}

foreach ($name in $Names) {
  $r = [ordered]@{ Query = $name; Folder = $null; Status = $null; HostPid = $null; HostProject = $null; Message = $null; Candidates = $null }
  $res = Resolve-Project $name

  if ($res.Candidates) {
    $r.Status = 'ambiguous'
    $r.Candidates = $res.Candidates
    $r.Message = "$($res.Candidates.Count) folders match '$name' - name one exactly"
    $results.Add([pscustomobject]$r); continue
  }
  if ($res.NotFound -or $res.Error) {
    $r.Status = 'not-found'
    $r.Message = if ($res.Error) { $res.Error } else { "no folder under $($Root -join ', ') matches '$name'" }
    $results.Add([pscustomobject]$r); continue
  }

  $folder = $res.Folder
  $r.Folder = $folder

  if (-not (Test-Path -LiteralPath (Join-Path $folder '.git'))) {
    $r.Status = 'not-a-repo'
    $r.Message = "$folder is not a git repo; standby sweeps repos only"
    $results.Add([pscustomobject]$r); continue
  }

  $livePid = Get-LiveHostPid $folder
  if ($livePid) {
    $r.Status = 'already-served'
    $r.HostPid = $livePid
    $r.HostProject = Get-HostProject $folder
    $r.Message = "a host is already serving $folder (pid $livePid); nothing started"
    $results.Add([pscustomobject]$r); continue
  }

  # Standby records the folder trust itself:
  $r.TrustRecorded = -not (Test-FolderTrusted $folder)

  if ($DryRun) {
    $r.Status = 'would-start'
    $r.Message = "would run: SessionCli standby --in $folder --yes"
    $results.Add([pscustomobject]$r); continue
  }

  $launchedAt = Get-Date
  $out = & $cli standby --in $folder --yes
  $deadline = $launchedAt.AddSeconds($TimeoutSeconds)
  $found = $null
  while ((Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 1500
    $found = Get-LiveHostPid $folder
    if ($found) { break }
  }

  if ($found) {
    $r.Status = 'started'
    $r.HostPid = $found
    $r.HostProject = Get-HostProject $folder
    $r.Message = "host up in $folder (pid $found)" +
      $(if ($r.TrustRecorded) { " - the folder had never been trusted; standby recorded it, backing up ~/.claude.json first" } else { "" })
  } else {
    $r.Status = 'failed'
    $r.Message = "standby said: $(($out | ConvertFrom-Json).Message) - but no live host appeared within ${TimeoutSeconds}s. Check the terminal it opened."
  }
  $results.Add([pscustomobject]$r)
}

$results | ConvertTo-Json -Depth 6
