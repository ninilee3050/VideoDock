using System;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Forms=System.Windows.Forms;
[assembly:System.Reflection.AssemblyTitle("VideoDock")]
[assembly:System.Reflection.AssemblyProduct("VideoDock")]
[assembly:System.Reflection.AssemblyVersion("2.3.3.0")]
public class Preferences {
    public bool Auto=true,Backup=true,Pair=true;
    public int Threads;
    public Options Settings;
}
public partial class DockApp {
    public Window W;
    Engine engine;
    Portable portable;
    readonly ErrorReports reports;
    string root, savedSettings;
    JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16777216};
    bool ready,updating,preparing,loaded;
    Process previewProcess;
    int generation;
    System.Windows.Threading.DispatcherTimer saveTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(450)};
    static readonly string[] FormatNames={"MP4 동영상","원본 형식","MP3 음원","WAV 음원","FLAC 음원","M4A 음원","자막만 (SRT)","썸네일만 (JPG)"};
    static readonly string[] Modes={"개별 영상","재생목록 전체","유튜브 채널"};
    T Find<T>(string id) where T:class {return W.FindName(id) as T;}
    Button Btn(string id){return Find<Button>(id);}
    TextBlock Txt(string id){return Find<TextBlock>(id);}
    TextBox Box(string id){return Find<TextBox>(id);}
    ComboBox Combo(string id){return Find<ComboBox>(id);}
    CheckBox Check(string id){return Find<CheckBox>(id);}
    bool On(string id){return Check(id).IsChecked==true;}
    void Show(string id,bool visible){Find<UIElement>(id).Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
    void Choices(string id,int index,params string[] choices){
        ComboBox box=Combo(id); box.ItemsSource=choices; box.SelectedIndex=index>=0 && index<choices.Length?index:0;
    }
    static string Root {get{return AppDomain.CurrentDomain.BaseDirectory;}}
    [STAThread] public static void Main(){
        bool owner;
        using(var mutex=new Mutex(true,@"Local\VideoDock_DF66CE95_A24B_4C20_B822_BDDC52B63CB9",out owner)){
            if(!owner){MessageBox.Show("VideoDock이 이미 실행 중입니다. 작업 표시줄에서 확인해 주세요.","VideoDock");return;}
            ErrorReports active=null;
            AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e){
                if(active!=null)active.Write("예외 종료","UNHANDLED",e.ExceptionObject as Exception);
            };
            try{
                var app=new Application();
                var dock=new DockApp(Root,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"VideoDock"),r=>active=r);
                app.Run(dock.W);
            }catch(Exception ex){
                if(active!=null)active.Write("앱 실행","APP_EXCEPTION",ex);
                MessageBox.Show(ex.GetBaseException().Message,"VideoDock 실행 오류");
            }
        }
    }
    class Owner:Forms.IWin32Window {
        public IntPtr Handle{get;private set;}
        public Owner(Window w){Handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;}
    }
    string SettingsFile{get{return Path.Combine(root,"settings.json");}}
    readonly List<string> startupNotes=new List<string>();
    void MirrorSettings(string text){
        try{Portable.Atomic(SettingsFile+".bak",text);}
        catch(Exception e){reports.Write("설정 백업","SETTINGS_BACKUP",e);Status("설정 백업 실패  "+e.Message,true);}
    }
    Preferences LoadPreferences(){
        if(!File.Exists(SettingsFile))return new Preferences();
        var prefs=Portable.ReadJson<Preferences>(SettingsFile,json);
        if(prefs!=null){
            if(!File.Exists(SettingsFile+".bak"))MirrorSettings(File.ReadAllText(SettingsFile));
            return prefs;
        }
        Portable.PreserveDamaged(SettingsFile);
        prefs=Portable.ReadJson<Preferences>(SettingsFile+".bak",json);
        reports.Write("설정 복구",prefs==null?"SETTINGS_DEFAULT":"SETTINGS_RESTORED",outcome:"손상 감지");
        startupNotes.Add(prefs==null?"손상된 설정을 보관하고 기본값으로 시작했습니다.":"손상된 설정을 보관하고 백업에서 복원했습니다.");
        prefs=prefs??new Preferences();
        Portable.Atomic(SettingsFile,json.Serialize(prefs));
        return prefs;
    }
    public DockApp(string folder,string legacy):this(folder,legacy,null){}
    DockApp(string folder,string legacy,Action<ErrorReports> onReady){
        portable=new Portable(folder,legacy,json);
        root=portable.Data;engine=new Engine(portable);
        reports=new ErrorReports(root,engine);
        if(onReady!=null)onReady(reports);
        using(var s=Engine.Resource("ui"))W=(Window)XamlReader.Load(s);
        using(var s=Engine.Resource("icon")){
            var img=new IconBitmapDecoder(s,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            W.Icon=img.Frames[0];Find<Image>("Logo").Source=img.Frames.OrderByDescending(f=>f.PixelWidth).First();
        }
        W.Height=Math.Min(W.Height,SystemParameters.WorkArea.Height-8);
        W.Width=Math.Min(W.Width,SystemParameters.WorkArea.Width-8);
        var prefs=LoadPreferences();
        var o=prefs.Settings??new Options();
        Choices("Format",o.Format,FormatNames);
        Choices("Quality",o.Quality,"최고 화질","8K 이하","4K 이하","1440p 이하","1080p 이하","720p 이하","480p 이하","360p 이하");
        Choices("Lang",o.Language,"한국어","영어","일본어","한국어 + 영어");
        Choices("Mode",o.Mode,Modes);
        Choices("Threads",prefs.Threads,"1개 (순차)","2개","3개","4개");
        Choices("Channel",0,"안정판 (Stable)","최신 수정판 (Nightly)");
        string destination=portable.Downloads;
        if(!String.IsNullOrWhiteSpace(o.Folder)){
            try{destination=portable.Resolve(o.Folder);}
            catch(InvalidDataException){destination=portable.Downloads;}
            catch(ArgumentException){destination=portable.Downloads;}
            catch(NotSupportedException){destination=portable.Downloads;}
            catch(PathTooLongException){destination=portable.Downloads;}
        }
        Box("Folder").Text=destination;
        Btn("DefaultFolder").Click+=delegate{Box("Folder").Text=portable.Downloads;};
        Box("Folder").ToolTip=Box("Folder").Text;
        Box("Start").Text=o.Start??"00:00:00";Box("End").Text=o.End??"00:01:00";
        Box("Since").Text=o.Since??"";Box("Until").Text=o.Until??"";Box("Limit").Text=o.Limit.ToString();
        Check("Backup").IsChecked=prefs.Backup;Check("Pair").IsChecked=prefs.Pair;Check("Auto").IsChecked=prefs.Auto;Check("Subs").IsChecked=o.Subs;Check("Embed").IsChecked=o.Embed;
        Check("Thumb").IsChecked=o.Thumb;Check("Shorts").IsChecked=o.Shorts;Check("Clip").IsChecked=o.Clip;
        Check("Replays").IsChecked=o.Replays;
        foreach(var id in new[]{"Format","Mode","Quality","Lang","Threads"})Combo(id).SelectionChanged+=delegate{Changed();Pump();};
        foreach(var id in new[]{"Subs","Thumb","Embed","Shorts","Replays","Clip","Auto"}){
            Check(id).Checked+=delegate(object sender,RoutedEventArgs e){if(sender==Check("Embed"))Check("Subs").IsChecked=true;Changed();};
            Check(id).Unchecked+=delegate(object sender,RoutedEventArgs e){if(sender==Check("Subs"))Check("Embed").IsChecked=false;Changed();};
        }
        foreach(var id in new[]{"Since","Until","Start","End","Limit","Folder"})Box(id).TextChanged+=delegate{Changed();};
        Box("Url").TextChanged+=delegate{UpdateInput();InvalidatePreview();};
        Box("Url").PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;AddJobs(true);}};
        saveTimer.Tick+=delegate{SaveSettings();};
        Btn("Paste").Click+=delegate{
            try{
                string text=Clipboard.GetText().Trim();if(text.Length==0){Status("클립보드에 주소가 없습니다.",true);return;}
                var url=Box("Url");
                url.Text=String.IsNullOrWhiteSpace(url.Text)||url.SelectionLength==url.Text.Length?text:url.Text.TrimEnd()+"\r\n"+text;
                url.Focus();url.CaretIndex=url.Text.Length;url.ScrollToEnd();
            }catch{Status("주소 입력란에 직접 붙여넣으세요.",true);}
        };
        Btn("Clear").Click+=delegate{Box("Url").Clear();Box("Url").Focus();};
        Btn("Open").Click+=delegate{OpenFolder(Box("Folder").Text.Trim().Trim('"'));};
        Btn("Browse").Click+=delegate{
            using(var dlg=new Forms.FolderBrowserDialog()){
                dlg.Description="저장할 폴더를 선택하세요.";
                if(Directory.Exists(Box("Folder").Text))dlg.SelectedPath=Box("Folder").Text;
                if(dlg.ShowDialog(new Owner(W))==Forms.DialogResult.OK)Box("Folder").Text=dlg.SelectedPath;
            }
        };
        Btn("Preview").Click+=delegate{if(previewProcess!=null)InvalidatePreview();else Preview();};
        Btn("Go").Click+=delegate{AddJobs(true);};Btn("Add").Click+=delegate{AddJobs(false);};
        BindUpdates();
        W.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){if(e.Key==Key.Escape && !updating && Find<Grid>("Overlay").IsVisible)Panel(false);};
        W.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(updating){e.Cancel=true;Status("업데이트를 마친 뒤 종료하세요.");return;}
            if(!closing && jobs.Any(x=>x.Running || x.State=="대기")){
                if(MessageBox.Show(W,"진행 중인 작업을 중지하고 대기열을 비울까요? 저장된 파일과 기록은 유지됩니다.","VideoDock",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){e.Cancel=true;return;}
                closing=true;StopAll();
            }
            InvalidatePreview();SaveSettings();e.Cancel=Running!=0;
        };
        Btn("Help").Click+=delegate{OpenHelp();};
        Btn("Reports").Click+=delegate{OpenReports();};
        W.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.F1){e.Handled=true;OpenHelp();}
        };
        Combo("Format").SelectionChanged+=delegate{if(guide!=null)guide.SetFormat(Combo("Format").SelectedIndex);};
        LoadRecords();Changed();loaded=true;
        if(File.Exists(SettingsFile))savedSettings=SettingsText();
        else SaveSettings();
        Btn("Add").IsEnabled=Btn("Go").IsEnabled=Btn("Preview").IsEnabled=false;
        W.Loaded+=delegate{Box("Url").Focus();Prepare();};
    }
    void OpenFolder(string f){
        try{
            if(!Directory.Exists(f))throw new IOException("저장 폴더가 없습니다. 경로를 확인하세요.");
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+Path.GetFullPath(f)+"\""){UseShellExecute=false});
        }catch(Exception e){reports.Write("폴더 열기","FOLDER_OPEN",e);Status(e.Message,true);}
    }
    void Status(string s,bool error=false){
        Txt("Status").Text=s;Txt("Status").ToolTip=s;
        Txt("Status").Foreground=error?Brushes.Firebrick:(Brush)W.FindResource("muted");
    }
    string[] Links(){return Box("Url").Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()).Where(s=>s!="").ToArray();}
    void UpdateInput(){
        int mode=Combo("Mode").SelectedIndex,n=Links().Length;
        Show("Placeholder",String.IsNullOrEmpty(Box("Url").Text));
        Txt("Placeholder").Text=new[]{"영상 주소를 한 줄에 하나씩 입력하세요.","재생목록 주소를 한 줄에 하나씩 입력하세요.","채널 주소를 입력하세요. 예) https://www.youtube.com/@채널명"}[mode];
        Txt("Count").Text="주소 "+n+"개"+(mode==2?"   ·   일반 영상"+(On("Shorts")?" → 쇼츠":"")+(On("Replays")?" → 다시보기":""):mode==1?"   ·   재생목록에 포함된 영상":n>1?"   ·   첫 번째 영상 미리보기":"");
    }
    void Changed(){
        int format=Combo("Format").SelectedIndex,mode=Combo("Mode").SelectedIndex;
        Combo("Quality").IsEnabled=format<2;
        Combo("Lang").IsEnabled=format==6 || (format<6 && On("Subs"));
        Check("Subs").IsEnabled=format<6;
        Check("Embed").IsEnabled=format<2;
        Check("Thumb").IsEnabled=format!=7;
        Check("Clip").IsEnabled=format<6;
        Show("Filters",mode!=0);Show("ChannelFilters",mode==2);Show("Times",format<6 && On("Clip"));
        Box("Folder").ToolTip=Box("Folder").Text;
        Show("ExternalFolder",!portable.Store(Box("Folder").Text.Trim().Trim('"')).StartsWith(@".\"));
        UpdateInput();
        if(loaded){InvalidatePreview();saveTimer.Stop();saveTimer.Start();}
    }
    Options ReadOptions(bool effective){
        int limit=0,mode=Combo("Mode").SelectedIndex,format=Combo("Format").SelectedIndex;
        string f=Box("Folder").Text.Trim().Trim('"');
        string lim=Box("Limit").Text.Trim();
        if(!int.TryParse(lim,out limit) && lim!="" && effective && mode!=0)throw new IOException("최대 영상 수는 0 이상의 정수로 입력하세요.");
        if(effective){
            if(!Regex.IsMatch(f,@"^(?:[a-zA-Z]:[\\/]|\\\\[^\\]+\\[^\\]+)") || f.IndexOfAny(Path.GetInvalidPathChars())>=0)
                throw new IOException("찾아보기에서 저장할 폴더를 선택하세요.");
            f=Path.GetFullPath(f);
        }
        return new Options{Folder=f,Mode=mode,Format=format,Quality=Combo("Quality").SelectedIndex,Language=Combo("Lang").SelectedIndex,
            Clip=On("Clip")&&(!effective||format<6),Start=Box("Start").Text.Trim(),End=Box("End").Text.Trim(),
            Subs=effective?format==6 || (format<6 && On("Subs")):On("Subs"),Embed=On("Embed")&&(!effective||format<2),
            Thumb=On("Thumb") || (effective&&format==7),Shorts=On("Shorts") && (!effective ||mode==2),Replays=On("Replays")&&(!effective||mode==2),
            Limit=effective && mode==0?0:limit,Since=effective && mode==0?"":Box("Since").Text.Trim(),Until=effective && mode==0?"":Box("Until").Text.Trim()};
    }
    string SettingsText(){
        var o=ReadOptions(false);o.Folder=portable.Store(o.Folder);
        // Serialize a write-only projection. Deserializing older JSON can
        // reorder the reflection cache of Preferences and Options at runtime.
        return json.Serialize(new{
            Auto=On("Auto"),Backup=On("Backup"),Pair=On("Pair"),Threads=Combo("Threads").SelectedIndex,
            Settings=new{o.Folder,o.Start,o.End,o.Since,o.Until,o.Format,o.Quality,o.Language,o.Mode,
                o.Limit,o.Subs,o.Thumb,o.Embed,o.Shorts,o.Replays,o.Clip}
        });
    }
    void SaveSettings(){
        saveTimer.Stop();
        try{
            string text=SettingsText();
            // Leave the original 2.2 file untouched until a setting actually changes.
            if(text==savedSettings && File.Exists(SettingsFile))return;
            Portable.Atomic(SettingsFile,text);
            savedSettings=text;
            MirrorSettings(text);
        }
        catch(Exception e){reports.Write("설정 저장","SETTINGS_WRITE",e);Status("설정 저장 실패  "+e.Message,true);}
    }
    void InvalidatePreview(){
        generation++;Show("PreviewBox",false);
        if(previewProcess!=null)Kill(previewProcess);
    }
    async void Preview(){
        var link=Links().FirstOrDefault();
        int which=++generation;
        Options o=null;
        string signal=null;
        try{
            o=ReadOptions(true);string error=Download.Check(link,o);
            if(error!=null){Status(error,true);return;}
            var lines=new List<string>();string data=null;
            var args=Download.Args(link,engine.Dir,o,true);
            Show("PreviewBox",true);Find<Image>("Photo").Source=null;
            Txt("PTitle").Text="영상 정보를 가져오고 있습니다…";Txt("PMeta").Text="첫 번째 주소 기준";
            Btn("Preview").Content="미리보기 중지";
            using(var p=Tool(args)){
                previewProcess=p;Refresh();
                await Execute(p,line=>{
                    if(line.StartsWith("PREVIEW|")){if(data==null)data=line.Substring(8);}
                    else{
                        if(signal==null || line.StartsWith("ERROR:"))signal=ErrorReports.Signal(line)??signal;
                        if(lines.Count<150)lines.Add(line);
                    }
                });
            }
            if(which!=generation)return;
            if(data==null)throw new IOException(lines.Count==0?"조회 가능한 영상이 없습니다.":Job.Hint(lines));
            var d=PreviewData.Parse(data,o.Format,o.Clip,o.Start,o.End);
            Txt("PTitle").Text=d.Title;Txt("PTitle").ToolTip=d.Title;
            Txt("PMeta").Text=d.Meta;Txt("PMeta").ToolTip=d.Meta;
            Status("미리보기는 첫 번째 주소의 영상 한 개를 보여 줍니다.");
            var img=await Task.Run(()=>d.LoadImage());
            if(which==generation)Find<Image>("Photo").Source=img;
        }catch(Exception e){if(which==generation){
            if(o!=null)reports.Write("미리보기",signal??"PREVIEW_FAILED",e,link,o);
            Show("PreviewBox",false);Status("미리보기 실패  ·  "+e.Message,true);
        }}
        finally{previewProcess=null;Btn("Preview").Content="미리보기";Refresh();}
    }
    async void Prepare(){
        preparing=true;Btn("Go").IsEnabled=false;
        try{
            await Task.Run(()=>engine.Prepare(s=>W.Dispatcher.BeginInvoke(new Action(()=>Status(s)))));
            ready=true;RefreshVersion();Btn("Preview").IsEnabled=Btn("Add").IsEnabled=true;
            if(engine.Recovered){
                reports.Write("도구 준비","TOOLS_RECOVERED",outcome:"복구");
                startupNotes.Add("중단되었거나 손상된 도구를 복구했습니다.");
            }
            Status(startupNotes.Count!=0?String.Join(" ",startupNotes):portable.Migrated?"이전 버전의 데이터를 복사했습니다. 새 파일은 포터블 폴더에 저장됩니다.":"포터블 버전  ·  이동할 때는 앱을 종료하고 폴더 전체를 복사하세요.",startupNotes.Count!=0);
        }catch(Exception e){reports.Write("도구 준비","TOOLS_PREPARE",e);Status("준비 실패  "+e.Message,true);}
        preparing=false;Btn("Go").IsEnabled=true;Refresh();
        if(!ready){Txt("GoText").Text="다시 준비하기";return;}
        if(On("Auto"))CheckAll();
    }
}
