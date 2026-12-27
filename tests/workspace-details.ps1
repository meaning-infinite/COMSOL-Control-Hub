#requires -Version 5.1
# All jobs, paths and peer frames are synthetic. No queue files, solvers or sockets.
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/CpuPlacement.ps1')
. (Join-Path $repo 'driver/ConsoleUi.ps1')
Import-CliRuntime
function Assert-Detail($ok,$description) { if (!$ok) {throw $description}; "PASS $description" }
function Get-Queue { $script:fixture }
function Get-JobName($job) { [IO.Path]::GetFileName($job.jobDir) }
function Get-ProgressInfo($job) {
    @{Phase='solve';PhaseLabel='求解';PhaseNo=1;PhaseAll=2;StageName='PRIVATE_LOG';StageDetail='C:\PRIVATE_PATH'
      Pct=10;TotalElapsed=30;Eta=100;RoughEta=$true;SampledAt=[datetime]::UtcNow}
}
function New-FixtureJob($folder,$name) {
    @{jobDir=(Join-Path $folder $name);status='done';mode='solve';model='approved';recipe='01_波长域通用大表'}
}
function Assert-DetailView($ui,$client,$connection) {
    $ui.Key('P',0,$false,$false)
    $progress=$ui.Frame(140,30) -join ''
    Assert-Detail ($progress.Contains($expected)) 'selected job shows archive reason and recipe'
    $ui.Key('H',0,$false,$false)
    $request=$ui.Next(0)
    if ($request.Kind -ne 'History') {throw 'history command missing'}
    if ($ui.Remote) { Invoke-WorkspaceClient $connection $client $request $ui $null }
    else { $ui.SetHistory([ComsolCli.UiJob[]]@($localRow)) }
    $history=$ui.Frame(140,30) -join ''
    Assert-Detail ($history.Contains('历史记录') -and $history.Contains($expected)) 'history retains archive reason and recipe'
}
$base=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_detail_'+[guid]::NewGuid().ToString('N'))
$JobsDir=Join-Path $base 'output'
$server=New-WorkspaceState
$server.Key='a'*32
$server.Root=Join-Path $base ('workspaces\'+$server.Key)
$server.JobOutputRoot=Join-Path $JobsDir ('远程作业\'+$server.Key)
$legacy=Join-Path $server.Root 'output'
$new=$server.JobOutputRoot
$other=Join-Path $JobsDir ('远程作业\'+('b'*32))
$reason='缺少源文件记录，请从工作区选择模型'
$expected='未归档 '+$reason+'  01_波长域通用大表'
$job=New-FixtureJob $new 'current'
$job.pairId=$server.Key
$job.model='local-copy'
$job.pairModel='approved'
$job.archiveError=$reason
$legacyJob=New-FixtureJob $legacy 'legacy'
$legacyJob.mode='solve-only'
$legacyJob.archivedSource='C:\PRIVATE_ARCHIVE\sample.mph'
$legacyJob.solvedFile='C:\PRIVATE_PATH\secret.mph'
$failed=New-FixtureJob $legacy 'unsafe'
$failed.status='failed'
$failed.archiveError='C:\PRIVATE_ERROR'
$failed.solveError='PRIVATE_LOG'
$failed.recipe='C:\PRIVATE_RECIPE'
$live=New-FixtureJob $legacy 'running'
$live.status='running'
$live.cpuGroup=0
$localJob=New-FixtureJob $JobsDir 'window'
$localJob.recipe='PRIVATE_MIRROR'
$localJob.archiveError=$reason
$wrongId=New-FixtureJob $new 'wrong'
$wrongId.pairId='b'*32
$wrongModel=New-FixtureJob $new 'blocked'
$wrongModel.pairId=$server.Key
$wrongModel.pairModel='not-approved'
$badLocal=New-FixtureJob $JobsDir 'outside'
$badLocal.pairId=$server.Key
$badResult=New-FixtureJob $JobsDir 'mixed'
$badResult.resultDir=$other
$fixture=@($localJob,$badLocal,$badResult,$wrongId,$wrongModel,
    (New-FixtureJob $other 'other'),(New-FixtureJob $new 'no-id'),$legacyJob,$failed,$live,$job)
$dirs=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($candidate in $fixture) { [void]$dirs.Add($candidate.jobDir) }
$server.Monitor=@{Dirs=$dirs}
$limits=[pscustomobject]@{ShareWindow=$true}
$limits | Add-Member ScriptMethod VisibleJob { param($model,$result) $model -eq 'approved' }
$rows=@(Get-WorkspaceRows $server $limits)
Assert-Detail ($rows.Count -eq 5 -and $server.Map.Count -eq 4 -and $rows[0].Name -eq 'current' -and
    $rows[0].Detail -eq $expected -and $rows[0].ArchiveStatus -eq 'failed') 'new pair root requires exact owner and original model; legacy root still works'
$mirror=$rows | Where-Object MonitorOnly
Assert-Detail ($mirror.Name -eq 'window' -and !$mirror.Contains('Recipe') -and !$mirror.Contains('Detail') -and
    !$server.Map.ContainsKey($mirror.Dir)) 'only a local window job can be mirrored; no details or download handle'
$archived=$rows | Where-Object Name -eq 'legacy'
Assert-Detail ($archived.Detail -eq '已归档  仅求解') 'archive success carries no source or solved path'
$local=New-WorkspaceState
$local.LocalOutput=$JobsDir
$localRows=@(Get-WorkspaceRows $local)
Assert-Detail ($localRows.Count -eq 1 -and $localRows[0].Name -eq 'window') 'local Agent excludes paired and reserved paths'
$QueueFile=Join-Path $base 'fixture.queue'
$agent=@{WatchLocal=$true;LocalEnded=@{}}
$agent.LocalEnded[$localJob.jobDir]=$true
Send-LocalJobSignal $agent @{AgentMask=1}
Assert-Detail ($agent.LocalEnded.Count -eq 1 -and $agent.LocalEnded.ContainsKey($localJob.jobDir)) 'local completion signals use the same job boundaries'
$client=New-WorkspaceState
$frame=@{Protocol=28;Groups=@(@{Id=0;Count=8;Idle=4});Recipes=@();Models=@();Jobs=$rows;AgentMask=1;RemoteMask=1}
$json=ConvertTo-Json -InputObject $frame -Depth 5 -Compress
Assert-Detail (!$json.Contains('PRIVATE_') -and !$json.Contains('TEMP_detail_') -and !$json.Contains('secret.mph')) 'wire excludes logs, paths and private mirror metadata'
$client.Frame=ConvertFrom-Json -InputObject $json
$client.ReceivedAt=[Diagnostics.Stopwatch]::GetTimestamp()
$link=@{Paired=$true;Online=$true;Personal=$true;Workspace=$server.Key;HasAgent=$true;AgentMask=1}
$devices=@{fixture=@{Link=$link;State=$client}}
$call=[pscustomobject]@{tool='get_jobs';params=[pscustomobject]@{target='remote';device=$server.Key}}
$reply=Invoke-AgentCommand $call @{} $devices $null $null $null
Assert-Detail ($reply.jobs.Count -eq 4 -and $reply.jobs[0].detail -eq $expected -and $reply.jobs[0].archive_message -eq $reason -and
    $reply.jobs[0].archive_status -eq 'failed' -and $reply.jobs[0].recipe -eq $job.recipe) 'MCP exposes matching safe fields and excludes mirrored jobs'
$groups=[ComsolCli.CpuGroup[]]@([ComsolCli.CpuGroup]@{Id=0;Count=8;Idle=4})
$ui=[ComsolCli.Terminal]::new('test',$groups)
try {
    $ui.SetCatalog(@(),@(),@())
    $localRow=Get-TrackedJobRow $job @{}
    $ui.SetJobs([ComsolCli.UiJob[]]@($localRow))
    Assert-DetailView $ui $null $null
    $ui.SetDevice($true,$true,$true,'1 ms')
    $ui.SwitchDevice($true)
    Show-Workspace $client $null $ui
    Assert-DetailView $ui $client $link
    $target=$client.Frame.Jobs[0]
    $target.Detail='PRIVATE_LOG'
    $target.ArchiveMessage=$reason+[char]27
    $target.Recipe='X'*241
    Show-Workspace $client $null $ui
    $reply=Invoke-AgentCommand $call @{} $devices $null $null $null
    Assert-Detail ($client.Rows[0].Detail -eq '未归档 请在计算端查看原因' -and
        $reply.jobs[0].detail -eq $client.Rows[0].Detail -and !$reply.jobs[0].recipe) 'ignore forged details, control characters and oversized recipe labels'
    foreach ($field in 'Detail','ArchiveStatus','ArchiveMessage','Recipe','SolveOnly') { $target.PSObject.Properties.Remove($field) }
    Show-Workspace $client $null $ui
    Assert-Detail (!$client.Rows[0].Detail) 'legacy peer without detail fields remains readable'
} finally { $ui.Dispose() }
