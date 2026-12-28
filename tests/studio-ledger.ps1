#requires -Version 5.1
# Isolated queue, fake jobs, no model access or controller startup.
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$tokens=$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'cli.ps1'),[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw $errors[0] }
foreach ($fn in $ast.FindAll({param($a) $a -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    . ([scriptblock]::Create($fn.Extent.Text))
}
function Write-Handoff($q) { if ($script:failHandoff) { throw 'fixture' } }
function Assert-Ledger($ok,$name) { if (!$ok) { throw $name }; "PASS $name" }
$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$box=Join-Path $temp ('TEMP_studio_ledger_'+[guid]::NewGuid().ToString('N'))
$QueueFile=Join-Path $box 'state\queue.json'
$log=Join-Path $box 'logs\submissions.jsonl'
$pair='a'*32
$batch='b'*32
$legacyPairId='d'*32
$legacy=@{jobDir=(Join-Path $box "state\tui-1234567812345678\workspaces\$legacyPairId\output\secret-model\log");created='2024-12-31';status='failed'}
$jobs=@(
    @{jobDir='private-log';cpuBatchId=$batch;cpuOrder=0;pairId=$pair;status='pending'}
    @{jobDir='other-log';cpuBatchId=$batch;cpuOrder=1;status='running'}
)
try {
    Save-Queue @($legacy,$jobs[0])
    Save-Queue $jobs
    $q=@(Get-Queue)
    Assert-Ledger ((Get-SubmissionTotal $q) -eq 3 -and (Get-SubmissionTotal $q $pair) -eq 1) 'merge queue and backup once'
    Assert-Ledger ([IO.File]::ReadAllText($log) -notmatch 'secret|private|other') 'no user paths'
    $jobs[0].status='done'
    Save-Queue $jobs
    Assert-Ledger ((Get-SubmissionTotal @(Get-Queue)) -eq 3 -and [IO.File]::ReadAllLines($log).Length -eq 3) 'status changes do not submit'
    foreach ($dir in 'models\archive','models\solved','output') {
        $folder=[IO.Directory]::CreateDirectory((Join-Path $box $dir))
        $folder.Delete()
    }
    Save-Queue @()
    [IO.File]::Delete($QueueFile+'.bak')
    $script:SubmissionLedger=$null
    Assert-Ledger ((Get-SubmissionTotal @(Get-Queue)) -eq 3) 'restart after cleanup with empty queue'
    [IO.File]::AppendAllText($log,[IO.File]::ReadAllLines($log)[0]+"`n"+'{"event":')
    $jobs[0].cpuBatchId='c'*32
    $script:failHandoff=$true
    try { Save-Queue @($jobs[0]) -Submitting; throw 'missing failure' } catch { if ($_.Exception.Message -ne 'fixture') {throw} }
    $script:SubmissionLedger=$null
    [IO.File]::Delete($QueueFile)
    [IO.File]::Delete($QueueFile+'.bak')
    Assert-Ledger ((Get-SubmissionTotal @(Get-Queue)) -eq 4 -and (Get-SubmissionTotal @() $pair) -eq 2) 'committed before handoff, directory reused, duplicate and damaged tail ignored'
    Assert-Ledger ((Get-SubmissionTotal @() ('f'*32)) -eq 0) 'other pairing has no history'
    Assert-Ledger ((Get-SubmissionTotal @() $legacyPairId) -eq 1) 'legacy workspace ownership retained'
    . (Join-Path $repo 'driver/TerminalState.ps1')
    . (Join-Path $repo 'driver/Workspace.ps1')
    $server=New-WorkspaceState
    $server.Key=$pair
    $server.Root=$box
    $null=Get-WorkspaceRows $server @{UnscopedJobs=$true}
    Assert-Ledger ($server.TotalSubmitted -eq 2) 'paired snapshot survives empty queue'
    $null=Get-WorkspaceRows $server @{UnscopedJobs=$false}
    Assert-Ledger ($server.TotalSubmitted -eq 0) 'restricted view does not expose history'
    Assert-Ledger ((Get-WorkspaceTotal (ConvertFrom-Json '{"TotalSubmitted":245}')) -eq 245 -and
        (Get-WorkspaceTotal @{}) -eq -1) 'wire total above display cap and old peer fallback'
} finally {
    if ([IO.Path]::GetFullPath($box).StartsWith($temp) -and [IO.Directory]::Exists($box)) {
        [IO.Directory]::Delete($box,$true)
    }
}
