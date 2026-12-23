using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;

public class Engine {
    public static readonly string[] Ids={"yt-dlp","deno","ffmpeg","ffprobe"};
    public static string Group(string id){return id=="yt-dlp"?"yt":id=="deno"?"deno":"ff";}
    public readonly string Dir;
    public string Exe {get{return FileFor(Dir,"yt-dlp");}}
    public string Version {get{return Versions["yt-dlp"];}}
    public Dictionary<string,string> Versions{get;private set;}
    readonly Portable portable;
    readonly string repository, stateFile, journal;
    readonly JavaScriptSerializer json=new JavaScriptSerializer();
    public bool Blocked{get;private set;}
    public bool Recovered{get;private set;}

    // Only tool ids and random transaction ids are persisted; no absolute paths.
    public sealed class Snapshot {
        public string Id;
        public Dictionary<string,string> Hashes=new Dictionary<string,string>();
        public Dictionary<string,string> Versions=new Dictionary<string,string>();
    }
    public sealed class State {
        public string Commit;
        public Dictionary<string,string> Hashes=new Dictionary<string,string>();
        public Snapshot Backup;
    }
    State state=new State();
    public bool HasBackup{get{return state.Backup!=null;}}
    public string BackupText{get{return !HasBackup?"":String.Join(", ",state.Backup.Versions.Select(x=>x.Key+" "+x.Value));}}
    public Engine(Portable paths){
        portable=paths;Dir=paths.Tools;repository=Path.Combine(paths.Data,"Updates");
        stateFile=Path.Combine(repository,"installed.json");journal=Path.Combine(repository,"pending.json");
        Versions=new Dictionary<string,string>();
    }
    public static Stream Resource(string name){return typeof(Engine).Assembly.GetManifestResourceStream(name);}
    public static string Hash(string path){
        using(var file=File.OpenRead(path))
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
    }
    static string FileFor(string dir,string id){
        if(!Ids.Contains(id))throw new InvalidDataException("지원하지 않는 도구입니다.");
        return Path.Combine(dir,id+".exe");
    }
    string Folder(string tx){
        if(!Regex.IsMatch(tx??"",@"\A[a-f0-9]{32}\z"))throw new InvalidDataException("백업 경로 정보가 올바르지 않습니다.");
        return Path.Combine(repository,tx);
    }
    static void DeleteFile(string file){try{if(File.Exists(file))File.Delete(file);}catch{}}
    void DropFolder(string tx){
        // Never recursively erase content in a portable folder.
        if(String.IsNullOrEmpty(tx))return;
        try{
            var path=Folder(tx);
            if(!Directory.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return;
            foreach(string id in Ids)DeleteFile(FileFor(path,id));
            Directory.Delete(path,false);
        }catch{}
    }
    string Run(string file,string args){
        var info=new ProcessStartInfo(file,args){WorkingDirectory=Path.GetDirectoryName(file),CreateNoWindow=true,
            UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        portable.Configure(info);
        info.EnvironmentVariables["DENO_NO_UPDATE_CHECK"]="1";
        using(var p=Process.Start(info)){
            var output=p.StandardOutput.ReadToEndAsync();
            var error=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(45000)){try{p.Kill();}catch{}throw new IOException(Path.GetFileName(file)+" 실행 시간 초과");}
            if(p.ExitCode!=0)throw new IOException(Path.GetFileName(file)+" 실행 실패  "+error.Result.Trim().Split('\n')[0]);
            return output.Result.Trim();
        }
    }
    string Probe(string folder,string id){
        string args=id=="yt-dlp"?"--ignore-config --no-plugin-dirs --version":id=="deno"?"--version":"-version";
        string output=Run(FileFor(folder,id),args);
        string pat=id=="yt-dlp"?@"^(\d{4}\.\d+\.\d+(?:\.\d+)?)$":id=="deno"?@"^deno (\d+\.\d+\.\d+)\b":
            "^"+id+@" version (\d+\.\d+(?:\.\d+)?)\b";
        var m=Regex.Match(output,pat);
        if(!m.Success)throw new IOException(id+" 버전을 읽지 못했습니다.");
        return m.Groups[1].Value;
    }
    void Smoke(string[] ids){
        if(ids.Contains("deno") && Run(FileFor(Dir,"deno"),"eval \"console.log(20+3)\"")!="23")
            throw new IOException("Deno 실행 검사에 실패했습니다.");
        if(!ids.Contains("ffmpeg") && !ids.Contains("ffprobe"))return;
        string sample=Path.Combine(portable.Temp,Guid.NewGuid().ToString("N")+".wav");
        try{
            Run(FileFor(Dir,"ffmpeg"),"-hide_banner -nostdin -v error -f lavfi -i anullsrc=r=8000:cl=mono -t 0.1 -c:a pcm_s16le \""+sample+"\"");
            if(Run(FileFor(Dir,"ffprobe"),"-v error -show_entries stream=codec_type -of csv=p=0 \""+sample+"\"")!="audio")
                throw new IOException("FFmpeg와 FFprobe의 오디오 변환 검사에 실패했습니다.");
        }finally{DeleteFile(sample);}
    }
    static void CopyChecked(string source,string file,string hash){
        string tmp=Path.Combine(Path.GetDirectoryName(file),Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.Copy(source,tmp,false);
            if(Hash(tmp)!=hash)throw new IOException(Path.GetFileName(file)+" 파일 검증 실패");
            Portable.Replace(tmp,file);
        }finally{DeleteFile(tmp);}
    }
    void VerifySnapshot(Snapshot snap){
        string dir=Folder(snap.Id);
        if(snap.Hashes.Count==0)throw new InvalidDataException("백업 정보가 비어 있습니다.");
        foreach(var pair in snap.Hashes){
            if(!snap.Versions.ContainsKey(pair.Key)||Hash(FileFor(dir,pair.Key))!=pair.Value)
                throw new IOException("이전 버전 백업 파일 검증 실패  "+pair.Key);
        }
    }
    void Revert(Snapshot snap){
        VerifySnapshot(snap);
        foreach(var id in snap.Hashes.Keys){
            var live=FileFor(Dir,id);
            if(!File.Exists(live)||Hash(live)!=snap.Hashes[id])CopyChecked(FileFor(Folder(snap.Id),id),live,snap.Hashes[id]);
        }
        foreach(var id in snap.Hashes.Keys)
            if(Probe(Dir,id)!=snap.Versions[id])throw new IOException(id+" 복원 검사에 실패했습니다.");
    }
    void Recover(){
        if(!File.Exists(journal))return;
        // The state file is the commit point. A power failure before it must undo ALL changed files.
        Blocked=true;
        var pending=json.Deserialize<Snapshot>(File.ReadAllText(journal));
        if(state.Commit!=pending.Id){
            Revert(pending);
            foreach(var pair in pending.Hashes)state.Hashes[pair.Key]=pair.Value;
            Recovered=true;
        }
        File.Delete(journal);
        if(state.Backup==null || state.Backup.Id!=pending.Id)DropFolder(pending.Id);
        Blocked=false;
    }
    static bool ValidHashes(Dictionary<string,string> hashes){
        return hashes!=null && hashes.Count>0 && hashes.All(p=>Ids.Contains(p.Key) &&
            Regex.IsMatch(p.Value??"",@"\A[a-f0-9]{64}\z"));
    }
    State ReadState(){
        var saved=Portable.ReadJson<State>(stateFile,json);
        if(saved!=null && ValidHashes(saved.Hashes) && saved.Hashes.Count==Ids.Length &&
            (saved.Commit==null || Regex.IsMatch(saved.Commit,@"\A[a-f0-9]{32}\z"))){
            var backup=saved.Backup;
            if(backup==null || (backup.Id!=null && backup.Id==saved.Commit &&
                ValidHashes(backup.Hashes) && backup.Versions!=null &&
                backup.Hashes.Keys.All(id=>backup.Versions.ContainsKey(id))))return saved;
        }
        // A damaged manifest is not authority for the installed executables.
        // Keep the original for diagnosis. Recover() still handles any pending
        // verified rollback before the bundled checksums are used.
        Portable.PreserveDamaged(stateFile);
        Recovered=true;
        return new State();
    }
    public void Prepare(Action<string> status){
        Directory.CreateDirectory(Dir);Directory.CreateDirectory(repository);
        bool prior=File.Exists(stateFile);
        state=prior?ReadState():new State();
        string legacy=Path.Combine(portable.Data,"yt-dlp.sha256");
        if(!prior && File.Exists(legacy))state.Hashes["yt-dlp"]=File.ReadAllText(legacy).Trim();
        Recover();
        var installed=new Dictionary<string,string>();
        using(var sr=new StreamReader(Resource("manifest")))
        using(var z=new ZipArchive(Resource("payload"),ZipArchiveMode.Read)){
            string row;
            while((row=sr.ReadLine())!=null){
                var spec=row.Split(' ');string name=spec[0],file=Path.Combine(Dir,name);
                string id=Path.GetFileNameWithoutExtension(name);
                bool executable=name.EndsWith(".exe");
                string expected;
                if(!executable || !state.Hashes.TryGetValue(id,out expected))expected=spec[2];
                if(File.Exists(file) && Hash(file)==expected){
                    if(!executable)continue;
                    try{
                        installed[id]=Probe(Dir,id);
                        state.Hashes[id]=expected;
                        continue;
                    }catch(Exception){if(expected==spec[2])throw;}
                }
                if(executable)status(name+" 준비 중…");
                string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var input=z.GetEntry(name).Open())
                    using(var output=File.Create(temp))input.CopyTo(output);
                    if(Hash(temp)!=spec[2])throw new IOException(name+" 내장 파일이 손상되었습니다.");
                    Portable.Replace(temp,file);
                }finally{DeleteFile(temp);}
                if(executable){
                    if(expected!=spec[2])Recovered=true;
                    state.Hashes[id]=spec[2];installed[id]=Probe(Dir,id);
                }
            }
        }
        Versions=installed;
        string text=json.Serialize(state);
        if(!prior||File.ReadAllText(stateFile)!=text)Portable.Atomic(stateFile,text);
    }
    public void Restore(Action<string> status){
        var backup=state.Backup;
        if(backup==null)throw new IOException("저장한 이전 버전이 없습니다.");
        status("백업 파일 검증 중…");
        VerifySnapshot(backup);
        Install(Folder(backup.Id),backup.Hashes.Keys.ToArray(),backup.Versions,false,status);
    }
    // A temporary safety copy is mandatory. The preference controls retention after success.
    public void Install(string stage,string[] ids,Dictionary<string,string> versions,bool backup,Action<string> status){
        if(Blocked||File.Exists(journal))throw new IOException("앱을 다시 실행해 이전 작업을 복구하세요.");
        if(ids.Length==0)return;
        var snap=new Snapshot{Id=Guid.NewGuid().ToString("N")};
        var next=new State{Commit=snap.Id,Hashes=new Dictionary<string,string>(state.Hashes),Backup=backup?snap:null};
        var current=new Dictionary<string,string>(Versions);
        var old=state.Backup;
        foreach(string id in ids){
            status(id+" 설치 전 실행 검사 중…");
            var file=FileFor(stage,id);
            next.Hashes[id]=Hash(file);
            if(Probe(stage,id)!=versions[id])throw new IOException(id+"의 실행 버전이 배포 정보와 다릅니다.");
            current[id]=versions[id];
        }
        var dest=Folder(snap.Id);
        if(Directory.Exists(dest))throw new IOException("백업 경로가 이미 사용 중입니다.");
        Directory.CreateDirectory(dest);
        try{
            status("현재 버전 백업 및 검증 중…");
            foreach(string id in ids){
                snap.Hashes[id]=state.Hashes[id];snap.Versions[id]=Versions[id];
                CopyChecked(FileFor(Dir,id),FileFor(dest,id),snap.Hashes[id]);
            }
            Portable.Atomic(journal,json.Serialize(snap));
            try{
                foreach(string id in ids){
                    status(id+" 교체 중…");
                    CopyChecked(FileFor(stage,id),FileFor(Dir,id),next.Hashes[id]);
                }
                status("설치 후 검사 중…");
                foreach(string id in ids){
                    if(Hash(FileFor(Dir,id))!=next.Hashes[id]||Probe(Dir,id)!=current[id])
                        throw new IOException(id+" 실행 검사 실패");
                }
                Smoke(ids);
                Portable.Atomic(stateFile,json.Serialize(next));
            }catch(Exception e){
                try{Revert(snap);File.Delete(journal);}
                catch(Exception failure){
                    Blocked=true;
                    throw new IOException("자동 복구 미완료. 앱을 다시 실행하세요. "+failure.Message,e);
                }
                throw new IOException("이전 버전으로 자동 복구했습니다. "+e.Message,e);
            }
            state=next;Versions=current;
            DeleteFile(journal);
            if(old!=null)DropFolder(old.Id);
        }finally{
            bool committed=state.Commit==snap.Id;
            if(committed ? !backup : !File.Exists(journal))DropFolder(snap.Id);
        }
    }
    public void Update(string[] ids,Package[] packages,bool backup,Action<string> status){
        string token=Guid.NewGuid().ToString("N"),stage=Folder(token);
        if(Directory.Exists(stage))throw new IOException("준비 폴더가 사용 중입니다.");
        Directory.CreateDirectory(stage);
        try{
            var versions=new Dictionary<string,string>();
            foreach(var group in ids.Select(Group).Distinct()){
                var package=packages.Single(p=>p.Group==group);
                Releases.Stage(package,stage,status);
                foreach(var id in ids.Where(i=>Group(i)==group))versions[id]=package.Version;
            }
            Install(stage,ids,versions,backup,status);
        }finally{DropFolder(token);}
    }
}
