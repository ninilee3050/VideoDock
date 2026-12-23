using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Linq;

public class Engine {
    public string Dir, Version;
    const string VersionPattern = @"^[0-9]{4}\.[0-9]+\.[0-9]+(\.[0-9]+)?\z";
    public string Exe {get {return Path.Combine(Dir,"yt-dlp.exe");}}
    readonly Portable portable;
    public Engine(Portable paths) { portable=paths;Dir=paths.Tools; }
    string InstalledHash { get {return Path.Combine(portable.Data,"yt-dlp.sha256");} }
    public static Stream Resource(string name) { return typeof(Engine).Assembly.GetManifestResourceStream(name); }
    public static string Hash(string path) {
        using(var file=File.OpenRead(path))
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
    }
    string CheckVersion(string file) {
        var info=new ProcessStartInfo(file,"--ignore-config --no-plugin-dirs --version"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            WorkingDirectory=Path.GetDirectoryName(file)
        };
        portable.Configure(info);
        using(var p=Process.Start(info)){
            if(!p.WaitForExit(45000)){ try {p.Kill();} catch{} throw new IOException("yt-dlp 실행 시간이 초과되었습니다."); }
            string version=p.StandardOutput.ReadToEnd().Trim();
            if(p.ExitCode!=0 || !Regex.IsMatch(version,VersionPattern)) throw new IOException("yt-dlp 버전을 확인할 수 없습니다. 보안 프로그램의 차단 여부를 확인하세요.");
            return version;
        }
    }
    public void Prepare(Action<string> status) {
        Directory.CreateDirectory(Dir);
        using(var sr=new StreamReader(Resource("manifest")))
        using(var z=new ZipArchive(Resource("payload"),ZipArchiveMode.Read)){
            string row;
            while((row=sr.ReadLine())!=null){
                var spec=row.Split(' ');
                var name=spec[0];
                string file=Path.Combine(Dir,name);
                if(File.Exists(file)){
                    if(name=="yt-dlp.exe"){
                        var hash=Hash(file);
                        if(hash==spec[2] || (File.Exists(InstalledHash) && File.ReadAllText(InstalledHash).Trim()==hash)){
                            try { Version=CheckVersion(file); continue; } catch(IOException) {}
                        }
                    } else if(new FileInfo(file).Length==long.Parse(spec[1]) && Hash(file)==spec[2]) continue;
                }
                if(name.EndsWith(".exe")) status(name+" 준비 중…");
                string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var input=z.GetEntry(name).Open())
                    using(var output=File.Create(temp)) input.CopyTo(output);
                    if(Hash(temp)!=spec[2])throw new IOException(name+" 파일이 손상되었습니다. EXE를 다시 받아 주세요.");
                    Portable.Replace(temp,file);
                } finally {if(File.Exists(temp))File.Delete(temp);}
            }
        }
        if(Version==null) Version=CheckVersion(Exe);
    }
    class Client : WebClient {
        readonly int timeout;
        public Client(int timeoutMs=30000){
            timeout=timeoutMs;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Headers[HttpRequestHeader.UserAgent]="VideoDock/2.2";
            Encoding=Encoding.UTF8;
        }
        protected override WebRequest GetWebRequest(Uri uri){
            var req=(HttpWebRequest)base.GetWebRequest(uri);
            req.Timeout=timeout; req.ReadWriteTimeout=timeout;
            req.AutomaticDecompression=DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return req;
        }
    }
    static string Repository(bool nightly){
        return nightly?"yt-dlp/yt-dlp-nightly-builds":"yt-dlp/yt-dlp";
    }
    static Dictionary<string,object> Release(Client wc,string repo){
        var json=new JavaScriptSerializer();
        var info=(Dictionary<string,object>)json.DeserializeObject(wc.DownloadString("https://api.github.com/repos/"+repo+"/releases/latest"));
        object tag;
        if(info==null || !info.TryGetValue("tag_name",out tag) || !Regex.IsMatch(tag as string??"",VersionPattern))
            throw new IOException("배포 버전 형식을 확인할 수 없습니다.");
        return info;
    }
    // The startup check reads metadata only. An explicit update fetches its own
    // tag and digest together so an earlier check cannot select a stale asset.
    public string Latest(bool nightly){
        using(var wc=new Client(6000)) return (string)Release(wc,Repository(nightly))["tag_name"];
    }
    public bool Newer(string candidate){
        System.Version current, latest;
        return Regex.IsMatch(candidate??"",VersionPattern) && Regex.IsMatch(Version??"",VersionPattern)
            && System.Version.TryParse(Version,out current) && System.Version.TryParse(candidate,out latest)
            && latest.CompareTo(current)>0;
    }
    public bool Update(bool nightly,Action<string> status){
        string repo=Repository(nightly);
        string temp=Path.Combine(Dir,"update-"+Guid.NewGuid().ToString("N")+".exe");
        try{
            status("GitHub에서 최신 버전 확인 중…");
            using(var wc=new Client()){
                var info=Release(wc,repo);
                string tag=(string)info["tag_name"];
                var asset=((object[])info["assets"]).Cast<Dictionary<string,object>>().First(a=>(string)a["name"]=="yt-dlp.exe");
                string digest=asset.ContainsKey("digest")?(string)asset["digest"]:"";
                if(!Regex.IsMatch(digest??"","^sha256:[a-fA-F0-9]{64}$"))throw new IOException("배포 파일의 검증 정보가 없습니다.");
                digest=digest.ToLowerInvariant();
                if(tag==Version && "sha256:"+Hash(Exe)==digest)return false;
                status("yt-dlp "+tag+" 다운로드 중…");
                string url="https://github.com/"+repo+"/releases/download/"+tag+"/yt-dlp.exe";
                using(var src=wc.OpenRead(url))
                using(var dest=new FileStream(temp,FileMode.CreateNew,FileAccess.Write)){
                    byte[] b=new byte[131072]; int n;
                    while((n=src.Read(b,0,b.Length))>0){
                        if(dest.Position+n>128*1024*1024)throw new IOException("배포 파일 크기가 예상 범위를 벗어났습니다.");
                        dest.Write(b,0,n);
                    }
                }
                status("파일 무결성과 실행 버전 확인 중…");
                if("sha256:"+Hash(temp)!=digest || CheckVersion(temp)!=tag)
                    throw new IOException("배포 파일 검증에 실패했습니다.");
                Portable.Atomic(InstalledHash,digest.Substring(7));
                Portable.Replace(temp,Exe);
                Version=tag;
                return true;
            }
        } finally { try { if(File.Exists(temp))File.Delete(temp); } catch{} }
    }
}
