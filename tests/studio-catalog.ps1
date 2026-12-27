#requires -Version 5.1
# Hidden WinForms with private, inert text fixtures. Never starts a solver.
$ErrorActionPreference='Stop'
$ScriptDir=Split-Path -Parent $PSScriptRoot
$tokens=$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $ScriptDir 'cli.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
foreach($fn in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$false)){
    . ([scriptblock]::Create($fn.Extent.Text))
}
. (Join-Path $ScriptDir 'driver/ModelArchive.ps1')
. (Join-Path $ScriptDir 'driver/ConsoleUi.ps1')
. (Join-Path $ScriptDir 'driver/CpuPlacement.ps1')
Import-CliRuntime -Desktop
$temp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$Root=Join-Path $temp ('TEMP_studio_catalog_'+[guid]::NewGuid().ToString('N'))
$Models=Join-Path $Root 'models'
$RecipeDir=Join-Path $Root 'recipes'
$BuiltinRecipeDir=Join-Path $Root 'builtin'
function Check($ok,$message) { if(!$ok){throw $message}; "PASS $message" }
try {
    foreach($dir in $Models,$BuiltinRecipeDir){[void][IO.Directory]::CreateDirectory($dir)}
    [IO.File]::WriteAllText((Join-Path $BuiltinRecipeDir 'Default.psd1'),'@{Name="builtin"}')
    [IO.File]::WriteAllText((Join-Path $Root 'Default.psd1'),'@{Name="user"}')
    [IO.File]::WriteAllText((Join-Path $Models 'A.mph'),'123')
    [IO.File]::WriteAllText((Join-Path $Models 'B.mph'),'1')
    [IO.File]::WriteAllText((Join-Path $Root 'C.mph'),'12')
    $ui=[ComsolCli.Terminal]::new('test',@([ComsolCli.CpuGroup]@{Id=0;Count=8}))
    $ui.SetDirectories($Root,$Models,$Root,$RecipeDir)
    $ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='local';Online=$true}))
    $catalog=Get-TerminalCatalog $Models
    Set-TerminalCatalog $ui $catalog
    $type=$ui.GetType().GetNestedType('Window','NonPublic')
    $form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
    $form.Opacity=0
    $form.ShowInTaskbar=$false
    $form.Show()
    $form.Render()
    $picks=$type.GetField('picks','Instance,NonPublic').GetValue($form)
    $add=$type.GetMethod('AddShortcut',[Reflection.BindingFlags]'Static,NonPublic')
    $add.Invoke($null,[string[]]@($Models,(Join-Path $Root 'C.mph')))
    $add.Invoke($null,[string[]]@($RecipeDir,(Join-Path $Root 'Default.psd1')))
    Check ([IO.File]::Exists((Join-Path $Models 'C.lnk')) -and [IO.File]::Exists((Join-Path $RecipeDir 'Default.lnk'))) 'links have clean names'
    Sync-TerminalArchive $ui $catalog
    $form.Render()
    $p=$picks[0]
    Check ($p.RowCount -eq 3 -and $p.Data.Files[2].Bytes -eq 2 -and $p.Data.Files[2].Modified -gt 0) 'refresh reads target metadata'
    Check ((Get-Recipes).Data.Name -eq 'user' -and $picks[1].Data.Count -eq 0) 'same-name user recipe replaces default without inheriting its selection'
    $picks[1].Choose.Invoke(0,$false,$false)
    $p.SortBy(2)
    Check (($p.Order -join ',') -eq '1,2,0') 'numeric size order'
    $p.SortBy(2)
    Check (($p.Order -join ',') -eq '0,2,1') 'reverse numeric order'
    $p.Choose.Invoke(2,$false,$false)
    $p.Choose.Invoke(1,$false,$true)
    Check (($p.Data.Selected() -join ',') -eq '1,2') 'Shift selects the visible range'
    $p.Choose.Invoke(2,$true,$false)
    Check (($p.Data.Selected() -join ',') -eq '1') 'Ctrl toggles one model'
    $p.Choose.Invoke(1,$false,$false)
    $key=[Windows.Forms.Message]::Create($p.Handle,256,[IntPtr]38,[IntPtr]::Zero)
    Check ($p.PreProcessMessage([ref]$key) -and ($p.Data.Selected() -join ',') -eq '2') 'focused grid navigates in display order'
    $p.Choose.Invoke(1,$false,$false)
    $p.AutoResizeColumn(0,[Windows.Forms.DataGridViewAutoSizeColumnMode]::AllCells)
    $p.Columns[0].Width=195
    $form.Width+=20
    Check ($p.Columns[0].Width -eq 195) 'manual column width survives layout'
    [IO.File]::WriteAllText((Join-Path $Models '000.mph'),'ahead')
    Sync-TerminalArchive $ui $catalog
    $form.Render()
    $key=[Windows.Forms.Message]::Create($p.Handle,256,[IntPtr]13,[IntPtr]::Zero)
    [void]$p.PreProcessMessage([ref]$key)
    $request=$ui.Next(100)
    Check ($request.Kind -eq 'Submit' -and $request.Models.Length -eq 1 -and $catalog.Source[$request.Models[0]].Name -eq 'B.mph') 'sorted selection survives insertion'
    [IO.File]::WriteAllText((Join-Path $Models '001.mph'),'queued')
    Sync-TerminalArchive $ui $catalog
    Check ($catalog.Source.Count -eq 4) 'queued command pins the file mapping'
} finally {
    if($form){$form.Dispose()}
    if($ui){$ui.Dispose()}
    if([IO.Path]::GetDirectoryName($Root) -eq $temp -and [IO.Path]::GetFileName($Root) -like 'TEMP_studio_catalog_*'){
        Remove-Item -LiteralPath $Root -Recurse -Force
    }
}
