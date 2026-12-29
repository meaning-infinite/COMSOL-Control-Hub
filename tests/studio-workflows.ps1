#requires -Version 5.1
param([string]$Screens)
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
. (Join-Path $repo 'driver/CpuPlacement.ps1')
Import-CliRuntime -Desktop
$groups=@([ComsolCli.CpuGroup]@{Id=0;Count=16;Idle=12})
$ui=[ComsolCli.Terminal]::new('v4.9.0',$groups)
$ui.LoadIcon((Join-Path $repo 'assets/hub.ico'))
$ui.TransferFolder=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_wf_ui_'+[guid]::NewGuid().ToString('N'))
$ui.SetDirectories($ui.TransferFolder,$ui.TransferFolder,$ui.TransferFolder,$ui.TransferFolder)
$ui.SetSample($groups)
$ui.SetDevices(@([ComsolCli.DeviceInfo]@{Id='local';Name='本机';Online=$true}))
$flags=[Reflection.BindingFlags]'NonPublic,Instance'
$type=$ui.GetType().GetNestedType('Window','NonPublic')
$form=[Activator]::CreateInstance($type,@($ui,[Windows.Forms.Screen]::PrimaryScreen))
function Get-StudioField($name){$type.GetField($name,$flags).GetValue($form)}
function Save-StudioPreview($name){
    [Windows.Forms.Application]::DoEvents()
    $page=Get-StudioField flows
    if(!$page.Visible -or $page.Controls.Count -lt 2 -or $page.Width -lt 650){throw "Bad page $name"}
    if($Screens){
        $png=[Drawing.Bitmap]::new($form.Width,$form.Height)
        try{
            $form.DrawToBitmap($png,$form.ClientRectangle)
            $png.Save((Join-Path $Screens ('TEMP_'+$name+'.png')),[Drawing.Imaging.ImageFormat]::Png)
        }finally{$png.Dispose()}
    }
}
try {
    $form.Opacity=0
    $form.ShowInTaskbar=$false
    $form.WindowState='Normal'
    $form.FormBorderStyle='None'
    $form.ClientSize=[Drawing.Size]::new(1366,850)
    $form.Show()
    $form.Render()
    (Get-StudioField nav)[7].PerformClick()
    for($i=0;$i -lt 24;$i++){$type.GetMethod('MoveIndicator',$flags).Invoke($form,@())}
    Save-StudioPreview templates
    $file=Join-Path $repo 'docs/joint.workflow.json'
    $type.GetMethod('ImportFlow',$flags).Invoke($form,@([string]$file))
    Save-StudioPreview editor
    $form.ClientSize=[Drawing.Size]::new(1024,650)
    Save-StudioPreview narrow
    $form.ClientSize=[Drawing.Size]::new(1366,850)
    $s=[ComsolCli.Workflows.Research]::new()
    $s.binding=[ComsolCli.Workflows.Binding]::new()
    $s.binding.flow=[ComsolCli.Workflows.Flow]::Import($file)
    $s.binding.flow.name='双向入射性能研究'
    $s.round=3;$s.index=3;$s.submitted=6;$s.seconds=2570
    $s.since=[DateTime]::UtcNow.AddMinutes(-12).Ticks
    34,22,5 | ForEach-Object {$s.times.Add($_)}
    $s.summary='对比两侧入射的计算结果，判断候选结构是否值得进一步验证。'
    $s.estimate='两份关联作业 · 预计 35 分钟'
    foreach($i in 1,2){
        $j=[ComsolCli.Workflows.BatchJob]::new()
        $j.name='设备 '+$i;$j.label=@('上侧入射','下侧入射')[$i-1]
        $j.model="model$i.mph";$j.recipe='光谱导出';$j.outputs=@('data.csv')
        $j.percent=42*$i;$j.stage='求解中';$s.jobs.Add($j)
    }
    $s.history.Add('第 2 轮 · 已完成对照，保留两组候选。')
    $e=[ComsolCli.Workflows.Engine]::new($ui.TransferFolder,$s,(Get-StudioField bridge),$null)
    $type.GetMethod('MonitorFlow',$flags).Invoke($form,@($e))
    Save-StudioPreview monitor
    (Get-StudioField nav)[0].PerformClick()
    if((Get-StudioField flows).Visible){throw 'navigation'}
    Write-Output 'PASS templates, editor, small window, monitor and return'
} finally {$ui.TransferFolder=$null;$form.Dispose();$ui.Dispose()}
