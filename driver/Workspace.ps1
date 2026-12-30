#requires -Version 5.1
. (Join-Path $PSScriptRoot 'RecipeAssets.ps1')
# Only the TUI controller touches the local queue. Network requests contain IDs, never command lines.
function Initialize-WorkspaceTypes {
    if (!('ComsolCli.TerminalLink' -as [type])) {
        $src = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'TerminalLink.cs')) + [Environment]::NewLine +
               [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PairedWorkspace.cs')) + [Environment]::NewLine +
               [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'LinkAccess.cs')) + [Environment]::NewLine +
               [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'LinkRoutes.cs')) + [Environment]::NewLine +
               [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'SoftwareLog.cs'))
        Add-Type -TypeDefinition $src -ReferencedAssemblies System.dll,System.Core.dll,System.Security.dll,System.Windows.Forms.dll,System.Web.Extensions.dll -ErrorAction Stop
    }
}
function New-WorkspaceLink([string]$folder,[string]$file,[bool]$resume) {
    Initialize-WorkspaceTypes
    $connection=[ComsolCli.TerminalLink]::new($folder,$file,$resume)
    $connection.LocalVersion=[string]$script:CliVersion
    $connection.McpEntry=Join-Path $PSScriptRoot 'AgentMcp.ps1'
    if ($JobsDir) { $connection.ConfigurePaths($JobsDir) }
    $connection
}

function New-WorkspaceState {
    @{ Key=''; Root=''; Session=$null; Next=[datetime]::MinValue; Map=@{}; Frame=$null; ReceivedAt=0L; Revision='';
       Models=@(); Recipes=@(); Rows=@(); Stay=$false; Awaiting=@{}; Results=@{}; Receiving=$false; AgentFiles=@{} }
}

function Close-WorkspaceState($state) {
    if ($state.Session) { foreach ($lease in $state.Session.Leases.Values) { $lease.Dispose() } }
}

function Get-WorkspaceFolders([string]$base) {
    if (![IO.Directory]::Exists($base)) { return }
    if (![ComsolCli.TerminalLink]::Inside([IO.Path]::GetDirectoryName($base),$base)) {throw 'unsafe model root'}
    foreach ($dir in [IO.Directory]::EnumerateDirectories($base,'模型_*')) {
        if ([IO.Path]::GetFileName($dir) -notmatch '^模型_\d{8}_\d{6}_[0-9a-f]{8}$' -or
            ([IO.File]::GetAttributes($dir) -band [IO.FileAttributes]::ReparsePoint)) { continue }
        $members=[IO.Directory]::GetFiles($dir,'*.mph')
        if ($members.Length -ne 1 -or ([IO.File]::GetAttributes($members[0]) -band [IO.FileAttributes]::ReparsePoint)) { continue }
        [pscustomobject]@{Id=[IO.Path]::GetFileName($dir); Name=[IO.Path]::GetFileName($members[0]); Dir=$dir}
    }
}

function Get-WorkspaceJobId([string]$path) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($path))).Replace('-','') }
    finally { $sha.Dispose() }
}
# UiJob.Detail may contain arbitrary solver logs or exception text. Build the
# public detail from bounded fields, on both sides of the connection.
function Get-WorkspaceDetail($recipe,$archive,$reason,$solveOnly) {
    if ($recipe -isnot [string] -or $recipe.Length -gt 240 -or
        $recipe -match '[\\/:*?"<>|\p{Cc}\p{Cf}\p{Zl}\p{Zp}]') { $recipe='' }
    $only=$solveOnly -is [bool] -and $solveOnly
    if ($only) {$recipe=''}
    $note=$message=$status=''
    if ($archive -is [string] -and $archive -ceq 'archived') {
        $status='archived'
        $note='已归档'
    } elseif ($archive -is [string] -and $archive -ceq 'failed') {
        $status='failed'
        # Only fixed, path-free messages from Move-ModelEntry are public.
        $message='请在计算端查看原因'
        if ($reason -is [string] -and $reason.Length -le 80) {
            foreach ($known in @('缺少源文件记录，请从工作区选择模型','只能在工作区与归档目录之间移动模型',
                '源文件已移走或不存在，请按 F5 刷新','跳过文件系统链接','其他作业正在使用此文件或已排队',
                '归档目录不能是文件系统链接','目标文件有锁，已保留源文件','源文件已更改，请按 F5 刷新后重新选择',
                '源文件有锁，已保留')) {
                if ($reason.Equals($known,[StringComparison]::Ordinal)) { $message=$known; break }
            }
        }
        $note='未归档 '+$message
    }
    $label=if ($only) {'仅求解'} else {$recipe}
    @{Recipe=$recipe; SolveOnly=$only; ArchiveStatus=$status; ArchiveMessage=$message; Detail=($note+'  '+$label).Trim()}
}

