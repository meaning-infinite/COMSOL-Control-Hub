#requires -Version 5.1
# Received mirrors never become publishing sources.
function Get-RecipeDigest([byte[]]$bytes) {
    $sha=[Security.Cryptography.SHA256]::Create()
    try {[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','').ToLowerInvariant()}
    finally {$sha.Dispose()}
}
function Get-RecipeSources {
    if (!$RecipeDir -or $script:TeamManaged) {return}
    $folder=Join-Path $RecipeDir '个人同步'
    if ([IO.Directory]::Exists($folder)) {@{Scope='Personal';Folder=$folder;Team=''}}
    $shared=Join-Path $RecipeDir '团队共享'
    if ($StateDir -and [IO.Directory]::Exists($shared)) {
        $team=Read-Team
        if ($team -and !$team.CenterPair -and !$team.Dissolved -and !$team.Closing -and
            $team.Id -cmatch '\A[a-f0-9]{32}\z' -and (Get-TeamActor $team '').Role -eq '管理员') {
            $folder=Join-Path $shared $team.Id
            if ([IO.Directory]::Exists($folder)) {@{Scope='Shared';Folder=$folder;Team=$team.Id}}
        }
    }
}
function ConvertFrom-RecipeAsset([byte[]]$bytes) {
    $text=[Text.UTF8Encoding]::new($false,$true).GetString($bytes).TrimStart([char]0xfeff)
    $tokens=$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseInput($text,[ref]$tokens,[ref]$errors)
    $expr=$ast.EndBlock.Statements[0].PipelineElements[0].Expression
    if ($errors -or $expr -isnot [Management.Automation.Language.HashtableAst] -or
        $ast.EndBlock.Statements.Count -ne 1 -or $ast.Extent.Text.Trim() -cne $expr.Extent.Text.Trim()) {throw '需使用纯数据哈希表'}
    $cfg=$expr.SafeGetValue()
    if (!$cfg.NameTemplate -or (!$cfg.Use -and !$cfg.Export)) {throw '缺少 NameTemplate 或导出项'}
    foreach ($section in @($cfg)+@($cfg.Use)+@($cfg.Export)) {
        if ($null -eq $section) {continue}
        if ($section -isnot [hashtable]) {throw '导出项格式无效'}
        foreach ($pair in $section.GetEnumerator()) {
            if ($pair.Key -notmatch '\A[a-zA-Z][a-zA-Z0-9_]*\z') {throw '字段名无效'}
            if ($section -eq $cfg -and $pair.Key -in 'Use','Export') {continue}
            foreach ($value in @($pair.Value)) {
                if ($value -is [array] -or $value -is [hashtable] -or [string]$value -match '[\p{Cc}\p{Zl}\p{Zp}]') {throw '字段值无效'}
                if ($pair.Key -in 'Name','Plane','Planes','Study','Solution' -and [string]$value -match '[\\/:*?"<>|]') {throw '名称无效'}
            }
        }
    }
    $cfg
}
function Read-RecipeBundle([string]$json,[string]$scope) {
    if ($json.Length -gt 400000 -or $scope -cnotin 'Personal','Shared') {throw '配方包无效'}
    $bundle=ConvertFrom-Json -InputObject $json
    if ($bundle.Scope -cne $scope -or $bundle.Files -isnot [array] -or $bundle.Files.Count -gt 64) {throw '每个目录最多 64 份配方'}
    $seen=@{}
    $label=if ($scope -ceq 'Shared') {'团队'} else {'个人'}
    $entries=@(foreach ($item in $bundle.Files) {
        $name=$item.Name
        if ($name -isnot [string] -or $name -notmatch '\A[^\\/:*?"<>|,\p{C}\p{Zl}\p{Zp}]{1,100}\z' -or $seen[$name]) {throw '配方名无效或重复'}
        $seen[$name]=$true
        $bytes=[Convert]::FromBase64String($item.Content)
        $hash=Get-RecipeDigest $bytes
        try {$cfg=ConvertFrom-RecipeAsset $bytes} catch {throw "配方 $name 无效，请检查 UTF-8 和配方字段"}
        [pscustomobject]@{Name="【$label】$name · $($hash.Substring(0,12))";Data=$cfg;Bytes=$bytes.Length;Leaf=$name;Digest=$hash}
    })
    @{Entries=$entries;Json=$json;Revision=Get-RecipeDigest ([Text.Encoding]::UTF8.GetBytes($json))}
}
function Get-RecipeBundle($source) {
    $dir=[IO.DirectoryInfo]::new($source.Folder)
    if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) {throw '同步目录不能为链接'}
    $total=0
    $files=@(foreach ($file in ($dir.GetFiles('*.psd1') | Sort-Object Name)) {
        if ($file.Extension -ne '.psd1') {continue}
        $total+=$file.Length
        if ($total -gt 262144 -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw '仅支持普通文件，每个目录最多 256 KiB'}
        [ordered]@{Name=$file.BaseName;Content=[Convert]::ToBase64String([IO.File]::ReadAllBytes($file.FullName))}
    })
    $payload=[ordered]@{Scope=$source.Scope;Team=$source.Team;Files=$files}
    $json=ConvertTo-Json -InputObject $payload -Depth 5 -Compress
    if (!$script:RecipeBundles) {$script:RecipeBundles=@{}}
    $cached=$script:RecipeBundles[$source.Scope]
    if (!$cached -or $cached.Json -cne $json) {
        $cached=Read-RecipeBundle $json $source.Scope
        $script:RecipeBundles[$source.Scope]=$cached
    }
    $cached
}
function Get-RecipeMirrorPath($state,[string]$scope) {
    if (!$StateDir -or $state.Key -cnotmatch '\A[a-f0-9]{32}\z') {return}
    $id=$state.Key
    if ($script:TeamManaged) {
        $team=$state.Team.Authority
        $owner=$state.Actor.Id
        if ($team -cnotmatch '\A[a-f0-9]{32}\z' -or $owner -cnotmatch '\A(center|[a-f0-9]{32})\z' -or
            !$state.Team.RootSelected -or $state.Team.Dissolved -or $state.Actor.Role -in '待同步','已解散') {return}
        $id="$team-$owner-$id"
        if ($scope -ceq 'Shared') {$id=$team}
    } elseif ($scope -cne 'Personal') {return}
    Join-Path $StateDir "recipe-assets\$id.json"
}
function Save-RecipeMirror($state,[string]$json) {
    $message=ConvertFrom-Json -InputObject $json
    $scope=[string]$message.Scope
    $path=Get-RecipeMirrorPath $state $scope
    if (!$path -or $message.Team -isnot [string] -or $message.Scope -isnot [string]) {throw '无效同步'}
    if ($scope -ceq 'Shared') {
        if (!$script:TeamManaged -or $state.Key -cne $state.Team.CenterPair -or $state.Actor.Id -cne 'center' -or
            $state.Actor.Role -cne '管理员' -or $message.Team -cne $state.Team.Authority) {throw '仅管理中控可发布团队配方'}
    } elseif ($scope -cne 'Personal' -or $message.Team) {throw '无效范围'}
    $bundle=Read-RecipeBundle $json $scope
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    $tmp=$path+'.'+[guid]::NewGuid().ToString('N')
    try {
        [IO.File]::WriteAllText($tmp,$json)
        if ([IO.File]::Exists($path)) {[IO.File]::Replace($tmp,$path,[NullString]::Value)} else {[IO.File]::Move($tmp,$path)}
    } finally {if ([IO.File]::Exists($tmp)) {[IO.File]::Delete($tmp)}}
}
function Get-WorkspaceRecipes($state) {
    Get-Recipes -NamesOnly -RemoteCatalog
    $state.AssetRevisions=@{}
    foreach ($scope in 'Personal','Shared') {
        $path=Get-RecipeMirrorPath $state $scope
        if (!$path -or ![IO.File]::Exists($path)) {continue}
        try {
            $json=[IO.File]::ReadAllText($path)
            $cache=$state["Mirror$scope"]
            if (!$cache -or $cache.Json -cne $json) {
                $cache=Read-RecipeBundle $json $scope
                $state["Mirror$scope"]=$cache
            }
            $state.AssetRevisions[$scope]=$cache.Revision
            $cache.Entries
        } catch {continue}
    }
}
function Sync-RecipeAssets($link,$state,$data,$ui) {
    if ($data.RecipeSync -ne 1 -or $data.Restricted -or $data.HubInstalling -or !$RecipeDir -or
        ($state.AssetCheck -and $state.AssetCheck -gt [datetime]::UtcNow)) {return}
    $state.AssetCheck=[datetime]::UtcNow.AddSeconds(5)
    try {$sources=@(Get-RecipeSources)} catch {return}
    foreach ($source in $sources) {
        $scope=$source.Scope
        if ($scope -eq 'Shared' -and (!$data.Team.Bound -or $data.Team.Me -cne 'center' -or $data.Team.TeamId -cne $source.Team)) {continue}
        try {
            $bundle=Get-RecipeBundle $source
            $state["Error$scope"]=''
            if ($data.AssetRevisions.$scope -ceq $bundle.Revision) {continue}
            $q=[ComsolCli.WorkspaceRequest]::new()
            $q.Action=11;$q.RemotePath=$bundle.Json
            if ($link.Queue($q)) {return}
        } catch {
            if ($state["Error$scope"] -ne $_.Exception.Message) {
                $state["Error$scope"]=$_.Exception.Message
                $ui.Notify('配方同步暂停 · '+$_.Exception.Message)
            }
        }
    }
}
