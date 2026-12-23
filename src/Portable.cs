using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

// Runtime paths are absolute. Paths inside the portable tree are serialized
// with a .\ prefix, independently of the process working directory or drive.
public sealed class Portable {
    public readonly string Home, Data, Tools, Downloads, Cache, Temp;
    public bool Migrated {get; private set;}
    readonly string prefix;
    const string marker=".videodock";
    public Portable(string path,string legacy,JavaScriptSerializer json){
        prefix=Path.GetFullPath(path).TrimEnd('\\')+"\\";
        Home=prefix; Data=Path.Combine(Home,"Data"); Tools=Path.Combine(Home,"Tools");
        Downloads=Path.Combine(Home,"Downloads"); Cache=Path.Combine(Data,"Cache"); Temp=Path.Combine(Data,"Temp");
        try {
            Directory.CreateDirectory(Home);
            CheckFolder(Data); CheckFolder(Tools);
            Directory.CreateDirectory(Downloads);
            Directory.CreateDirectory(Data); Directory.CreateDirectory(Tools);
            string mark=Path.Combine(Data,marker);
            if(!File.Exists(mark))Atomic(mark,"initializing");
            if(File.ReadAllText(mark)=="initializing"){
                string settings=Path.Combine(Data,"settings.json");
                string history=Path.Combine(Data,"history.jsonl");
                if(!String.IsNullOrEmpty(legacy)){
                    string old=Path.Combine(legacy,"settings.json");
                    if(!File.Exists(settings) && File.Exists(old)){
                        var pref=ReadJson<Preferences>(old,json);
                        if(pref!=null){
                            if(pref.Settings==null)pref.Settings=new Options();
                            pref.Settings.Folder=Store(Downloads);
                            Atomic(settings,json.Serialize(pref));Migrated=true;
                        }
                    }
                    string list=Path.Combine(legacy,"history.jsonl");
                    if(!File.Exists(history) && File.Exists(list)){
                        string tmp=history+".import";
                        File.Copy(list,tmp,true);Replace(tmp,history);Migrated=true;
                    }
                }
                Atomic(mark,"VideoDock portable 1");
            }
            Directory.CreateDirectory(Cache);Directory.CreateDirectory(Temp);
            if(!File.Exists(Path.Combine(Tools,marker)))Atomic(Path.Combine(Tools,marker),"VideoDock tools 1");
            string file=Path.Combine(Data,"history.jsonl");
            if(!File.Exists(file))using(File.Open(file,FileMode.CreateNew,FileAccess.Write,FileShare.Read)){}
        }catch(UnauthorizedAccessException e){
            throw new IOException("이 위치에 파일을 쓸 수 없습니다. 쓰기 가능한 전용 폴더에 EXE를 넣고 실행하세요.\n"+Home,e);
        }
    }
    static void CheckFolder(string dir){
        if(!Directory.Exists(dir))return;
        if(!File.Exists(Path.Combine(dir,marker)) && Directory.EnumerateFileSystemEntries(dir).Any())
            throw new IOException("기존 폴더를 보호하기 위해 실행을 멈췄습니다. 새 빈 폴더에 EXE를 넣어 주세요.\n"+dir);
    }
    public string Store(string path){
        if(String.IsNullOrWhiteSpace(path))return path;
        try{
            if(!Path.IsPathRooted(path))return path;
            string full=Path.GetFullPath(path);
            if((full.TrimEnd('\\')+"\\").Equals(prefix,StringComparison.OrdinalIgnoreCase))return @".\";
            if(full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return @".\"+full.Substring(prefix.Length);
        }catch(ArgumentException){}catch(NotSupportedException){}catch(PathTooLongException){}
        return path;
    }
    public string Resolve(string path){
        if(String.IsNullOrEmpty(path)||!path.StartsWith(@".\",StringComparison.Ordinal))return path;
        string relative=path.Substring(2);
        if(Path.IsPathRooted(relative))throw new InvalidDataException("저장 경로가 올바르지 않습니다.");
        string full=Path.GetFullPath(Path.Combine(Home,relative));
        if(!(full.TrimEnd('\\')+"\\").StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("상대 경로가 포터블 폴더 밖을 가리킵니다.");
        return full;
    }
    public Record ConvertPaths(Record r,bool store){
        Func<string,string> convert=store?(Func<string,string>)Store:Resolve;
        return new Record{Title=r.Title,When=r.When,Source=r.Source,Profile=r.Profile,Key=r.Key,
            Origin=r.Origin,OutputTag=r.OutputTag,Collection=r.Collection,
            FileName=convert(r.FileName),Files=r.Files==null?null:r.Files.Select(convert).ToArray()};
    }
    public void Configure(ProcessStartInfo info){
        info.EnvironmentVariables["DENO_DIR"]=Path.Combine(Cache,"deno");
        info.EnvironmentVariables["TEMP"]=Temp;
        info.EnvironmentVariables["TMP"]=Temp;
        info.EnvironmentVariables["XDG_CACHE_HOME"]=Cache;
    }
    // Same-volume rename also works on drives where ReplaceFile is unavailable.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileEx(string source,string target,int flags);
    public static void Replace(string source,string target){
        if(!MoveFileEx(source,target,1|8))throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public static void Atomic(string file,string data){
        AtomicBytes(file,new UTF8Encoding(false).GetBytes(data));
    }
    public static void AtomicBytes(string file,byte[] data){
        string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(tmp,data);Replace(tmp,file);}
        finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    // Only malformed data is recoverable this way. Never overwrite a file
    // that cannot be read because of a lock or other temporary I/O error.
    public static T ReadJson<T>(string file,JavaScriptSerializer json) where T:class{
        if(!File.Exists(file))return null;
        string text=File.ReadAllText(file);
        try{return json.Deserialize<T>(text);}
        catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
        catch(OverflowException){}catch(InvalidCastException){}
        return null;
    }
    public static void PreserveDamaged(string file){
        File.Copy(file,file+".damaged-"+Guid.NewGuid().ToString("N").Substring(0,12),false);
    }
}
