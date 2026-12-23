using System;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

public class Record {
    public string Title{get;set;}
    public string FileName{get;set;}
    [ScriptIgnore] public string Name{get{return Path.GetFileName(FileName);}}
    public string When{get;set;}
    public string Source, Profile, Key;
    public string[] Files;
    public bool Exists(){return File.Exists(FileName) && (Files==null || Files.All(File.Exists));}
}
class Output {
    public string Title, Key, Path;
    public string[] Subs=new string[0],Thumbs=new string[0];
}
class Job : INotifyPropertyChanged {
    public Options O;
    public string Url, Profile, Source, Fingerprint;
    public string Title{get;set;}
    public string Info{get;set;}
    public string Spec{get;set;}
    public double Value{get;set;}
    public bool Indeterminate{get;set;}
    public string State="대기";
    public bool Partial,SubtitleLimited;
    public string Badge{get{return Running && !Indeterminate ? Value.ToString("0")+"%" : State=="완료" && Partial?"일부 저장":State;}}
    public string ActionText{get{return Running?"중지":State=="대기"?"시작":State=="완료"?"폴더 열기":"다시 시도";}}
    public bool Running{get{return State=="진행 중" || State=="중지 중" || State=="마무리";}}
    public Brush Ink{get{return State=="완료"?(Partial?Brushes.SaddleBrown:Brushes.SeaGreen):State=="실패"?Brushes.Firebrick:Running?Brushes.RoyalBlue:Brushes.SlateGray;}}
    public Visibility Live{get{return Running?Visibility.Visible:Visibility.Collapsed;}}
    public Visibility Idle{get{return !Running?Visibility.Visible:Visibility.Collapsed;}}
    public Process Process;
    public bool Stopping, Error;
    public List<string> Log=new List<string>();
    public List<Output> Items=new List<Output>();
    public Output Current;
    public string Result;
    public event PropertyChangedEventHandler PropertyChanged;
    public void Change(){if(PropertyChanged!=null)PropertyChanged(this,new PropertyChangedEventArgs(""));}
    public void Note(string s){if(Log.Count>500)Log.RemoveRange(0,100);Log.Add(s);}
    public void Reset(){
        State="진행 중";Info="영상 정보 확인 중…";Indeterminate=true;Value=0;Current=null;Result=null;
        Stopping=Error=Partial=SubtitleLimited=false;Items.Clear();Log.Clear();Change();
    }
    static bool Limited(string line){
        return Regex.IsMatch(line,@"\bHTTP(?: Error| status(?: code)?)?[: ]+429\b|\bToo Many Requests\b",RegexOptions.IgnoreCase);
    }
    static bool SubtitleLimit(string line){
        return (line.StartsWith("WARNING:") || line.StartsWith("ERROR:")) &&
            line.IndexOf("subtitle",StringComparison.OrdinalIgnoreCase)>=0 && Limited(line);
    }
    public static string Hint(List<string> log){
        // Titles, paths and video ids can contain the digits 429 or 404.
        var errors=log.Where(s=>s.StartsWith("ERROR:")).ToArray();
        var notices=errors.Length>0?errors:log.Where(s=>s.StartsWith("WARNING:")).ToArray();
        if(notices.Any(SubtitleLimit))return "자막 요청 제한(429) · 잠시 후 자막만 다시 받으세요.";
        string m=String.Join("\n",notices).ToLowerInvariant();
        if(m.Contains("requested format"))return "최고 화질로 다시 시도하세요.";
        if(Limited(m))return "요청 제한(429) · 잠시 후 다시 시도하세요.";
        if(m.Contains("sign in")||m.Contains("login")||m.Contains("private video"))return "로그인 또는 시청 권한을 확인하세요.";
        if(m.Contains("permission denied")||m.Contains("access is denied"))return "저장 폴더 권한을 확인하세요.";
        if(m.Contains("unsupported url")||m.Contains("http error 404")||m.Contains("video is unavailable"))return "주소와 영상 공개 상태를 확인하세요.";
        if(m.Contains("getaddrinfo")||m.Contains("timed out"))return "인터넷 연결을 확인하세요.";
        return "상세 기록을 확인하거나 yt-dlp를 업데이트하세요.";
    }
    static string[] Paths(string line){
        try{return new JavaScriptSerializer().Deserialize<string[]>(line)??new string[0];}catch{return new string[0];}
    }
    string index="";
    public void Line(string line){
        if(String.IsNullOrWhiteSpace(line) || Stopping)return;
        double n;string speed;
        if(Download.Progress(line,out n,out speed)){
            Indeterminate=n<0 || n>=100;Value=Math.Max(0,n);
            Info=index+(n>=100?"파일 처리 중…":speed==""?"다운로드 중…":speed);
            Change();return;
        }
        Note(line);
        if(SubtitleLimit(line))SubtitleLimited=true;
        if(line.StartsWith("ERROR:"))Error=true;
        if(line.StartsWith("ITEM|")){
            var f=line.Split(new[]{'|'},4);if(f.Length!=4)return;
            index=f[1]=="NA"?"":f[1]+(f[2]=="NA"?"":"/"+f[2])+"  ·  ";
            Current=new Output{Title=f[3]};Items.Add(Current);Title=Current.Title;
            Info=index+"다운로드 준비 중…";Indeterminate=true;Change();
        }
        if(Current==null)return;
        if(line.StartsWith("FILE|"))Current.Path=line.Substring(5);
        if(line.StartsWith("SUB|"))Current.Subs=Paths(line.Substring(4));
        if(line.StartsWith("THUMB|"))Current.Thumbs=Paths(line.Substring(6));
        if(line.StartsWith("KEY|")){
            var fields=line.Split('|');
            if(fields.Length==3 && fields[1].Equals("youtube",StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(fields[2],@"^[a-zA-Z0-9_-]{11}$"))
                Current.Key="youtube "+fields[2];
        }
    }
}
public partial class DockApp {
    readonly ObservableCollection<Job> jobs=new ObservableCollection<Job>();
    readonly ObservableCollection<Record> records=new ObservableCollection<Record>();
    bool pumping,started,closing;
    static string Digest(string s){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-","");
    }
    static string SourceID(string link,int mode){
        var u=new Uri(link);string id=null;
        if(mode==0){
            if(u.Host=="youtu.be")id=u.AbsolutePath.Trim('/');
            else if(u.Host=="youtube.com"||u.Host.EndsWith(".youtube.com",StringComparison.OrdinalIgnoreCase)){
                id=System.Web.HttpUtility.ParseQueryString(u.Query)["v"];
                if(id==null)id=Regex.Match(u.AbsolutePath,@"^/(?:shorts|live|embed)/([\w-]+)").Groups[1].Value;
            }
        }
        return Digest(!String.IsNullOrEmpty(id)?"youtube "+id:link);
    }
    string Profile(Options o){
        return Digest(String.Join("|",portable.Store(o.Folder).TrimEnd('\\').ToUpperInvariant(),o.Format,o.Format<2?o.Quality:0,o.Subs,o.Subs?o.Language:0,o.Thumb,o.Embed,o.Clip?o.Start+"-"+o.End:""));
    }
    string RecordsFile{get{return Path.Combine(root,"history.jsonl");}}
    void LoadRecords(){
        try{
            if(File.Exists(RecordsFile))foreach(string line in File.ReadLines(RecordsFile).Reverse()){
                try{var r=json.Deserialize<Record>(line);if(r!=null && !String.IsNullOrWhiteSpace(r.FileName))records.Add(portable.ConvertPaths(r,false));}catch{}
            }
        }catch(Exception e){Status(e.Message,true);}
        Find<ListBox>("History").ItemsSource=records;Find<ListBox>("Jobs").ItemsSource=jobs;
        Box("Search").TextChanged+=delegate{FilterRecords();};
        Btn("ForgetAll").Click+=delegate{
            if(records.Count>0 && MessageBox.Show(W,"다운로드 기록을 모두 지울까요? 저장한 파일은 유지됩니다.","VideoDock",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes){
                records.Clear();RewriteRecords();
            }
        };
        Btn("QueueTab").Click+=delegate{Tabs(false);};Btn("HistoryTab").Click+=delegate{Tabs(true);};
        Btn("Tidy").Click+=delegate{foreach(var j in jobs.Where(x=>x.State=="완료").ToList())jobs.Remove(j);Refresh();};
        Btn("Stop").Click+=delegate{StopAll();};
        foreach(var id in new[]{"History","Jobs"})Find<ListBox>(id).AddHandler(Button.ClickEvent,new RoutedEventHandler(RowClick));
        Tabs(false);FilterRecords();Refresh();
    }
    void FilterRecords(){
        string query=Box("Search").Text.Trim();
        var view=System.Windows.Data.CollectionViewSource.GetDefaultView(records);
        view.Filter=x=>{var r=(Record)x;return (r.Title+" "+r.FileName+" "+r.When).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;};
        Show("NoHistory",view.IsEmpty);
        Btn("HistoryTab").Content="다운로드 기록  "+records.Count;
    }
    void RewriteRecords(){
        try{Portable.Atomic(RecordsFile,String.Concat(records.Reverse().Select(x=>json.Serialize(portable.ConvertPaths(x,true))+"\n")));}
        catch(Exception e){Status("기록 저장 오류  "+e.Message,true);}
        FilterRecords();
    }
    void Tabs(bool history){
        Show("HistoryPanel",history);Show("QueuePanel",!history);
        foreach(var s in new[]{"QueueTab","HistoryTab"}){
            bool active=(s=="HistoryTab")==history;
            Btn(s).Background=active?new SolidColorBrush(Color.FromRgb(232,239,255)):Brushes.White;
            Btn(s).Foreground=active?(Brush)W.FindResource("blue"):(Brush)W.FindResource("muted");
        }
    }
    void RowClick(object sender,RoutedEventArgs e){
        var b=e.OriginalSource as Button;if(b==null)return;
        var r=b.DataContext as Record;var j=b.DataContext as Job;string tag=b.Tag as string;
        if(r!=null){
            if(tag=="Forget"){records.Remove(r);RewriteRecords();}
            if(tag=="Reveal")OpenFolder(Path.GetDirectoryName(r.FileName));
        }
        if(j==null)return;
        if(tag=="Log")ShowLog(j);
        if(tag=="Drop" && !j.Running){jobs.Remove(j);Refresh();}
        if(tag!="Action")return;
        if(j.Running){Stop(j);return;}
        if(j.State=="완료"){OpenFolder(j.Result==null?j.O.Folder:Path.GetDirectoryName(j.Result));return;}
        if(j.State!="대기" && jobs.Any(x=>x!=j && (x.Running||x.State=="대기") && x.Fingerprint==j.Fingerprint)){Status("같은 작업이 대기열에 있습니다.");return;}
        j.State="대기";j.Info="순서를 기다리고 있습니다.";j.Change();
        if(!started)jobs.Move(jobs.IndexOf(j),0);
        started=true;Pump();
    }
    void ShowLog(Job j){
        var box=new TextBox{Text=j.Url+"\n"+j.O.Folder+"\n"+j.Info+"\n\n"+String.Join(Environment.NewLine,j.Log),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(14),FontSize=14,BorderThickness=new Thickness(0)};
        var win=new Window{Title="VideoDock  ·  작업 상세",Owner=W,Width=Math.Min(W.ActualWidth,760),Height=Math.Min(420,W.ActualHeight),WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=box};
        win.Loaded+=delegate{box.ScrollToEnd();};win.PreviewKeyDown+=delegate(object s,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape)win.Close();};
        win.ShowDialog();
    }
    int Running{get{return jobs.Count(j=>j.Running);}}
    void Refresh(){
        int active=Running,waiting=jobs.Count(j=>j.State=="대기"),done=jobs.Count(j=>j.State=="완료");
        Show("Empty",jobs.Count==0); Btn("QueueTab").Content="대기열  "+jobs.Count;
        Btn("Stop").IsEnabled=active+waiting>0;Btn("Tidy").IsEnabled=done>0;
        Btn("Updates").IsEnabled=ready && active==0 && previewProcess==null;
        Txt("Summary").Text="대기 "+waiting+"    진행 "+active+"    완료 "+done;
        Txt("GoText").Text=!ready?"준비 중…":started && active>0?"추가하고 시작":"다운로드 시작";
    }
    void AddJobs(bool start){
        if(!ready){if(!preparing)Prepare();return;}
        try{
            var links=Links();
            int added=0,skips=0;
            if(links.Length>0){
                Options o=ReadOptions(true);
                for(int i=0;i<links.Length;i++){
                    string problem=Download.Check(links[i],o);
                    if(problem!=null){Status((i+1)+"번째 주소  ·  "+problem,true);return;}
                }
                Directory.CreateDirectory(o.Folder);
                string profile=Profile(o);
                var known=new HashSet<string>(records.Where(r=>o.Mode==0 && r.Profile==profile && r.Source!=null && r.Exists()).Select(r=>r.Source));
                foreach(string link in links){
                    string src=SourceID(link,o.Mode);
                    string fp=src+profile+"|"+o.Mode+"|"+o.Shorts+"|"+o.Replays+"|"+o.Limit+"|"+o.Since+"|"+o.Until;
                    if(known.Contains(src)||jobs.Any(x=>(x.State=="대기"||x.Running) && x.Fingerprint==fp)){skips++;continue;}
                    var j=new Job{Url=link,Source=src,O=o,Profile=profile,Fingerprint=fp,Title=link,Spec=FormatNames[o.Format].Split(' ')[0]+(o.Clip?"  ·  구간":"")+"  ·  "+Modes[o.Mode],
                        Info="순서를 기다리고 있습니다."};
                    jobs.Add(j);added++;
                }
                if(added>0)Box("Url").Clear();
                SaveSettings();
            }
            Tabs(false); Refresh();
            if(links.Length>0)Status(added+"개 추가"+(skips==0?"":"  ·  중복 "+skips+"개 건너뜀")+(start||started?"":"  ·  다운로드 시작을 누르세요."));
            else if(!start || !jobs.Any(j=>j.State=="대기")){Status("주소를 한 줄에 하나씩 입력하세요.",true);Box("Url").Focus();return;}
            if(start)started=true;
            Pump();
        }catch(Exception e){Status(e.Message,true);}
    }
    void Pump(){
        if(!started || pumping || closing || updating || !ready)return;
        pumping=true;
        try{
            while(Running<=Combo("Threads").SelectedIndex){
                var inUse=new HashSet<string>(jobs.Where(x=>x.Running).Select(x=>x.Source));
                var j=jobs.FirstOrDefault(x=>x.State=="대기" && !inUse.Contains(x.Source));if(j==null)break;
                Run(j);
            }
            if(Running==0 && !jobs.Any(x=>x.State=="대기"))started=false;
            Refresh();
        }finally{pumping=false;}
    }
    static void Kill(Process p){
        if(p==null)return;
        try{
            if(!p.HasExited){
                using(var kill=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),"/T /F /PID "+p.Id){UseShellExecute=false,CreateNoWindow=true})){kill.WaitForExit(2000);}
                if(!p.HasExited)p.Kill();
            }
        }catch{try{if(!p.HasExited)p.Kill();}catch{}}
    }
    void Stop(Job j){
        if(j.Stopping || !j.Running || j.State=="마무리")return;
        j.State="중지 중";j.Stopping=true;j.Change();
        Kill(j.Process);
    }
    void StopAll(){
        started=false;
        foreach(var j in jobs){
            if(j.State=="대기"){j.State="중지";j.Info="시작 전 취소했습니다.";j.Change();}
            else Stop(j);
        }
        Refresh();Status("대기열을 중지했습니다. 필요한 항목은 다시 시도할 수 있습니다.");
    }
    Process Tool(string args){
        var p=new Process();
        args="--cache-dir \""+Path.Combine(portable.Cache,"yt-dlp")+"\" "+args;
        p.StartInfo=new ProcessStartInfo(engine.Exe,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=engine.Dir,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        portable.Configure(p.StartInfo);
        return p;
    }
    async Task<int> Execute(Process p,Action<string> line){
        DataReceivedEventHandler handler=(s,e)=>{if(e.Data!=null)W.Dispatcher.BeginInvoke(new Action(()=>line(e.Data)));};
        p.OutputDataReceived+=handler;p.ErrorDataReceived+=handler;
        p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();
        await Task.Run(()=>p.WaitForExit());
        return p.ExitCode;
    }
    async void Run(Job j){
        j.Reset();
        string archive=null;
        try{
            Options o=j.O;
            string args=Download.Args(j.Url,engine.Dir,o,false);
            var ids=records.Where(r=>r.Key!=null && r.Profile==j.Profile && r.Exists()).Select(r=>r.Key).Distinct().ToArray();
            if(ids.Length>0){
                archive=Path.Combine(root,"seen-"+Guid.NewGuid().ToString("N")+".txt");
                File.WriteAllLines(archive,ids,new UTF8Encoding(false));
                args="--download-archive \""+archive+"\" "+args;
            }
            int code;
            using(var p=Tool(args)){
                j.Process=p;code=await Execute(p,j.Line);j.Process=null;
            }
            if(code!=0 && code!=101 && !j.Stopping)j.Error=true;
            int saved=0,partial=0,missingSubs=0,missingThumbs=0;
            j.State="마무리";j.Indeterminate=true;j.Change();
            foreach(var item in j.Items){
                // Do not add a failed single media conversion to the history
                // even if yt-dlp also printed an intermediate path.
                if(o.Format<6 && j.Error && o.Mode==0)continue;
                if(o.Clip && o.Format<6 && o.Subs && item.Subs.Length>0 && File.Exists(item.Path)){
                    try{item.Subs=await Task.Run(()=>Download.SyncClip(engine.Dir,item.Path,item.Subs,o));}
                    catch(Exception ex){j.Error=true;j.Note("자막 처리 오류  "+ex.Message);item.Subs=new string[0];}
                }
                var captions=item.Subs.Where(NonEmpty).ToArray();
                var thumbs=item.Thumbs.Where(NonEmpty).ToArray();
                string file=o.Format==6?captions.FirstOrDefault():o.Format==7?thumbs.FirstOrDefault():item.Path;
                if(!NonEmpty(file))continue;
                saved++;j.Result=file;
                bool missingCaption=o.Subs && captions.Length<(o.Language==3?2:1);
                bool missingThumb=o.Thumb && thumbs.Length==0;
                if(missingCaption)missingSubs++;
                if(missingThumb)missingThumbs++;
                bool incomplete=missingCaption||missingThumb;
                if(incomplete)partial++;
                if(records.Any(r=>String.Equals(r.FileName,file,StringComparison.OrdinalIgnoreCase) && r.Profile==j.Profile && r.Exists() && (r.Source!=null || o.Mode!=0 || incomplete)))continue;
                var rcd=new Record{Title=item.Title,FileName=file,Files=captions.Concat(thumbs).ToArray(),Profile=j.Profile,
                    When=DateTime.Now.ToString("yyyy.MM.dd  HH:mm"),Key=incomplete?null:item.Key,Source=incomplete||o.Mode!=0?null:j.Source};
                records.Insert(0,rcd);
                try{File.AppendAllText(RecordsFile,json.Serialize(portable.ConvertPaths(rcd,true))+"\n");}catch(Exception ex){j.Note(ex.Message);Status("기록을 저장하지 못했습니다. "+ex.Message,true);}
            }
            FilterRecords();
            if(j.Stopping){j.State="중지";j.Info="작업을 중지했습니다.";}
            else if(j.Error){j.State="실패";j.Info=(saved>0?saved+"개 저장  ·  ":"")+Job.Hint(j.Log);}
            else if(saved==0){
                bool skipped=j.Items.Count==0 && (ids.Length>0 || o.Mode!=0);
                j.State=skipped?"완료":"실패";
                j.Info=skipped?"조건에 맞는 새 항목이 없습니다.":o.Format==6?"선택한 언어의 자막이 없습니다.":o.Format==7?"저장할 썸네일이 없습니다.":"저장된 파일이 없습니다. 상세 기록을 확인하세요.";
            }else{
                j.State="완료";j.Info=saved>1?saved+"개 저장":Path.GetFileName(j.Result);
                if(partial>0){
                    j.Partial=true;
                    string what=o.Mode!=0?saved+"개":o.Format<2?"영상":o.Format<6?"음원":o.Format==6?"자막":"썸네일";
                    string why=missingSubs==0?"":j.SubtitleLimited?"자막 요청 제한(429)":"자막 누락";
                    if(missingThumbs>0)why+=(why==""?"":" · ")+"썸네일 누락";
                    j.Info=what+" 저장 · "+why;
                    j.Note(j.Info);
                    if(missingSubs>0)j.Note("나중에 같은 주소로 ‘자막만 (SRT)’을 선택하면 영상 없이 자막만 요청합니다.");
                }
            }
        }catch(Exception e){j.Note(e.Message);j.State=j.Stopping?"중지":"실패";j.Info=e.Message;}
        finally{
            if(archive!=null)try{File.Delete(archive);}catch{}
            j.Process=null;j.Change();Refresh();
            if(closing){if(Running==0)W.Close();}
            else{Pump();if(!started && Running==0 && !j.Stopping){
                bool failed=jobs.Any(x=>x.State=="실패");
                bool partialSave=jobs.Any(x=>x.State=="완료" && x.Partial);
                Status(failed?"실패한 작업의 상세 기록을 확인하세요.":partialSave?"일부 파일을 저장하지 못했습니다. 대기열의 ‘상세’를 확인하세요.":"대기열 처리가 끝났습니다.",failed);
            }}
        }
    }
    static bool NonEmpty(string path){
        if(String.IsNullOrEmpty(path))return false;
        var file=new FileInfo(path);
        return file.Exists && file.Length>0;
    }
}
