#requires -Version 5.1
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/RecipeAssets.ps1')
function Check($ok,$title) {if (!$ok) {throw $title};"PASS $title"}
function Denied($action,$title) {
    $failed=$false
    try {& $action} catch {$failed=$true}
    Check $failed $title
}
$StateDir=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_recipes_'+[guid]::NewGuid().ToString('N'))
try {
    $RecipeDir=Join-Path $StateDir 'local'
    $dir=[IO.Directory]::CreateDirectory((Join-Path $RecipeDir '个人同步'))
    Copy-Item -Path (Join-Path $repo 'recipes/*.psd1') -Destination $dir.FullName
    $source=Get-RecipeSources
    $bundle=Get-RecipeBundle $source
    $ScriptDir=$repo
    $BuiltinRecipeDir=Join-Path $repo 'recipes'
    $tokens=$errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $repo 'cli.ps1'),[ref]$tokens,[ref]$errors)
    foreach ($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in 'Get-Recipes','Read-RecipeData'},$false)) {
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    Check (@(Get-Recipes | Where-Object Digest).Count -eq $bundle.Entries.Count) 'local selection and CLI'
    Check (!@(Get-Recipes -RemoteCatalog | Where-Object Digest).Count) 'local source not directly exposed'
    Set-Item Function:Get-Recipes -Value {}
    Check ($bundle.Entries.Count -ge 6 -and $bundle.Revision -ceq (Get-RecipeBundle $source).Revision) 'packaged recipes and stable revision'
    $a=@{Key='a'*32};$b=@{Key='b'*32}
    Save-RecipeMirror $a $bundle.Json
    Check (@(Get-WorkspaceRecipes $a).Count -eq $bundle.Entries.Count -and !@(Get-WorkspaceRecipes $b).Count) 'personal isolation'
    $team='c'*32
    $shared=Get-RecipeBundle @{Scope='Shared';Team=$team;Folder=$dir.FullName}
    Denied {Save-RecipeMirror $a $shared.Json} 'no team publication in personal mode'
    $script:TeamManaged=$true
    $a.Team=$b.Team=@{Authority=$team;CenterPair=$a.Key;RootSelected=$true}
    $a.Actor=@{Id='center';Role='管理员'}
    $b.Actor=@{Id='e'*32;Role='管理员'}
    Denied {Save-RecipeMirror $b $shared.Json} 'only authenticated center publishes'
    Denied {Save-RecipeMirror $a ($shared.Json.Replace($team,('d'*32)))} 'wrong team rejected'
    Save-RecipeMirror $a $shared.Json
    Save-RecipeMirror $b $bundle.Json
    Check (@(Get-WorkspaceRecipes $b).Count -eq 2*$bundle.Entries.Count) 'same name in two scopes'
    $b.Actor.Id='f'*32
    Check (@(Get-WorkspaceRecipes $b).Count -eq $bundle.Entries.Count) 'rebinding hides personal assets'
    $bad=$shared.Json.Replace($shared.Entries[0].Leaf,'../wrong')
    Denied {Save-RecipeMirror $a $bad} 'invalid name rejected'
    Denied {ConvertFrom-RecipeAsset ([Text.Encoding]::UTF8.GetBytes('@{NameTemplate="bad"; Use=$(Get-Date)}'))} 'no commands in assets'
    Check (@(Get-WorkspaceRecipes $b).Count -eq $bundle.Entries.Count) 'last good mirror intact'
    $empty=[IO.Directory]::CreateDirectory((Join-Path $StateDir 'empty'))
    Save-RecipeMirror $a (Get-RecipeBundle @{Scope='Shared';Team=$team;Folder=$empty.FullName}).Json
    Check (!@(Get-WorkspaceRecipes $b).Count) 'withdraw shared recipes'
} finally {
    if ([IO.Path]::GetDirectoryName($StateDir) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($StateDir) -match '^TEMP_recipes_[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $StateDir -Recurse -Force
    }
}