function Test-WorkspaceLocalJob($job,$prefix) {
    if (!$job.jobDir -or $job.pairId) {return $false}
    $reserved=$prefix+'远程作业\'
    foreach ($dir in $job.jobDir,$job.resultDir) {
        if (!$dir) {continue}
        $full=[IO.Path]::GetFullPath($dir).TrimEnd('\')+'\'
        if (!$full.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -or
            $full.StartsWith($reserved,[StringComparison]::OrdinalIgnoreCase)) {return $false}
    }
    $true
}

function Get-WorkspaceRows($state,$limits=$null,$ui=$null) {
    $local=[bool]$state.LocalOutput
    if ($local -and $script:TeamManaged) {
        $team=Read-Team
        $state.Map=@{}
        foreach ($j in Get-Queue) {
            if ($j.ownerId -cne $team.Local -or $j.teamId -cne $team.Authority -or !$j.teamKey){continue}
            $row=ConvertTo-TerminalRow $j
            $row.Dir=Get-WorkspaceJobId $j.teamKey
            $state.Map[$row.Dir]=$j
            $row
        }
        return
    }
    $comparison=[StringComparison]::OrdinalIgnoreCase
    $prefix=if ($local) {$state.LocalOutput} else {Join-Path $state.Root 'output'}
    $prefix=[IO.Path]::GetFullPath($prefix).TrimEnd('\')+'\'
    $newRoot=if (!$local -and $state.Key -and $state.JobOutputRoot) {
        [IO.Path]::GetFullPath($state.JobOutputRoot).TrimEnd('\')+'\'
    }
    $watch=$state.Monitor
    $mirror=!$local -and $limits -and $limits.ShareWindow -and $watch -and $watch.Dirs
    if ($local) { $localPrefix=$prefix }
    elseif ($mirror) { $localPrefix=[IO.Path]::GetFullPath($JobsDir).TrimEnd('\')+'\' }
    $paired=@{}
    $queue=@(Get-Queue)
    $jobs=@(foreach ($candidate in $queue) {
        if (!$candidate.jobDir) {continue}
        $path=[IO.Path]::GetFullPath($candidate.jobDir)
        $result=if ($candidate.resultDir) {[IO.Path]::GetFullPath($candidate.resultDir)} else {$path}
        if (!$local -and $newRoot -and $path.StartsWith($newRoot,$comparison)) {
            if ($candidate.pairId -isnot [string] -or $candidate.pairId -cne $state.Key -or
                !$result.StartsWith($newRoot,$comparison)) {continue}
        } elseif (!$local -and $path.StartsWith($prefix,$comparison)) {
            # Legacy jobs live under the pairing's original private output directory.
            if (($candidate.pairId -and $candidate.pairId -cne $state.Key) -or !$result.StartsWith($prefix,$comparison)) {continue}
        } else {
            if (!$local -and (!$mirror -or !$watch.Dirs.Contains($path))) {continue}
            if (!(Test-WorkspaceLocalJob $candidate $localPrefix)) {continue}
            if (!$local) {
                if (!$ui -or !$ui.IsDismissed($path)) { $candidate }
                continue
            }
        }
        $model=if ($candidate.pairModel) {$candidate.pairModel} else {$candidate.model}
        if ($limits -and !$limits.VisibleJob($model,$result)) {continue}
        if ($ui -and $ui.IsDismissed($path)) {continue}
        $paired[$path]=$true
        $candidate
    })
    $map=@{}
    $rows=@(foreach ($job in @(Get-NewestTerminalJobs $jobs | Select-Object -First 200)) {
        $row=ConvertTo-TerminalRow $job
        $id=Get-WorkspaceJobId $job.jobDir
        $readOnly=!$paired.ContainsKey([IO.Path]::GetFullPath($job.jobDir))
        if (!$readOnly) {$map[$id]=$job}
        # Mirror progress only. Never publish log text, full paths or download handles for window jobs.
        $safeStage=if ($row.Status -eq 'pending') {'排队'}else{$row.Stage}
        $entry=[ordered]@{Dir=$id; Name=[IO.Path]::GetFileName($row.Name); Status=$row.Status; Stage=$safeStage;
            When=$row.When; Group=$row.Group; Pct=$row.Pct; Elapsed=$row.Elapsed; Eta=$row.Eta;
            RoughEta=$row.RoughEta; Export=$row.Export; MonitorOnly=$readOnly}
        if (!$readOnly) {
            $archive=if ($job.archivedSource) {'archived'} elseif ($job.archiveError) {'failed'}
            $entry+=Get-WorkspaceDetail $job.recipe $archive $job.archiveError ($job.mode -eq 'solve-only')
        }
        $entry
    })
    # Never disclose global totals. Restricted views count only visible
    # paired jobs, before the 200-row display limit.
    $state.TotalSubmitted=$paired.Count
    if (!$local -and $state.Key -and $limits.UnscopedJobs -and
        (Get-Command Get-SubmissionTotal -CommandType Function -ErrorAction SilentlyContinue)) {
        $state.TotalSubmitted=[math]::Max($paired.Count,(Get-SubmissionTotal $queue $state.Key))
    }
    $state.Map=$map
    $rows
}

function Get-WorkspaceFileInfo([string]$path) {
    $file=[ComsolCli.CatalogFile]::Read($path)
    "$($file.Bytes):$($file.Modified)"
}
function ConvertFrom-WorkspaceFileInfo([string]$text) {
    $file=[ComsolCli.CatalogFile]::new()
    if ($text -match '^([0-9]{1,18}):([0-9]{1,19})$' -and [decimal]$Matches[2] -le [datetime]::MaxValue.Ticks) {
        $file.Bytes=[long]$Matches[1]
        $file.Modified=[long]$Matches[2]
    }
    $file
}
function Publish-Workspace($link,$state,$ui) {
    if ($script:TeamManaged -and !$state.Actor) {return}
    $models=@(Get-WorkspaceFolders (Join-Path $state.Root 'models') | Where-Object { $link.ModelAllowed($_.Id) } |
        Sort-Object Id -Descending | Select-Object -First 512 -Property Id,Name,@{Name='Info';Expression={Get-WorkspaceFileInfo ([IO.Path]::Combine($_.Dir,$_.Name))}})
    $entries=@(Get-WorkspaceRecipes $state)
    $recipes=@($entries | ForEach-Object { [string]$_.Name })
    $rows=@(if (!$script:TeamManaged) {Get-WorkspaceRows $state $link $ui})
    # Topology-only groups have Idle=0 too. Distinguish missing samples from a fully busy host.
    $ageMs=-1
    $cpu=$ui.ReadLocalSample([ref]$ageMs)
    if (!$cpu) { $cpu=[ComsolCli.CpuGroups]::Topology() }
    $groups=@(foreach ($g in $cpu) { @{Id=[int]$g.Id; Count=$g.Count; Idle=$g.Idle} })
    $view=@{Protocol=28; FileTransfer=2; FolderTransfer=1; DiskEdit=[int]$link.DiskEdit; DiskMask=[int]$link.DiskMask; CpuAgeMs=$ageMs; AllowUpload=$link.Allows(2,$false); AgentMask=$link.AgentMask; RemoteMask=$link.RemoteMask; Groups=$groups; Models=$models; Recipes=$recipes; Jobs=$rows; Tick=[datetime]::UtcNow.Ticks}
    # Only size and UTC ticks leave the device. Keep the names array for older clients.
    $view.RecipeInfo=@(foreach ($entry in $entries) { if ($entry.Digest) {"$($entry.Bytes):0"} else {Get-WorkspaceFileInfo $entry.Path} })
    if ($link.Allows(11,$false) -and (Get-RecipeMirrorPath $state Personal)) {
        $view.RecipeSync=1;$view.AssetRevisions=$state.AssetRevisions
    }
    $view.TotalSubmitted=$state.TotalSubmitted
    if ($script:TeamManaged -and $state.Actor) {
        $view.TeamVersion=1
        $view.Team=Get-TeamSnapshot $state.Team $state.Actor $state.Page $state.Filter
        $view.Jobs=@(Get-TeamWorkspaceJobs $state $view.Team)
        if ($state.Team.Expires -and $state.Actor.Id -ne 'center') {$view.Team.Expires=$state.Team.Expires}
        $view.TotalSubmitted=$view.Team.Total
    }
    $view.HubVersion=$link.LocalVersion
    $view.ComsolVersions=[string[]]@($script:ComsolReleases.Keys | Where-Object {$_})
    $view.DefaultComsol=$script:DefaultRelease
    $view.HubUpdate=1
    $view.HubInstalling=[bool]$state.HubInstalling
    if ($link.Allows(6,$true)) { $view.UpdateStatus=$link.UpdateStatus }
    $link.Publish((ConvertTo-Json -InputObject $view -Compress -Depth 9))
}

function Show-WorkspaceOpenFile([string]$Title) {
    Add-Type -AssemblyName System.Windows.Forms -ErrorAction SilentlyContinue
    $dialog=[System.Windows.Forms.OpenFileDialog]::new()
    try {
        $dialog.Title=$Title
        $dialog.Filter='所有文件|*.*'
        $dialog.CheckFileExists=$true
        $dialog.Multiselect=$false
        $dialog.RestoreDirectory=$true
        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { return $dialog.FileName }
        return $null
    } finally { $dialog.Dispose() }
}
function Show-WorkspaceFolder([string]$Title) {
    Add-Type -AssemblyName System.Windows.Forms -ErrorAction SilentlyContinue
    $dialog=[System.Windows.Forms.FolderBrowserDialog]::new()
    try {
        $dialog.Description=$Title
        $dialog.ShowNewFolderButton=$true
        if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) { return $dialog.SelectedPath }
        return $null
    } finally { $dialog.Dispose() }
}

function Invoke-WorkspaceRequest($q,$state,$ui,$controllers,$localModel=$null) {
    # These local variables are dynamically scoped to the existing submission pipeline.
    if (!$localModel) {
        $Root=$state.Root
        $pairModels=Join-Path $Root 'models'
        $legacyOutput=Join-Path $Root 'output'
        $Models=if ($state.ModelRoot) { $state.ModelRoot } else { $pairModels }
        $JobsDir=if ($state.JobOutputRoot) { $state.JobOutputRoot } else { $legacyOutput }
    }
    if ($q.Action -eq 4) {
        $inbox=Join-Path $state.Root 'inbox'
        [void][IO.Directory]::CreateDirectory($inbox)
        if (![ComsolCli.TerminalLink]::Inside($state.Root,$inbox)) { throw 'directory' }
        if ([string]::IsNullOrEmpty($q.SavedFile)) { throw 'missing saved file' }
        $saved=[IO.Path]::GetFullPath($q.SavedFile)
        if (![IO.File]::Exists($saved) -or ![ComsolCli.TerminalLink]::Inside($inbox,$saved)) { throw 'file outside workspace inbox' }
        $q.Result='已保存到计算端：'+$saved
        return
    }
    if ($q.Action -eq 5) {
        $path=Show-WorkspaceOpenFile ('选择要发送给控制端的文件 · '+$state.Name)
        if (!$path) { $q.Result='计算端已取消选择文件'; throw 'cancelled' }
        $item=Get-Item -LiteralPath $path
        if ($item.PSIsContainer) { $q.Result='请选择文件，而不是目录'; throw 'not a file' }
        $q.FileName=$item.Name
        $q.LocalFile=$item.FullName
        return
    }
    if ($q.Action -eq 3) {
        if (!$state.Map.ContainsKey($q.Job)) { throw 'unknown job' }
        $job=$state.Map[$q.Job]
        if ($job.status -ne 'done') { throw 'not complete' }
        $path=if ($job.resultDir) { $job.resultDir } else { $job.jobDir }
        $full=[IO.Path]::GetFullPath($path)
        if ((![ComsolCli.TerminalLink]::Inside($JobsDir,$full) -and
             ![ComsolCli.TerminalLink]::Inside($legacyOutput,$full)) -or ![IO.Directory]::Exists($full)) { throw 'result outside workspace' }
        $q.LocalFolder=$full
        return
    }
    if ($q.Action -notin 1,2 -or $q.Mode -notin 0,1,2) {throw 'request'}
    if ($localModel) {
        if (!$q.Agent -or ![ComsolCli.TerminalLink]::AllowedFile($Models,$localModel.FullName)) {throw 'model'}
        $source=@($localModel)
    } else {
    $entry=@(Get-WorkspaceFolders $pairModels | Where-Object { $_.Id -ceq $q.Model })
    if ($entry.Count -ne 1) {throw 'model'}
    $source=@(Get-ModelFiles $entry[0].Dir | Where-Object { $_.FullName -eq [IO.Path]::Combine($entry[0].Dir,$entry[0].Name) })
    if ($source.Count -ne 1) {throw 'model changed'}
    }
    $known=@(Get-WorkspaceRecipes $state)
    $recipes=@(foreach ($name in $q.Recipes) {
        $found=@($known | Where-Object { $_.Name -ceq $name })
        if ($found.Count -ne 1) {throw 'recipe'}
        $found[0]
    })
    if (($q.Mode -eq 1 -and $recipes.Count) -or ($q.Mode -ne 1 -and !$recipes.Count)) {throw 'mode'}
    $request=[ComsolCli.UiCommand]::new()
    $request.ComsolVersion=$q.ComsolVersion
    $request.Mode=$q.Mode
    $request.Models=[int[]]@(0)
    $request.Recipes=[int[]]@(for ($i=0;$i -lt $recipes.Count;$i++) { $i })
    $request.Policy='legacy-auto'
    $request.Sample=$ui.LocalSample
    $topology=[ComsolCli.CpuGroups]::Topology()
    if ($q.Group -ge 0) {
        if ($q.Group -notin $topology.Id) { throw 'unknown group' }
        $request.Policy='batch-manual'
        $request.Groups=[int[]]@($q.Group)
    }
    $cat=[pscustomobject]@{Source=$source;Solved=@();Recipes=$recipes}
    $view=[ComsolCli.Terminal]::new($script:CliVersion,$topology)
    try {
        $guard=Open-QueueGuard
        try { $jobController=Submit-Terminal $request $cat $state.Session $view 3>$null }
        finally { $guard.Dispose() }
        if ($jobController) { [void]$controllers.Add($jobController) }
        if ($view.SelectedDir) {
            $q.Job=Get-WorkspaceJobId $view.SelectedDir
            if ($script:TeamManaged) {
                $entry=Get-Queue | Where-Object jobDir -EQ $view.SelectedDir | Select-Object -First 1
                $q.Job=Get-WorkspaceJobId $entry.teamKey
            }
        }
    } finally { $view.Dispose() }
}

function Step-WorkspaceServer($link,$state,$session,$ui,$controllers,$name='',$updater=$null) {
    if ($link.Workspace -notmatch '^[a-f0-9]{32}$') {return}
    $state.Name=if ($name) {$name} else {$link.Workspace.Substring(0,8)}
    if ($script:TeamManaged) {
        $profileTeam=Read-Team
        if (!$profileTeam) {$link.TeamGrant(0,0,'');return}
        if ($profileTeam.RootSelected) {$link.ManagedRoot=$profileTeam.Root}
    }
    if ($state.Key -ne $link.Workspace -or $state.Root -ne $link.PairRoot) {
        Close-WorkspaceState $state
        $state.Key=$link.Workspace
        $state.Monitor=$session
        $state.Root=$link.PairRoot
        foreach ($name in 'models','output') { [void][IO.Directory]::CreateDirectory((Join-Path $state.Root $name)) }
        foreach ($name in 'models','output') {if (![ComsolCli.TerminalLink]::Inside($state.Root,(Join-Path $state.Root $name))) {throw 'directory'}}
        $state.ModelRoot=$link.ModelRoot
        $state.JobOutputRoot=$link.JobOutputRoot
        $state.Session=[pscustomobject]@{Folder=$state.Root;PairId=$state.Key;JobOutputRoot=$state.JobOutputRoot;Dirs=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase);Leases=@{};Focus=''}
        $state.Map=@{}
        $state.Next=[datetime]::MinValue
    }
    if ($script:TeamManaged) {
        $state.Team=Read-Team
        $state.Actor=Get-TeamActor $state.Team $state.Key
        $mask=[int]$state.Actor.Mask
        if (!$state.Team.RootSelected) {$mask=$mask -band 1}
        $link.TeamGrant($mask,[int]$state.Actor.Agent,[string]$state.Actor.Id)
        # Resolve only the authenticated member's roots, never a controller path.
        $owner=[string]$state.Actor.Id
        if ($state.Team.RootSelected -and $state.Team.Authority -and !$state.Team.Dissolved -and
            $state.Team.Expires -and $owner -cmatch '^(center|[a-f0-9]{32})$' -and ($mask -band 1)) {
            if ($state.FilesOwner -cne $owner -or $state.FilesVersion -ne $state.Team.Revision) {
                $base=Get-TeamMemberRoot $state.Team $owner
                $output=Get-TeamMemberRoot $state.Team $owner 'Output'
                $inputRoot=Get-TeamMemberRoot $state.Team $owner 'Input'
                $solved=Get-TeamMemberRoot $state.Team $owner 'Solved'
                $state.FileRoots=[string[]]@((Join-Path $base '文件传输'),(Join-Path $output '作业'),
                    $(if ($inputRoot -ne $output){Join-Path $inputRoot '作业'}),
                    $(if ($solved -ne $output -and $solved -ne $inputRoot){Join-Path $solved '作业'}))
                $state.FilesOwner=$owner;$state.FilesVersion=$state.Team.Revision
            }
            $link.MemberStorage($owner,$state.FileRoots,([datetimeoffset]::Parse($state.Team.Expires)).UtcDateTime.Ticks)
        } else {$link.MemberStorage('',$null,0)}
        if ($state.TeamRevision -ne $state.Team.Revision) {
            $state.Next=[datetime]::MinValue;$state.TeamRevision=$state.Team.Revision
        }
    }
    $q=$link.Take()
    if ($q) {
        try {
            if (!$link.Allows($q.Action,$q.Agent)) {throw 'denied'}
            if ($q.Action -in 1,2 -and !$link.ModelAllowed($q.Model)) {throw 'scope'}
            if ($q.Action -eq 3 -and !$script:TeamManaged) {
                $job=$state.Map[$q.Job]
                $path=if ($job.resultDir) {$job.resultDir}else{$job.jobDir}
                $pairModel=if ($job.pairModel) { $job.pairModel } else { $job.model }
                if (!$job -or !$link.VisibleJob($pairModel,$path)) {throw 'scope'}
            }
            if ($q.Action -eq 11) {
                Save-RecipeMirror $state $q.RemotePath
                $q.Result='已同步配方'
            } elseif ($q.Action -eq 10) {
                $cmd=ConvertFrom-Json -InputObject $q.RemotePath
                Invoke-TeamAction $state.Team $state.Actor $cmd $state
                $q.Result='已同步'
            } elseif ($q.Action -eq 3 -and $script:TeamManaged) {
                $job=@(Get-Queue | Where-Object {$_.ownerId -ceq $state.Actor.Id -and $_.teamId -ceq $state.Team.Authority -and $_.status -eq 'done' -and $_.teamKey -and (Get-WorkspaceJobId $_.teamKey) -ceq $q.Job})
                if ($job.Count -ne 1 -or !$link.ModelAllowed([IO.Path]::GetFileName([IO.Path]::GetDirectoryName($job[0].pairModel)))) {throw 'scope'}
                if (!$link.UnscopedJobs) {throw 'scope'}
                $q.LocalFolder=[string]$job[0].resultDir
                if (![ComsolCli.TeamStorage]::Within($job[0].jobDir,$q.LocalFolder)) {throw 'scope'}
                if ([IO.Path]::GetFileName($q.LocalFolder) -ne '导出结果' -or $job[0].jobDir -ne (Join-Path $q.LocalFolder 'log')) {throw 'scope'}
                $q.TeamResult=$true
            } elseif ($q.Action -eq 6) {
                if (!$q.Agent) { throw 'denied' }
                $q.Result=Request-TerminalUpdate $updater $link
            } else {
                if ($script:TeamManaged) {
                    if (!$state.Actor -or !$link.UnscopedJobs) {throw 'scope'}
                    $RequestId=$q.RequestId;$Exclusive=$q.Exclusive;$Cores=$q.Cores
                }
                Invoke-WorkspaceRequest $q $state $ui $controllers
            }
            $q.Accepted=$true
        } catch {
            $q.Accepted=$false
            if ($q.Action -eq 6) { $q.Result='未受理更新，请检查双方更新权限，或稍后再试。' }
            if ($q.Action -in 4,5 -and [string]::IsNullOrEmpty($q.Result)) {
                $q.Result=if ($q.Action -eq 4) {'计算端保存文件失败：'+$_.Exception.Message} else {'计算端未发送文件：'+$_.Exception.Message}
            }
        }
        finally { $q.Completed=$true }
        $state.Next=[datetime]::MinValue
    }
    # Only fixed public messages go over the link. Installer errors may contain local paths.
    $status=if ($updater -and $link.Allows(6,$true)) { [string]$updater.PublicStatus } else { '' }
    if ($status -cne $link.UpdateStatus -or $state.HubInstalling -ne [bool]$updater.Install) {
        $state.HubInstalling=[bool]$updater.Install
        $link.UpdateStatus=$status
        $state.Next=[datetime]::MinValue
    }
    if ($state.SettingsRevision -ne $link.AccessRevision -or [datetime]::UtcNow -ge $state.Next) {
        $state.SettingsRevision=$link.AccessRevision
        $state.Next=[datetime]::UtcNow.AddSeconds(2)
        Publish-Workspace $link $state $ui
    }
}

function ConvertTo-WorkspaceText([string]$value) {
    if ($value.Length -gt 512 -or $value -match '[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]') { throw 'invalid label' }
    $value
}
function Get-WorkspaceDownloadRoot($link,[bool]$agentDownload) {
    if ($link.Workspace -cnotmatch '\A[a-f0-9]{32}\z') {throw 'workspace'}
    $base=if ($agentDownload) {'Agent'} else {'远程计算'}
    Join-Path $JobsDir ($base+'\'+$link.Workspace)
}
function Get-WorkspaceTotal($view) {
    $n=$view.TotalSubmitted
    if (($n -is [int] -or $n -is [long]) -and $n -ge 0 -and $n -le [int]::MaxValue) { return [int]$n }
    return -1
}
function Show-Workspace($state,$catalog,$ui) {
    if (!$ui.Remote -or !$state.Frame) {return}
    $view=$state.Frame
    if ($view.Restricted) {
        $ui.SetCatalog(@(),@(),@())
        $ui.SetJobs(@())
        $ui.SetHistory(@())
        $state.Rows=@(); $state.Models=@(); $state.Recipes=@(); $state.Revision=''
        $ui.Notify('计算端已关闭远程访问')
        return
    }
    if ($state.Submission) {
        $ui.Submitted($state.Submission.Job,$state.Stay,1)
        $state.Submission=$null
    }
    if ($state.Message) {
        $ui.ReportTransfer($state.Message)
        $state.Message=$null
    }
    $groups=[ComsolCli.CpuGroup[]]@(foreach ($g in $view.Groups) {
        if ($g.Count -lt 1 -or $g.Count -gt 64) {throw 'group'}
        [ComsolCli.CpuGroup]@{Id=[uint16]$g.Id;Count=[int]$g.Count;Idle=[double]$g.Idle}
    })
    if (!$groups.Count -or $groups.Count -gt 64) {throw 'cpu'}
    $ui.SetRemoteCpu($groups)
    $choices=[string[]]@(foreach($name in $view.Recipes) {ConvertTo-WorkspaceText $name})
    $items=@(
        for($i=0;$i -lt $catalog.Source.Count;$i++){
            $m=$catalog.Source[$i]
            if (!$m.Missing -and ($view.Protocol -lt 28 -or $view.AllowUpload)) {
                $file=if($catalog.ModelFiles){$catalog.ModelFiles[$i]}else{[ComsolCli.CatalogFile]::Read($m.FullName)}
                [pscustomobject]@{Label=('本机  '+$m.Name);Key=$m.FullName;Local=$true;Entry=$m.Entry;Info="$($file.Bytes):$($file.Modified)"}
            }
        }
        foreach($m in $view.Models){
            if($m.Id -notmatch '^模型_\d{8}_\d{6}_[0-9a-f]{8}$'){throw 'model id'}
            [pscustomobject]@{Label=('远程  '+(ConvertTo-WorkspaceText $m.Name)+'  '+$m.Id.Substring(12,6));Key=$m.Id;Local=$false;Info=$m.Info}
        }
    )
    $rev=(@($items | ForEach-Object {$_.Key,$_.Info,$_.Entry.Path,$_.Entry.Stamp}) -join '|')+"||"+($choices -join '|')+"||"+($view.RecipeInfo -join '|')
    if ($state.Revision -cne $rev -and $ui.CanRefreshRemote) {
        $names=[string[]]@($items|ForEach-Object {$_.Label})
        $before=@{}
        for($i=0;$i -lt $state.Models.Count;$i++){
            $item=$state.Models[$i]
            $before[($item.Key,$item.Entry.Path,$item.Entry.Stamp -join '|')]=$i
        }
        $map=$null
        if ($state.Revision) {
            $map=[int[]]@(foreach($item in $items){
                $id=$item.Key,$item.Entry.Path,$item.Entry.Stamp -join '|'
                if($before.ContainsKey($id)){$before[$id]}else{-1}
            })
        }
        $files=[ComsolCli.CatalogFile[]]@(foreach($item in $items) { ConvertFrom-WorkspaceFileInfo $item.Info })
        $recipeFiles=[ComsolCli.CatalogFile[]]@(for($i=0;$i -lt $choices.Length;$i++){
            if($view.RecipeInfo) { ConvertFrom-WorkspaceFileInfo $view.RecipeInfo[$i] }
            else { [ComsolCli.CatalogFile]::new() }
        })
        if(!$ui.ApplyCatalog($names,@(),$choices,$map,$map,$files,$files,$recipeFiles,$true)){return}
        $state.Models=$items
        $state.Recipes=$choices
        $state.Revision=$rev
    }
    $rows=[ComsolCli.UiJob[]]@(foreach ($item in $view.Jobs) {
        if($item.Dir -notmatch '^[a-f0-9]{64}$'){throw 'job id'}
        $row=[ComsolCli.UiJob]::new()
        foreach($k in 'Dir','Name','When','Status','Stage'){$row.$k=ConvertTo-WorkspaceText $item.$k}
        foreach($k in 'Group','Pct','Elapsed','Eta','RoughEta','Export'){$row.$k=$item.$k}
        $row.MonitorOnly=[bool]$item.MonitorOnly
        if($row.MonitorOnly){$row.Detail='计算端本窗口 · 仅同步进度'}
        else { $row.Detail=(Get-WorkspaceDetail $item.Recipe $item.ArchiveStatus $item.ArchiveMessage $item.SolveOnly).Detail }
        $row.At=[datetime]::UtcNow
        $row
    })
    $state.Rows=$rows
    $ui.SetJobs($rows,(Get-WorkspaceTotal $view))
}
function Invoke-WorkspaceClient($link,$state,$cmd,$ui,$catalog) {
    if(!$ui.Remote -or !$link -or !$link.Online -or !$link.Personal -or !$state.Frame) {throw '远程连接已断开'}
    if ($state.Frame.Restricted) {throw '计算端已关闭远程访问'}
    if ($state.Frame.HubInstalling -and $cmd.Kind -in 'Submit','SendFile','ReceiveFile','Download','DiskList','DiskPut','DiskGet') {throw '计算端正在更新，重连后可继续操作。'}
    switch($cmd.Kind){
        'History' { $ui.SetHistory([ComsolCli.UiJob[]]@($state.Rows|Where-Object {$_.Status -in 'done','failed','killed'}));return }
        'ListArchive' { $ui.SetArchive(@());$ui.Notify('远程模型保留在工作区');return }
        'Refresh' { $ui.Notify('');Show-Workspace $state $catalog $ui;return }
        'OpenResult' {
            $folder=$state.Results[$cmd.JobDir]
            if (!$folder -or ![IO.Directory]::Exists($folder)){throw '请先按 D 下载结果'}
            Invoke-Item -LiteralPath $folder
            $ui.Notify('')
            return
        }
        'Download' {
            if (@($state.Rows | Where-Object { $_.Dir -eq $cmd.JobDir -and $_.MonitorOnly }).Count) {throw '此项仅同步进度，请从计算端发送结果'}
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.Action=3;$q.Job=$cmd.JobDir
            $q.LocalFolder=if ($cmd.Name) { [IO.Path]::GetFullPath($cmd.Name) } else { Get-WorkspaceDownloadRoot $link $false }
        }
        { $_ -in 'DiskList','DiskPut','DiskGet' } {
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.RemotePath=[string]$cmd.JobDir
            $q.Action=@{DiskList=7;DiskPut=8;DiskGet=9}[$cmd.Kind]
            if (!($state.Frame.DiskMask -band (1 -shl ($q.Action-7)))) {throw '计算端未授权人工文件访问'}
            if ($q.Action -in 8,9 -and $cmd.Policy -in 'folder','cut') {
                if ($cmd.Policy -eq 'cut') {
                    if (!$state.Frame.DiskEdit) {throw '跨设备剪切需要两端升级至 v4.7.0'}
                    if ($q.Action -eq 9 -and $state.Frame.DiskEdit -ne 2) {throw '请先在计算端开启人工文件整理'}
                    $q.MoveAfter=$true
                }
                if ($state.Frame.FolderTransfer -ne 1) {throw '文件夹传输需要两端都更新至 v4.6.0 或更高版本'}
                $q.FolderTransfer=$true
            }
            if ($q.Action -eq 8) {
                $q.LocalFile=$cmd.Name
                if ($cmd.Policy -in 'mkdir','rename','copy','move') {
                    if (!$state.Frame.DiskEdit) {throw '请更新计算端至 v4.7.0 或更高版本'}
                    if ($cmd.Policy -in 'rename','move' -and $state.Frame.DiskEdit -ne 2) {throw '请在计算端的设备管理中开启人工文件整理'}
                    $q.Edit=$cmd.Policy
                } elseif ($cmd.Policy -and $cmd.Policy -notin 'folder','cut') {throw '未知的文件操作'}
            }
            if ($q.Action -eq 9) {$q.LocalFolder=$cmd.Name}
        }
        'SendFile' {
            $file=if ($cmd.Name) { $cmd.Name } else { Show-WorkspaceOpenFile ('选择要发送的文件 · '+$state.Name) }
            if (!$file) { $ui.Notify('已取消发送文件');return }
            $item=Get-Item -LiteralPath $file
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.Action=4;$q.LocalFile=$item.FullName
        }
        'ReceiveFile' {
            $folder=if ($cmd.Name) { [IO.Path]::GetFullPath($cmd.Name) } else { Show-WorkspaceFolder ('选择接收文件的保存目录 · '+$state.Name) }
            if (!$folder) { $ui.Notify('已取消接收文件');return }
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.Action=5;$q.LocalFolder=$folder
        }
        'Submit' {
            if($cmd.Models.Length -ne 1){throw '远程每次请选择一个模型'}
            $m=$state.Models[$cmd.Models[0]]
            if(!$m){throw '模型列表已变，请刷新'}
            $q=[ComsolCli.WorkspaceRequest]::new()
            if($m.Local){
                if(![IO.File]::Exists($m.Key)){throw '源文件已变，请刷新'}
                $q.LocalFile=$m.Key;$q.Action=2
            } else {$q.Action=1;$q.Model=$m.Key}
            if ($state.Frame.TeamVersion -eq 1 -and $script:DesktopTicket) {
                $q.Exclusive=$ui.TeamMode -eq '独占组';$q.Cores=$ui.TeamCores;$q.RequestId=[guid]::NewGuid().ToString('N')
            }
            if ($cmd.ComsolVersion -and $cmd.ComsolVersion -cnotin $state.Frame.ComsolVersions) {throw "计算端不支持所选 COMSOL $($cmd.ComsolVersion)"}
            $q.ComsolVersion=$cmd.ComsolVersion
            $q.Mode=$cmd.Mode
            $q.Group=if($cmd.Groups.Length){$cmd.Groups[0]}else{-1}
            $q.Recipes=[string[]]@(if($cmd.Mode -ne 1){foreach($i in $cmd.Recipes){$state.Recipes[$i]}})
            if($q.Recipes.Length -gt 32){throw '单次最多 32 份配方'}
        }
        default {throw '当前远程工作区不支持此操作'}
    }
    if ($cmd.Name -and $q.Action -in 3,4,5) {
        if ($q.Action -in 3,5 -and ![IO.Directory]::Exists($q.LocalFolder)) { throw '本机接收目录已失效' }
        if ($q.Action -eq 4 -and ![IO.File]::Exists($q.LocalFile)) { throw '本机文件已失效' }
        $mask=if ($q.Action -eq 4) { 2 } else { 4 }
        if ($state.Frame.Protocol -ge 28 -and !($state.Frame.RemoteMask -band $mask)) { throw '计算端未授权此操作' }
    }
    if(!$link.Queue($q)){throw '连接忙，请稍后再试'}
    if ($cmd.Kind -eq 'Submit') { $state.Stay=$cmd.StayOnCreate }
}

function Step-WorkspaceClient($link,$state,$ui,$catalog,[bool]$active=$true) {
    $visible=$active -and $ui.Remote
    $done=$link.Finish()
    if($done){
        if ($done.BrowseToken) {
            $ui.SetPeerFolders($done.BrowseToken,$done.DiskRows,$done.Result)
        } elseif ($done.RelayTarget) {
            # The source queue owns the single visible receipt.
        } elseif ($done.Action -eq 11) {
            if (!$done.Accepted) {$ui.Notify('配方同步失败，请检查授权及配方内容')}
        } elseif ($done.Action -eq 10) {
            if (!$done.Accepted){ $ui.Notify('团队操作未生效，请检查权限及最新队列') }
            elseif ($done.RemotePath) {
                $action=ConvertFrom-Json -InputObject $done.RemotePath
                if ($action.Op -eq '解散') {$state.ClosedTeam=$action.Id}
            }
        } elseif ($done.Action -eq 6 -and [object]::ReferenceEquals($state.BatchUpdate,$done)) {
            $state.BatchUpdate=$null
            $ui.Notify("$($state.Name) · $($done.Result)")
        } elseif ($done.Agent) {
            $state.AgentDone=$done
        } elseif($done.Accepted -and $done.Action -in 1,2){
            if ($done.Mode -ne 1 -and $done.Job -match '^[a-f0-9]{64}$') { $state.Awaiting[$done.Job]=$true }
            if ($visible) {
                $ui.Submitted($done.Job,$state.Stay,1)
                $ui.SetJobs([ComsolCli.UiJob[]]$state.Rows,(Get-WorkspaceTotal $state.Frame))
            } else { $state.Submission=$done }
        }else{
            if ($done.Action -eq 7 -and $visible) {
                $ui.SetDiskRows($ui.ActiveDeviceId,$done.RemotePath,$done.DiskRows,$done.Result)
            }
            if ($done.Action -in 3,4,5,8,9 -and !$state.Receiving) {
                $state.TransferResult=[string]$done.Result
                $state.TransferSequence=1+[long]$state.TransferSequence
                $state.TransferSuccess=[bool]$done.Accepted
            }
            if ($done.Action -eq 3) {
                if ($done.Accepted) {
                    $state.Results[$done.Job]=$done.LocalFolder
                    $state.Awaiting.Remove($done.Job)
                } elseif ($state.Receiving -and $link.Online -and !$state.Frame.HubInstalling) {
                    # Do not retry a permanent refusal on every progress snapshot.
                    $state.Awaiting.Remove($done.Job)
                }
            }
            if (!$visible) { $state.Message=$done.Result }
            elseif ($state.Receiving) { $ui.ReportTransfer($done.Result) }
            else { $ui.Notify($done.Result) }
            $state.Receiving=$false
        }
    }
    if(!$link.Online){$state.ReceivedAt=0;return}
    $receivedAt=0L
    $frame=$link.Snapshot([ref]$receivedAt)
    if($frame){
        $data=ConvertFrom-Json -InputObject $frame
        $state.ReceivedAt=$receivedAt
        $state.Frame=$data
        if ($script:DesktopTicket -and ($data.Team -or $data.Restricted)) {
            Save-TeamCache $link $data $state
        }
        if ($data.Restricted) {
            $state.Rows=@(); $state.Models=@(); $state.Recipes=@(); $state.Revision=''
            $state.Message=$null; $state.Submission=$null
        }
        if ($visible) { Show-Workspace $state $catalog $ui }
        if ($data.Restricted -or $data.HubInstalling) {return}
        Sync-RecipeAssets $link $state $data $ui
        if (!$state.Awaiting.Count) {return}
        foreach($job in $data.Jobs){
            if($job.MonitorOnly -or !$state.Awaiting.ContainsKey($job.Dir)){continue}
            if($job.Status -in 'failed','killed'){$state.Awaiting.Remove($job.Dir);continue}
            if($job.Status -ne 'done'){continue}
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.Action=3;$q.Job=$job.Dir;$q.LocalFolder=Get-WorkspaceDownloadRoot $link $false
            if($link.Queue($q)){$state.Receiving=$true}
            break
        }
    }
}
