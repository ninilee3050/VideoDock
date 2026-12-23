using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

// Reports contain only predefined labels and typed diagnostics. Never persist
// raw tool output, exception messages, command lines, identifiers or paths.
internal sealed class ErrorReports {
    const int Maximum=200;
    const string Separator="\r\n\r\n";
    readonly object gate=new object();
    readonly Engine engine;
    readonly string data, file;
    public readonly string DirectoryPath;
    public bool LastFailure {get;private set;}

    public ErrorReports(string root,Engine tools){
        engine=tools;data=root;
        DirectoryPath=Path.Combine(root,"Reports");
        file=Path.Combine(DirectoryPath,"VideoDock-errors.txt");
    }
    static void CheckPath(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("연결 경로에는 오류 리포트를 보관할 수 없습니다.");
    }
    public void EnsureFolder(){
        CheckPath(data);
        Directory.CreateDirectory(DirectoryPath);
        CheckPath(DirectoryPath);
    }
    public string Read(out int count){
        lock(gate){
            count=0;
            CheckPath(data);
            if(!Directory.Exists(DirectoryPath))return "";
            CheckPath(DirectoryPath);
            if(!File.Exists(file))return "";
            CheckPath(file);
            if(new FileInfo(file).Length>1024*1024)throw new InvalidDataException();
            var text=File.ReadAllText(file,new UTF8Encoding(false,true));
            if(text.Length==0)return "";
            if(!text.StartsWith("[") || !text.Contains("VideoDock "))throw new InvalidDataException();
            count=1+Regex.Matches(text,Separator).Count;
            return text;
        }
    }
    static string Site(string url){
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u))return "기타";
        var host=u.Host.TrimEnd('.').ToLowerInvariant();
        if(host=="youtu.be" || host=="youtube-nocookie.com" || host.EndsWith(".youtube-nocookie.com"))return "YouTube";
        foreach(var site in new[]{"YouTube","Instagram","TikTok","Facebook","Vimeo"}){
            string domain=site.ToLowerInvariant()+".com";
            if(host==domain || host.EndsWith("."+domain,StringComparison.Ordinal))return site;
        }
        return "기타";
    }

    // Tool messages can contain titles, URLs and opaque credentials. Only
    // classify known error patterns and emit fixed codes / HTTP status.
    public static string Signal(string line){
        if(line==null || !(line.StartsWith("ERROR:") || line.StartsWith("WARNING:")))return null;
        string s=line.ToLowerInvariant();
        var http=Regex.Match(s,@"\bhttp(?: error| status(?: code)?)?[: ]+([45][0-9]{2})\b");
        if(http.Success || s.Contains("too many requests")){
            string prefix=s.Contains("subtitle")?"SUBTITLE_":s.Contains("thumbnail")?"THUMBNAIL_":"";
            return prefix+"HTTP_"+(http.Success?http.Groups[1].Value:"429");
        }
        if(s.Contains("requested format"))return "FORMAT_UNAVAILABLE";
        if(s.Contains("private video")||s.Contains("sign in")||s.Contains("login"))return "ACCESS_REQUIRED";
        if(s.Contains("permission denied")||s.Contains("access is denied"))return "WRITE_DENIED";
        if(s.Contains("unsupported url"))return "UNSUPPORTED_SOURCE";
        if(s.Contains("video unavailable")||s.Contains("video is unavailable"))return "VIDEO_UNAVAILABLE";
        if(s.Contains("timed out"))return "NETWORK_TIMEOUT";
        if(s.Contains("getaddrinfo"))return "DNS_FAILURE";
        if(s.Contains("no space left"))return "DISK_FULL";
        if(s.Contains("postprocessing")||s.Contains("ffmpeg"))return "POSTPROCESSING";
        if(s.Contains("signature extraction")||s.Contains("challenge solving"))return "EXTRACTION";
        return null;
    }
    static string Yes(bool value){return value?"켬":"끔";}
    static string Choice(int n,params string[] values){
        return n>=0 && n<values.Length?values[n]:"미확인";
    }
    static string Date(string value){
        DateTime d;
        return DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d)
            ?d.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture):"-";
    }
    static void OptionsText(StringBuilder b,Options o){
        b.Append("옵션  ").Append(Choice(o.Mode,"개별 영상","재생목록","채널"))
            .Append(" · ").Append(Choice(o.Format,"MP4","원본","MP3","WAV","FLAC","M4A","SRT","JPG"));
        if(o.Format<2)b.Append(" · ").Append(Choice(o.Quality,"최고 화질","8K","4K","1440p","1080p","720p","480p","360p"));
        b.Append(" · 자막 ").Append(o.Subs?Choice(o.Language,"한국어","영어","일본어","한국어+영어"):"끔")
            .Append(" · 합치기 ").Append(Yes(o.Embed)).Append(" · 썸네일 ").Append(Yes(o.Thumb)).AppendLine();
        if(o.Clip)b.AppendLine("구간  "+Download.Seconds(o.Start)+"초 ~ "+Download.Seconds(o.End)+"초");
        if(o.Mode!=0)b.AppendLine("목록  최대 "+o.Limit+"개(0은 무제한) · "+Date(o.Since)+" ~ "+Date(o.Until)
            +" · 쇼츠 "+Yes(o.Shorts)+" · 지난 방송 "+Yes(o.Replays));
    }
    string ToolVersion(string id){
        string v;
        return engine.Versions.TryGetValue(id,out v) && Regex.IsMatch(v??"",@"\A[0-9]{1,10}(\.[0-9]{1,12}){1,3}\z")?v:"-";
    }
    // .NET Framework can return a compatibility version for this WPF app.
    static string WindowsBuild(){
        try{
            var value=Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber",null) as string;
            int build;
            if(Int32.TryParse(value,out build) && build>0)return " 빌드 "+build;
        }catch(Exception){}
        return "";
    }
    static void ExceptionText(StringBuilder b,Exception ex){
        var cause=ex.GetBaseException();
        b.Append("예외  ").Append(cause.GetType().Name).Append(" 0x").Append(cause.HResult.ToString("X8"));
        var web=cause as WebException;
        if(web!=null){
            b.Append(" · ").Append(web.Status);
            var response=web.Response as HttpWebResponse;
            if(response!=null)b.Append(" · HTTP ").Append((int)response.StatusCode);
        }
        b.AppendLine();
        // Include app method names and IL offsets only, never symbols or source filenames.
        var trace=new StackTrace(ex,false);
        int written=0;
        for(int i=0;i<trace.FrameCount && written<5;i++){
            var frame=trace.GetFrame(i);
            var m=frame.GetMethod();
            if(m==null || m.DeclaringType==null || m.Module.Assembly!=typeof(ErrorReports).Assembly)continue;
            if(written++==0)b.Append("위치  ");else b.Append(" ← ");
            b.Append(m.DeclaringType.Name).Append(".").Append(m.Name).Append("+").Append(frame.GetILOffset());
        }
        if(written>0)b.AppendLine();
    }

    // The operation, code and counters below are generated by the app.
    // A report write must never change the outcome of the original operation.
    public void Write(string operation,string code,Exception error=null,string link=null,Options options=null,
                      string counters=null,string outcome="실패"){
        lock(gate){
            try{
                var b=new StringBuilder();
                b.Append("[").Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz",CultureInfo.InvariantCulture))
                    .Append("] ").Append(operation).Append(" · ").Append(outcome).Append(" · ").AppendLine(code);
                if(link!=null)b.AppendLine("사이트  "+Site(link));
                if(options!=null)OptionsText(b,options);
                if(counters!=null)b.AppendLine(counters);
                if(error!=null)ExceptionText(b,error);
                b.AppendLine("환경  VideoDock "+typeof(ErrorReports).Assembly.GetName().Version.ToString(3)
                    +" · Windows"+WindowsBuild()+" · x64");
                b.Append("도구  ").Append(String.Join(" · ",Engine.Ids.Select(id=>id+" "+ToolVersion(id))));
                EnsureFolder();
                int count;
                string old=Read(out count);
                if(count>=Maximum)old=String.Join(Separator,old.Split(new[]{Separator},StringSplitOptions.RemoveEmptyEntries).Take(Maximum-1));
                if(old.Length>0)b.Append(Separator).Append(old);
                Portable.AtomicBytes(file,new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(b.ToString())).ToArray());
                LastFailure=false;
            }catch(Exception){LastFailure=true;}
        }
    }
}
