#requires -Version 5.1
# Only a local center can offer a ticket. Return addresses live in memory
# for one authenticated exchange and are never stored in the team database.
function Get-CenterWorkers($hub,$c) {
    if (!$c -or $c.CenterPair) {return}
    foreach ($d in $hub.Devices.Values) {
        $t=$d.State.Frame.Team
        if (!$t.Dissolved -and $d.Link.Personal -and $d.Link.Online -and $t.Me -ceq 'center' -and $t.TeamId -ceq $c.Id) {$d}
    }
}
function New-TeamPeer($hub) {
    $id=[guid]::NewGuid().ToString('N')
    $d=Add-HubDevice $hub $id (Join-Path $hub.Folder "device-$id.pair") $false
    $d.TeamPending=$true
    $hub.Dirty=$true
    $d
}
function Start-TeamOffer($hub,$c,$cmd) {
    if (!$c -or $c.CenterPair -or $c.Revision -ne $cmd.Version -or $c.Closing) {throw '请在管理中控刷新后重试'}
    if ($hub.Offer) {
        if (!$cmd.Replace -or $cmd.Replace -cne $hub.Offer.Request -or $hub.Offer.Link.Paired -or $null -ne $hub.Offer.Link.TeamReply) {throw '上一次邀请仍有效，请等待对方使用或撤销'}
        $hub.Offer.Link.Dispose();$hub.Offer=$null
    }
    $node=$null;$targets=@()
    if ($cmd.Op -eq '邀请成员') {
        $m=$c.Members | Where-Object {$_.Id -ceq $cmd.Id -and $_.Enabled}
        if (!$m) {throw '请选择已启用的成员'}
        if ($m.Id -ceq $c.Local) {throw '本机成员已接入，无需邀请'}
        $targets=@(Get-CenterWorkers $hub $c)
        if (!$targets.Count) {throw '请先接入至少一台计算端'}
        if (@($targets | Where-Object {!$_.State.Frame.Team.TeamJoin -or !$_.State.Frame.Team.RootSelected}).Count) {throw '请先升级在线计算端并选择团队根目录'}
        $link=[ComsolCli.TerminalLink]::new($hub.Models)
    } else {
        $node=New-TeamPeer $hub
        $link=$node.Link
    }
    $link.OfferTeam($cmd.Address,$targets.Count)
    $hub.Offer=@{Link=$link;Request=$cmd.Request;Targets=$targets;Member=$cmd.Id;Team=$c.Id;Node=$node;Until=[datetime]::UtcNow.AddMinutes(3)}
}
function Start-TeamJoin($hub,$cmd) {
    if ($hub.Joining) {throw '正在加入团队'}
    $n=[ComsolCli.TerminalLink]::TeamSize($cmd.Code)
    $link=[ComsolCli.TerminalLink]::new($hub.Models)
    $nodes=@(foreach ($i in 1..$n) {New-TeamPeer $hub})
    $link.JoinTeam($cmd.Code,[ComsolCli.TerminalLink[]]$nodes.Link)
    $hub.Joining=@{Link=$link;Nodes=$nodes;Until=[datetime]::UtcNow.AddMinutes(3)}
}
function Step-TeamLinks($hub,$ui,$c) {
    $now=[datetime]::UtcNow
    $offer=$hub.Offer
    if ($offer) {
        if ($offer.Link.Paired) {
            $offer.Node.TeamPending=$false
            $hub.Offer=$null
            $ui.SetOfferResult($offer.Request,'计算端已配对，等待根目录和团队授权同步')
        } elseif ($offer.Link.TeamError -or $now -gt $offer.Until -or $offer.Team -cne $c.Id -or $c.Closing) {
            $offer.Link.Dispose();$hub.Offer=$null;$ui.SetOfferResult($offer.Request,'邀请已结束，请重新生成')
        } elseif ($null -ne $offer.Link.TeamReply) {
            $member=$c.Members | Where-Object {$_.Id -ceq $offer.Member -and $_.Enabled}
            $hub.Offer=$null
            if (!$member) {$offer.Link.Dispose();$ui.SetOfferResult($offer.Request,'该成员已停用');return}
            $codes=$offer.Link.TeamReply
            $offer.Link.Dispose()
            for ($i=0;$i -lt $offer.Targets.Count;$i++) {
                $d=$offer.Targets[$i]
                $d.JoinRequest=@{Member=$member.Id;Code=$codes[$i];Until=$now.AddMinutes(2)}
            }
            $ui.SetOfferResult($offer.Request,"已接受 $($member.Name) 的加入请求，正在直连 $($codes.Count) 台计算端")
        }
    }
    if ($hub.Joining) {
        $join=$hub.Joining
        $live=@($join.Nodes | Where-Object {$_.Link.Online -and $_.State.Frame.Team.Bound}).Count
        if ($live -eq $join.Nodes.Count -or $join.Link.TeamError -or $now -gt $join.Until) {
            foreach ($d in $join.Nodes) {if (!$d.Link.Paired){$d.Link.Dispose()}else{$d.TeamPending=$false}}
            $join.Link.Dispose();$hub.Joining=$null
            $ui.Notify("已连接 $live / $($join.Nodes.Count) 台团队计算端"+$(if($live -ne $join.Nodes.Count){'，请检查网络、邀请有效期和设备授权'}))
        }
    }
    foreach ($d in $hub.Devices.Values) {
        if ($d.JoinRequest) {
            $r=$d.JoinRequest
            if ($now -ge $r.Until -or $c.Closing) {$d.JoinRequest=$null;$ui.Notify("$($d.Name) 未能完成成员接入");continue}
            if ($d.Link.Online -and $d.State.Frame.Team.TeamId -ceq $c.Id -and $d.State.Frame.Team.Me -ceq 'center' -and $r.Member -cin $d.State.Frame.Team.Members.Id) {
                try {
                    Send-TeamAction $d @{Op='接收成员';Id=$c.Id;Member=$r.Member;Code=$r.Code}
                    $d.JoinRequest=$null
                } catch {continue}
            }
        }
        if (!$d.Enroll) {continue}
        $e=$d.Enroll
        if ($d.Link.TeamError -or $now -gt $e.Until) {
            $d.Enroll=$null
            if ($e.Request -and $hub.WorkerEnrollment.Request -eq $e.Request) {
                $ui.SetWorkerStatus($e.Request,'error','连接失败，请检查网络或重新生成邀请')
                $hub.WorkerEnrollment=$null
                if (!$d.Link.Paired) {$d.Link.Dispose()}
                continue
            }
            $ui.Notify('连接失败，请检查邀请有效期、网络和防火墙');continue
        }
        if (!$d.Link.Paired) {continue}
        $d.Enroll=$null;$d.TeamPending=$false
        if ($e.Root) {
            $c=New-TeamProfile $e.Name '本机负责人' $d.Link.Workspace $e.Root
            $c.Host=$c.Name;Save-Team $c '已选择计算端根目录'
        } elseif ($c.Authority -and $c.Authority -ceq $e.Team -and !$c.Dissolved) {
            $member=$c.Members | Where-Object {$_.Id -ceq $e.Member -and $_.Enabled}
            if (!$member) {continue}
            $label=$member.Name
            $n=1
            while ($label -in $c.Bindings.Name) {$n++;$label="控制端 $n"}
            $script:TeamPairs=@(@{Id=$d.Link.Workspace})
            Invoke-TeamAction $c (Get-TeamActor $c '') @{Op='绑定';Version=$c.Revision;Pair=$d.Link.Workspace;Member=$member.Id;Name=$label;Mask=7;Agent=0}
        }
    }
    # Remove only transient unpaired listeners. Saved profiles are not removed.
    foreach ($d in @($hub.Devices.Values | Where-Object {$_.TeamPending -and !$_.Link.Paired -and ($_.Link.TeamError -or $_.Link.Stopped)})) {
        $d.Link.Dispose()
        Reset-HubConnection $hub $d $ui
    }
    if ($script:IncomingTeamLink -and $c.CenterPair) {
        $inbound=$script:IncomingTeamLink;$script:IncomingTeamLink=$null
        if ($c.Authority -and $c.Authority -ceq $inbound.Id -and !$c.Dissolved) {
            $d=New-TeamPeer $hub
            $d.Link.AcceptNode($inbound.Code)
            $d.Enroll=@{Team=$c.Authority;Member=$inbound.Member;Until=$now.AddMinutes(2)}
        }
    }
}
function Request-TeamUpdates($hub,$c,$ui) {
    $workers=@(Get-CenterWorkers $hub $c)
    if (!$workers.Count) {throw '没有在线且受本中控管理的计算端'}
    $sent=0
    foreach ($d in $workers) {
        $q=[ComsolCli.WorkspaceRequest]::new();$q.Action=6;$q.Agent=$true
        if (!$d.State.AgentDone -and !$d.State.BatchUpdate -and ($d.State.Frame.AgentMask -band 16) -and $d.Link.Queue($q)) {
            $sent++;$d.State.BatchUpdate=$q
        }
    }
    $ui.Notify("已请求 $sent / $($workers.Count) 台在线计算端更新。未发送的设备请检查更新授权或稍后重试。")
}
function Remove-TeamCenter($c) {
    $old=$script:TeamDb.Read('config')
    $check=$old | ConvertFrom-Json
    if (!$check -or $check.Id -cne $c.Id -or $check.Revision -ne $c.Revision) {throw '团队配置已变化'}
    $script:TeamDb.Write('config',$old,'',"解散团队  $($c.Name)")
}
function Step-TeamClosing($hub,$ui,$c) {
    if (!$c.Closing -or $c.CenterPair) {return}
    $pending=@(foreach ($id in $c.Closing) {
        $d=$hub.Devices[$id]
        if ($d.State.ClosedTeam -ceq $c.Id -or ($d.State.Frame.Team.Dissolved -and $d.State.Frame.Team.TeamId -ceq $c.Id -and $d.State.Frame.Team.Me -ceq "center")) {continue}
        if ($d.Link.Online -and $d.State.Frame.Team.Me -ceq 'center' -and $d.State.Frame.Team.TeamId -ceq $c.Id) {
            try {Send-TeamAction $d @{Op='解散';Id=$c.Id}}catch{}
        }
        $id
    })
    if (!$pending.Count) {Remove-TeamCenter $c;$ui.Notify('已解散团队，作业、配对和文件均已保留')}
}
