#requires -Version 5.1
# Use the real queue publisher and automatic archive, never a solver or a real model.
$ErrorActionPreference='Stop'
$ScriptDir=Split-Path -Parent $PSScriptRoot
$tokens=$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $ScriptDir 'cli.ps1'),[ref]$tokens,[ref]$errors)
if ($errors) { throw $errors[0] }
foreach ($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)) {
    . ([scriptblock]::Create($fn.Extent.Text))
}
. (Join-Path $ScriptDir 'driver/CpuPlacement.ps1')
. (Join-Path $ScriptDir 'driver/ModelArchive.ps1')
. (Join-Path $ScriptDir 'driver/ConsoleUi.ps1')
Import-CliRuntime
Initialize-WorkspaceTypes
function Start-BatchController { $script:published++ }
function Open-QueueGuard { [IO.MemoryStream]::new() }
function Get-TerminalWorkerFiles { 'fixture' }
function Assert-DriverFiles {}
function Get-RequestedHeapMB { 0 }
function Assert-Storage($test,$note) { if (!$test) {throw $note}; Write-Output "PASS $note" }
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$Root=Join-Path $base ('TEMP_pair_io_'+[guid]::NewGuid().ToString('N'))
$StoreDir=Join-Path $Root 'state'
$StateDir=[IO.Directory]::CreateDirectory($StoreDir).FullName
$QueueFile=Join-Path $StateDir 'queue.json'
$script:HandoffStates=@{}
$script:CliVersion='v3.2.1'
$JobsDir=Join-Path $Root 'out'
$Models=Join-Path $Root '自定模型目录'
$RecipeDir=Join-Path $ScriptDir 'recipes'
$ModuleDir=Join-Path $ScriptDir 'modules'
$comsolBatch=Join-Path $Root 'fake\bin\win64\comsolbatch.exe'
$session=New-TerminalSession
$Cores=0
$controllers=[Collections.ArrayList]::new()
$ui=[ComsolCli.Terminal]::new($script:CliVersion,[ComsolCli.CpuGroups]::Topology())
$states=@()
try {
    $fakeJava=Join-Path $Root 'fake\java\win64\jre\bin'
    [void][IO.Directory]::CreateDirectory($fakeJava)
    [IO.File]::WriteAllText((Join-Path $fakeJava 'java.exe'),'fixture')
    Write-TerminalJson (Join-Path $StateDir 'tui-settings.json') @{AutoArchive=$true}
    $catalog=Get-TerminalCatalog $Models
    Set-TerminalCatalog $ui $catalog
    $leaf='样本_100p0_101p0.mph'
    $id='模型_20261227_112233_0123abcd'
    foreach ($digit in '1','2') {
        $key=$digit*32
        $state=New-WorkspaceState
        $states+=$state
        $pair=Join-Path $session.Folder "workspaces\$key"
        $state.Root=$pair
        $state.Key=$key
        $state.ModelRoot=$Models
        $state.JobOutputRoot=Join-Path $JobsDir "远程作业\$key"
        $state.Session=@{Folder=$pair;PairId=$key;JobOutputRoot=$state.JobOutputRoot;Leases=@{};Dirs=[Collections.Generic.HashSet[string]]::new()}
        $store=[IO.Directory]::CreateDirectory((Join-Path $pair "models\$id")).FullName
        $upload=Join-Path $store $leaf
        [IO.File]::WriteAllText($upload,"input $digit")
        $q=[ComsolCli.WorkspaceRequest]@{Action=2;Group=-1;Mode=0;Model=$id;Recipes=@('01_波长域通用大表');Agent=($digit -eq '2')}
        Invoke-WorkspaceRequest $q $state $ui $controllers
        $queue=@(Get-Queue)
        $job=$queue[-1]
        $spec=Read-JobSpec $job.jobDir
        Assert-Storage ($spec.modelsdir -eq $Models -and $spec.model -eq $job.model -and
            $job.sourceEntry.Path -eq $job.model -and [IO.Path]::GetDirectoryName($job.model) -eq $Models -and
            $job.pairId -eq $key -and $job.pairModel -eq $upload -and
            [IO.File]::ReadAllText($job.model) -eq "input $digit" -and
            [IO.Path]::GetDirectoryName($job.resultDir) -eq $state.JobOutputRoot -and
            [IO.Path]::GetDirectoryName($spec.solvedfile) -eq (Join-Path $Models 'solved')) "paired job $digit uses the configured local layout"
        if ($digit -eq '1') {
            $job.status='failed'
            $failedPath=$job.model
        } else {
            [IO.File]::WriteAllText($spec.solvedfile,'synthetic solution')
            [IO.File]::WriteAllText((Join-Path $job.jobDir 'solved'),'')
            Invoke-AutoArchive $job $queue
            $job.status='done'
            [IO.File]::WriteAllText((Join-Path $job.resultDir 'result.csv'),'fixture')
            Assert-Storage (!$job.archiveError -and $job.archivedSource -and
                [IO.Path]::GetDirectoryName($job.archivedSource) -eq (Join-Path $Models 'archive') -and
                [IO.File]::ReadAllText($job.archivedSource) -eq 'input 2' -and
                [IO.File]::ReadAllText($failedPath) -eq 'input 1' -and
                [IO.File]::ReadAllText($upload) -eq 'input 2') 'auto-archive keeps the solved file, failed input and private upload separate'
        }
        Save-Queue $queue
    }
    Sync-TerminalArchive $ui $catalog
    Assert-Storage ($catalog.Source.Count -eq 1 -and $catalog.Solved.Count -eq 1 -and
        $catalog.Source[0].FullName -eq $failedPath -and $catalog.Solved[0].FullName -eq $job.solvedFile) 'compute-side model lists refresh after remote submissions'
    $rows=@(Get-WorkspaceRows $state)
    Assert-Storage ($published -eq 2 -and $rows.Count -eq 1 -and $rows[0].ArchiveStatus -eq 'archived' -and
        $rows[0].Dir -eq $q.Job -and @(Get-TerminalHistory $session).Count -eq 2) 'same-name peers have private results and local history includes both'
    $get=[ComsolCli.WorkspaceRequest]@{Action=3;Job=$q.Job}
    Invoke-WorkspaceRequest $get $state $ui $controllers
    Assert-Storage ($get.LocalFolder -eq $job.resultDir) 'existing download route finds the public compute-side result'
} finally {
    $ui.Dispose()
    foreach ($s in $states) { Close-WorkspaceState $s }
    $target=[IO.Path]::GetFullPath($Root)
    if ([IO.Path]::GetDirectoryName($target) -eq $base -and [IO.Path]::GetFileName($target) -match '^TEMP_pair_io_[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
