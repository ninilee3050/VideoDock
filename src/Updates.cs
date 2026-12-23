using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public partial class DockApp {
    static readonly string[] Groups={"yt","deno","ff"};
    static readonly Dictionary<string,string> Suffix=new Dictionary<string,string>{
        {"yt-dlp","Yt"},{"deno","Deno"},{"ffmpeg","Ffmpeg"},{"ffprobe","Ffprobe"}};
    readonly Dictionary<string,Package> available=new Dictionary<string,Package>();
    readonly Dictionary<string,Exception> errors=new Dictionary<string,Exception>();
    bool checking,syncChannel;
    bool Nightly{get{return Combo("Channel").SelectedIndex==1;}}
    bool CurrentNightly{get{return engine.Version.Split('.').Length==4;}}
    void BindUpdates(){
        Btn("Updates").Click+=delegate{Panel(true);};
        Btn("Back").Click+=delegate{Panel(false);};
        Btn("CheckVersions").Click+=delegate{CheckAll();};
        Btn("Restore").Click+=delegate{ChangeTools(null,true);};
        Btn("UpdateAll").Click+=delegate{ChangeTools(null,false);};
        foreach(var tool in Engine.Ids){
            string id=tool;
            Btn("Apply"+Suffix[id]).Click+=delegate{ChangeTools(id,false);};
        }
        foreach(var key in new[]{"Pair","Backup"}){
            Check(key).Checked+=delegate{SaveSettings();if(ready)Paint();};
            Check(key).Unchecked+=delegate{SaveSettings();if(ready)Paint();};
        }
        Combo("Channel").SelectionChanged+=delegate{
            if(!ready||syncChannel)return;
            available.Remove("yt");errors.Remove("yt");Paint();
            Report("채널을 선택했습니다. 버전 확인 또는 업데이트를 눌러 주세요.");
        };
    }
    void Panel(bool visible){
        if(updating)return;
        Find<DockPanel>("Page").IsEnabled=!visible;Show("Overlay",visible);
        if(visible){
            Find<ScrollViewer>("UpdateScroll").ScrollToTop();
            Paint();Btn("Back").Focus();
        }else{
            // A preview of a different channel is not a persisted channel switch.
            if(!checking && CurrentNightly!=Nightly){
                SyncChannel();Paint();
                Report("채널 변경은 yt-dlp를 설치할 때 적용됩니다.");
            }
            Btn("Updates").Focus();
        }
    }
    void SyncChannel(){
        syncChannel=true;
        Combo("Channel").SelectedIndex=CurrentNightly?1:0;
        syncChannel=false;
        if(available.ContainsKey("yt") && available["yt"].Nightly!=Nightly)available.Remove("yt");
    }
    void RefreshVersion(){
        Txt("Version").Text="yt-dlp  "+engine.Version;
        SyncChannel();Paint();
        Report("버전 확인을 누르면 네 도구의 최신 배포 버전을 확인합니다.");
    }
    bool Needs(string id){
        Package p;if(!available.TryGetValue(Engine.Group(id),out p))return false;
        if(id=="yt-dlp" && p.Nightly!=CurrentNightly)return true;
        Version a,b;
        return Version.TryParse(p.Version,out a)&&Version.TryParse(engine.Versions[id],out b)&&a.CompareTo(b)>0;
    }
    void Paint(){
        bool enabled=!checking && !updating && !engine.Blocked;
        int count=0;
        foreach(string id in Engine.Ids){
            string group=Engine.Group(id),s=Suffix[id];Package p;Exception error;
            bool known=available.TryGetValue(group,out p),failed=errors.TryGetValue(group,out error);
            bool change=known && Needs(id);
            if(change)count++;
            bool pair=group=="ff" && On("Pair");
            bool switchChannel=id=="yt-dlp" && CurrentNightly!=Nightly;
            Txt("Installed"+s).Text=engine.Versions[id];
            Txt("Latest"+s).Text=checking?"…":known?p.Version:"—";
            var label=Txt("State"+s);
            label.Text=checking?"확인 중":failed?"확인 실패":!known?"미확인":switchChannel?"채널 변경":change?"새 버전":p.Version==engine.Versions[id]?"최신":"설치판 우선";
            label.Foreground=checking?Brushes.SlateGray:failed?Brushes.Firebrick:change?(Brush)W.FindResource("blue"):known?Brushes.SeaGreen:Brushes.SlateGray;
            label.ToolTip=failed?error.Message:null;
            var button=Btn("Apply"+s);
            button.Content=switchChannel?"채널 변경":pair?"함께 설치":"업데이트";
            button.IsEnabled=enabled && (!known || change || (pair && (Needs("ffmpeg")||Needs("ffprobe"))));
            button.ToolTip=pair?"FFmpeg와 FFprobe를 같은 배포본에서 설치합니다.":id+"의 공식 배포 버전을 확인하고 설치합니다.";
        }
        Txt("ChannelNote").Text=Nightly?"최근 수정이 빠르게 반영되며 불안정할 수 있습니다.":"평소 사용에는 안정판을 권장합니다.";
        Btn("Back").IsEnabled=!updating;
        Btn("CheckVersions").IsEnabled=enabled;
        Btn("UpdateAll").IsEnabled=enabled && (count>0||available.Count<3);
        Btn("Restore").IsEnabled=enabled && engine.HasBackup;
        Check("Pair").IsEnabled=Check("Backup").IsEnabled=Check("Auto").IsEnabled=!updating;
        Combo("Channel").IsEnabled=enabled;
        string info=engine.HasBackup?"복구 가능  ·  "+engine.BackupText:"아직 복구할 백업이 없습니다.";
        if(!On("Backup"))info="백업 유지가 꺼져 있습니다. 다음 설치가 끝나면 수동 복구용 백업이 남지 않습니다.";
        Txt("BackupNote").Text=info;
        Btn("Restore").ToolTip=engine.HasBackup?engine.BackupText:"설치 전 백업이 있을 때 복구할 수 있습니다.";
        Txt("UpdateLabel").Text=count>0?"업데이트  "+count:"업데이트";
        Btn("Updates").ToolTip=checking?"도구 버전 확인 중…":errors.Count!=0?"일부 버전 확인 실패":count>0?count+"개 도구에 새 버전이 있습니다.":"도구 업데이트 관리";
        Show("UpdateProgress",checking||updating);
    }
    void Report(string text,bool error=false){
        var note=Txt("UpdateNote");note.Text=text;note.ToolTip=text;
        note.Foreground=error?Brushes.Firebrick:(Brush)W.FindResource("blue");
        var bar=Find<ProgressBar>("UpdateProgress");
        var match=Regex.Match(text,@"(\d+)%$");
        bar.IsIndeterminate=!match.Success;
        if(match.Success)bar.Value=Double.Parse(match.Groups[1].Value);
    }
    class Lookup {
        public string Group; public Exception Error; public Package Value;
    }
    async Task LookupVersions(string[] groups){
        bool nightly=Nightly;
        var checks=groups.Select(g=>Task.Run(()=>{
            try{return new Lookup{Group=g,Value=Releases.Latest(g,nightly)};}
            catch(Exception ex){return new Lookup{Group=g,Error=ex};}
        })).ToArray();
        var result=await Task.WhenAll(checks);
        foreach(var item in result){
            available.Remove(item.Group);errors.Remove(item.Group);
            if(item.Value==null)errors[item.Group]=item.Error;else available[item.Group]=item.Value;
        }
    }
    async void CheckAll(){
        if(checking || updating || !ready)return;
        checking=true;Paint();Report("GitHub에서 최신 버전을 확인하고 있습니다…");
        try{
            await LookupVersions(Groups);
            int count=Engine.Ids.Count(Needs);
            if(errors.Count>0){
                reports.Write("도구 버전 확인","VERSION_LOOKUP",errors.Values.First(),
                    counters:"실패한 항목  "+String.Join(", ",Engine.Ids.Where(id=>errors.ContainsKey(Engine.Group(id)))));
                Report("일부 도구 확인 실패  ·  "+errors.Values.First().Message,true);
            }
            else Report(count==0?"모든 도구가 최신 상태입니다.":"업데이트 가능한 도구가 "+count+"개 있습니다. 원하는 항목이나 전체 업데이트를 선택하세요.");
        }catch(Exception ex){reports.Write("도구 버전 확인","VERSION_LOOKUP",ex);Report(ex.Message,true);}
        finally{
            checking=false;
            if(!Find<Grid>("Overlay").IsVisible && CurrentNightly!=Nightly)SyncChannel();
            Paint();
        }
    }
    async void ChangeTools(string id,bool restore){
        if(updating||checking||Running>0||!ready||engine.Blocked||previewProcess!=null)return;
        updating=true;Paint();
        var progress=new Progress<string>(message=>{if(updating)Report(message);});
        Action<string> report=s=>((IProgress<string>)progress).Report(s);
        try{
            if(restore){
                Report("저장된 이전 버전 확인 중…");
                await Task.Run(()=>engine.Restore(report));
                RefreshVersion();Report("직전 업데이트에 포함된 도구를 복구하고 실행을 확인했습니다.");
                return;
            }
            bool keep=On("Backup");
            string[] requested=id==null?Engine.Ids:Engine.Group(id)=="ff"&&On("Pair")?new[]{"ffmpeg","ffprobe"}:new[]{id};
            var groups=requested.Select(Engine.Group).Distinct().ToArray();
            Report("설치할 공식 배포 버전과 SHA-256 확인 중…");
            await LookupVersions(groups);
            foreach(var group in groups)if(errors.ContainsKey(group))throw new InvalidOperationException(errors[group].Message+" 변경된 파일이 없습니다.",errors[group]);
            var ids=requested.Where(Needs).ToArray();
            if(ids.Length==0){Report("선택한 도구는 이미 최신 상태입니다.");return;}
            var packages=groups.Select(g=>available[g]).ToArray();
            Paint();Report("배포 파일을 받는 중입니다…");
            await Task.Run(()=>engine.Update(ids,packages,keep,report));
            RefreshVersion();
            Report(String.Join(", ",ids)+" 업데이트 및 실행 검사 완료.");
        }catch(Exception ex){
            reports.Write(restore?"도구 복구":"도구 업데이트",restore?"TOOLS_RESTORE":"TOOLS_UPDATE",ex,
                counters:restore?null:"선택  "+(id??"전체")+" · "+(Nightly?"Nightly":"Stable")+" · FFmpeg 묶음 "+(On("Pair")?"켬":"끔"));
            Report(ex.Message,true);
        }
        finally{
            updating=false;Paint();
            if(engine.Blocked){
                ready=false;Btn("Add").IsEnabled=Btn("Preview").IsEnabled=false;Refresh();
                Txt("GoText").Text="다시 준비하기";
                Status("사용 중인 도구를 닫고 다시 준비하기를 누르세요.",true);
            }
        }
    }
}
