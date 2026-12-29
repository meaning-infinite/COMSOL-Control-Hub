#requires -Version 5.1
$ErrorActionPreference='Stop'
$repo=Split-Path -Parent $PSScriptRoot
$src="using System;using System.IO;using System.Threading;using System.Text;using System.Diagnostics;"+[Environment]::NewLine
foreach($part in 'Workflow','WorkflowAgents','WorkflowHub','WorkflowEngine') {
    $src+=[IO.File]::ReadAllText((Join-Path $repo "driver/$part.cs"))+[Environment]::NewLine
}
$src+=@'
namespace HubTests {
using ComsolCli.Workflows;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
public sealed class Fixture:IAgentProvider {
    readonly string root,scenario;
    readonly List<string> issued=new List<string>();
    int calls,downloads,submits;
    bool disconnected;
    public Fixture(string path,string name){root=path;scenario=name;}
    public void Interrupt(){}
    public string Detect(){return "simulation";}
    public string Send(string cwd,string session,string prompt,Action<string> remember){
        Data.Check(session==(calls==0?"":"session-1"),"wrong session");
        remember("session-1");calls++;
        string req=Regex.Match(prompt,"request 必须为 ([a-f0-9]{32})").Groups[1].Value;
        Data.Check(req.Length==32,"request");
        if(scenario=="ask" && calls==1)return Data.Encode(new{action="ASK",request=req,summary="请说明限制"});
        if(calls>1 && scenario!="ask")Data.Check(Directory.GetFiles(Path.Combine(cwd,"results"),"*.csv",SearchOption.AllDirectories).Length==downloads,"incomplete");
        if(calls==3 || scenario=="ask")return Data.Encode(new{action="DONE",request=req,summary="研究结束"});
        int count=scenario=="joint" || scenario=="partial"?2:1;
        var batch=Enumerable.Range(0,count).Select(i=>{
            string name="model"+calls+"_"+i+".mph";
            File.WriteAllText(Path.Combine(cwd,name),"SIMULATION ONLY "+name);
            return new{model=name,label=name,recipe="recipe1",outputs=new[]{i==1?"*.csv":"out.csv"}};
        }).ToArray();
        return Data.Encode(new{request=req,action="READY",summary="比较",jobs=batch,estimate="模拟"});
    }
    static string Peer=new string('a',32);
    public string Reply(string json){
        var msg=Data.Read(json);var args=msg.Child("params");string device=args.Text("device");if(device=="")device="local";
        var cpu=new{status="ok",groups=new[]{new{id=0,idle_cores=20}}};
        switch(msg.Text("tool")){
        case "list_devices":return Data.Encode(new{devices=new[]{new{device=Peer,name="计算端",status="ready",can_submit=true,can_upload=true,can_download=true,queued_jobs=0,cpu=cpu}}});
        case "get_workspace":
            return Data.Encode(new{device=device,cpu=cpu,recipes=new[]{"recipe1"},models=Directory.GetFiles(Path.Combine(root,"models"),"*.mph").Select(x=>new{id=Data.Hash(x),name=Path.GetFileName(x),source="local"})});
        case "submit_job":
            submits++;
            Data.Check(!issued.Contains(args.Text("model")),"duplicate");
            issued.Add(args.Text("model"));
            if(scenario=="lost")throw new IOException("lost reply");
            return Data.Encode(new{job=issued.Last(),submitted=true});
        case "get_jobs":
            if(scenario=="disconnect" && !disconnected){disconnected=true;throw new IOException();}
            return Data.Encode(new{device=device,jobs=issued.Select((x,i)=>new{id=x,status=scenario=="partial" && i==0?"failed":"done",stage="导出完成",percent=100})});
        case "download_results":
            downloads++;
            string job=args.Text("job");string folder=Directory.CreateDirectory(Path.Combine(root,job)).FullName;
            File.WriteAllText(Path.Combine(folder,"out.csv"),"1,2");
            Hub.Folders[device+"|"+job]=folder;
            return Data.Encode(new{job=job,collected=true});
        }
        throw new Exception("unexpected call");
    }
    static void Await(Engine e,string status){
        for(int i=0;i<220;i++){if(e.View.status==status)return;Thread.Sleep(50);}
        throw new Exception("expected "+status+" got "+Data.Encode(e.View));
    }
    public void Run(string repo){
        bool joint=scenario=="joint" || scenario=="partial";
        Flow f=Flow.Import(Path.Combine(repo,"docs",joint?"joint.workflow.json":"single.workflow.json"));
        var s=new Research{binding=new Binding{project=root,flow=f,devices=new[]{"local",Peer},automatic=scenario!="manual"}};
        var hub=new Hub(repo,Directory.CreateDirectory(Path.Combine(root,"models")).FullName){Exchange=Reply};
        if(scenario=="limit")s.binding.rounds=1;
        if(scenario=="pause")s.binding.flow.steps[0].pause=true;
        var e=new Engine(root,s,hub,this);e.Start();
        if(scenario=="limit"){
            Await(e,"达到上限");Data.Check(submits==1 && calls==2 && downloads==1,"limit");
            e.Command("stop");Await(e,"已停止");return;
        }
        if(scenario=="pause"){
            Await(e,"等待确认");Data.Check(submits==0,"gate not applied");e.Command("after");e.Command("resume");
            Await(e,"已暂停");Data.Check(e.View.round==2 && submits==1 && downloads==1,"round pause");
            e.Command("resume");Await(e,"等待确认");e.Command("resume");
        }
        if(scenario=="manual"){
            Await(e,"等待审核");Data.Check(submits==0,"premature submission");e.Command("resume");
            for(int i=0;i<120 && (e.View.round<2 || e.View.status!="等待审核");i++)Thread.Sleep(50);
            Data.Check(e.View.round==2 && submits==1,"approval reused");e.Command("resume");
        }
        if(scenario=="ask"){Await(e,"等待回答");e.Command("note:只看对照");e.Command("resume");}
        if(scenario=="lost" || scenario=="partial"){
            Await(e,scenario=="lost"?"待核实":"部分失败");
            if(scenario=="lost"){
                e.Command("resume");Thread.Sleep(250);Data.Check(submits==1 && e.View.status=="待核实","repeated");
                e.Command("exit");Thread.Sleep(250);
                e=new Engine(root,Data.Decode<Research>(File.ReadAllText(Path.Combine(e.Folder,"state.json"))),hub,this);
                e.Start();Await(e,"待核实");Thread.Sleep(250);Data.Check(submits==1,"restart repeated");
            }else Data.Check(downloads==1 && calls==1,"partial results not retained");
            e.Command("stop");Await(e,"已停止");return;
        }
        Await(e,"已结束");
        Data.Check(calls==(scenario=="ask"?2:3) && downloads==submits && submits==(joint?4:scenario=="ask"?0:2),"counts");
        if(joint)Data.Check(e.View.jobs.Select(j=>j.device).Distinct().Count()==2,"single target");
    }
    public static void Protocols(){
        for(int i=0;i<2;i++){
            string sid=i==0?"":"session-1";
            string dsh="{\"type\":\"session\",\"sessionId\":\"session-1\"}\n{\"type\":\"final\",\"reason\":{\"kind\":\"completed\"},\"sessionId\":\"session-1\",\"text\":\"ok\"}";
            Data.Check(DesktopAgent.Dsh(new StringReader(dsh),sid,x=>{})=="ok","dsh");
            string reply="{\"id\":1,\"result\":{}}\n{\"id\":2,\"result\":{\"thread\":{\"id\":\"session-1\"}}}\n{\"id\":3,\"result\":{\"turn\":{\"id\":\"t\"}}}\n{\"method\":\"item/completed\",\"params\":{\"threadId\":\"session-1\",\"turnId\":\"t\",\"item\":{\"type\":\"agentMessage\",\"text\":\"ok\"}}}\n{\"method\":\"turn/completed\",\"params\":{\"threadId\":\"session-1\",\"turn\":{\"id\":\"t\",\"status\":\"completed\"}}}";
            var writer=new StringWriter();
            Data.Check(DesktopAgent.Codex(writer,new StringReader(reply),"temp",sid,"prompt",x=>{})=="ok" && writer.ToString().Contains(i==0?"thread/start":"thread/resume"),"codex");
        }
        try{Decision.Parse("{\"request\":\"old\",\"action\":\"DONE\",\"summary\":\"wrong\"}","new","joint");throw new Exception("stale");}catch(InvalidDataException){}
    }
}
}
'@
Add-Type -TypeDefinition $src -ReferencedAssemblies 'System.dll','System.Core.dll','System.Web.Extensions.dll'
[HubTests.Fixture]::Protocols()
Write-Output 'PASS Codex/DSH simulated start, resume and stale request rejection'
$temp=Join-Path ([IO.Path]::GetTempPath()) ('TEMP_workflow_'+[guid]::NewGuid().ToString('N'))
try {
    foreach($scenario in 'joint','manual','lost','partial','ask','disconnect','limit','pause'){
        $path=[IO.Directory]::CreateDirectory((Join-Path $temp $scenario)).FullName
        [HubTests.Fixture]::new($path,$scenario).Run($repo)
        Write-Output ("PASS "+$scenario)
    }
} finally {
    if ((Split-Path -Leaf $temp) -match '^TEMP_workflow_[0-9a-f]{32}$' -and [IO.Path]::GetDirectoryName($temp) -eq [IO.Path]::GetTempPath().TrimEnd('\')) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
