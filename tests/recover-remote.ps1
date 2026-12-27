#requires -Version 5.1
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path -Parent $PSScriptRoot) 'driver\RecoverRemote.ps1')
$base=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$box=Join-Path $base ('TEMP_recover_'+[guid]::NewGuid().ToString('N'))
function Get-Queue { $script:jobs }
function Assert-Recovered($condition,$message) {
    if (!$condition) { throw $message }
    Write-Output "PASS $message"
}
function New-OldJob($id,$name,$state) {
    $pair=Join-Path $box "workspaces\$id"
    $raw=[IO.Directory]::CreateDirectory((Join-Path $pair "models\模型_20261227_120000_1234abcd")).FullName
    $saved=[IO.Directory]::CreateDirectory((Join-Path $pair "models\solved")).FullName
    $result=Join-Path $pair "output\$name"
    $log=[IO.Directory]::CreateDirectory((Join-Path $result 'log')).FullName
    $row=[pscustomobject]@{model="$raw\$name.mph";solvedFile="$saved\$name.mph";resultDir=$result;jobDir=$log;status=$state}
    [IO.File]::WriteAllText($row.model,"input $id")
    [IO.File]::WriteAllText($row.solvedFile,"solution $id")
    [IO.File]::WriteAllText("$result\data.csv","table $id")
    [IO.File]::WriteAllText("$log\solve.log","log $id")
    if ($state -eq 'done') { [IO.File]::WriteAllText("$log\solved",'') }
    $row
}
try {
    $a='a'*32; $b='b'*32
    $script:jobs=@((New-OldJob $a 'sample_100p0_101p0' done),(New-OldJob $b 'sample_100p0_101p0' failed),
        (New-OldJob $a 'busy_100p0_101p0' running),(New-OldJob $a 'unrelated' done))
    $params=@{Folder=$box;Models="$box\mine";Output="$box\out";Filter='100p0_101p0'}
    $before=ConvertTo-Json -InputObject $script:jobs
    Restore-RemoteFiles @params -Preview
    Assert-Recovered (!(Test-Path $params.Models) -and !(Test-Path $params.Output)) 'preview does not create destinations'
    [void][IO.Directory]::CreateDirectory($params.Models)
    [IO.File]::WriteAllText("$box\mine\sample_100p0_101p0.mph",'personal')
    Restore-RemoteFiles @params
    Restore-RemoteFiles @params
    Assert-Recovered ((Get-ChildItem $params.Models -File).Count -eq 3 -and
        [IO.File]::ReadAllText("$box\mine\sample_100p0_101p0.mph") -eq 'personal') 'names are unique, reruns skip identical copies and ignore active jobs'
    Assert-Recovered (@(Get-ChildItem "$box\mine\solved" -File).Count -eq 1 -and
        [IO.File]::ReadAllText("$box\mine\solved\sample_100p0_101p0.mph") -eq "solution $a") 'partial solutions without markers are excluded'
    $root="$box\out\远程作业"
    Assert-Recovered ([IO.File]::ReadAllText("$root\$a\旧作业\sample_100p0_101p0\data.csv") -eq "table $a" -and
        [IO.File]::ReadAllText("$root\$b\旧作业\sample_100p0_101p0\log\solve.log") -eq "log $b") 'results and failure logs stay separate'
    Assert-Recovered ((ConvertTo-Json -InputObject $script:jobs) -ceq $before -and
        [IO.File]::Exists($jobs[0].model) -and [IO.File]::Exists($jobs[0].solvedFile)) 'original queue and model files retained'
    $stale=New-OldJob $a 'stale' done
    [IO.File]::SetLastWriteTimeUtc($stale.solvedFile,[datetime]::UtcNow.AddMinutes(1))
    [IO.File]::WriteAllText($stale.model+'.lock','busy')
    $script:jobs=@($stale)
    $params.Filter='stale'
    $caught=$false
    try { Restore-RemoteFiles @params } catch { $caught=$true }
    Assert-Recovered ($caught -and !(Test-Path "$box\mine\stale.mph") -and !(Test-Path "$box\mine\solved\stale.mph") -and
        (Test-Path "$root\$a\旧作业\stale\data.csv")) 'stale solved files and in-use models are skipped without losing results'
    $bad=New-OldJob $a 'cross' done
    $bad.resultDir=$jobs[0].resultDir.Replace($a,$b)
    $bad.jobDir=Join-Path $bad.resultDir 'log'
    $script:jobs=@($bad)
    $params.Filter='cross'
    Restore-RemoteFiles @params
    Assert-Recovered (!(Test-Path "$box\mine\cross.mph")) 'cross-pair result path rejected'
} finally {
    $path=[IO.Path]::GetFullPath($box)
    if ([IO.Path]::GetDirectoryName($path) -eq $base -and [IO.Path]::GetFileName($path) -cmatch '^TEMP_recover_[a-f0-9]{32}$' -and [IO.Directory]::Exists($path)) {
        Remove-Item -LiteralPath $path -Force -Recurse
    }
}
