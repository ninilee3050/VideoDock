using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

public class Package {
    public string Group,Version,Hash,Asset,Url;
    public long Size;
    public bool Nightly;
}

public static class Releases {
    const int MaxMetadata=2*1024*1024;
    const long MaxBytes=384L*1024*1024;

    static string Repository(string group,bool nightly){
        switch(group){
            case "yt": return nightly?"yt-dlp/yt-dlp-nightly-builds":"yt-dlp/yt-dlp";
            case "deno": return "denoland/deno";
            case "ff": return "GyanD/codexffmpeg";
            default: throw new ArgumentException("지원하지 않는 업데이트 항목입니다.");
        }
    }
    // Use a fixed publisher and filenames even when processing a cached release.
    static Package Target(string group,bool nightly,string tag){
        string repo=Repository(group,nightly);
        string pattern=group=="yt"?@"[0-9]{4}\.[0-9]{2}\.[0-9]{2}(?:\.[0-9]{1,9})?":
            group=="deno"?@"v[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4}":@"[0-9]{1,4}\.[0-9]{1,4}(?:\.[0-9]{1,4})?";
        if(!Regex.IsMatch(tag??"",@"\A"+pattern+@"\z"))throw new IOException("공식 배포 버전 형식을 확인할 수 없습니다.");
        string asset=group=="yt"?"yt-dlp.exe":group=="deno"?"deno-x86_64-pc-windows-msvc.zip":
            "ffmpeg-"+tag+"-essentials_build.zip";
        return new Package{Group=group,Nightly=group=="yt" && nightly,Version=tag.TrimStart('v'),Asset=asset,
            Url="https://github.com/"+repo+"/releases/download/"+tag+"/"+asset};
    }
    static bool IsAssetHost(Uri uri){
        return uri.Scheme==Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length==0 &&
            (uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com" ||
             uri.Host=="github-releases.githubusercontent.com");
    }
    static HttpWebResponse Request(string url,bool metadata){
        ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
        Uri current=new Uri(url);
        for(int count=0;count<4;count++){
            var req=(HttpWebRequest)WebRequest.Create(current);
            req.UserAgent="VideoDock/2.3";
            req.AllowAutoRedirect=false;
            req.Timeout=req.ReadWriteTimeout=metadata?9000:30000;
            req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            HttpWebResponse res;
            try{res=(HttpWebResponse)req.GetResponse();}
            catch(WebException e){
                var response=e.Response as HttpWebResponse;
                using(response){
                    if(response!=null && ((int)response.StatusCode==429 || response.Headers["X-RateLimit-Remaining"]=="0"))
                        throw new IOException("GitHub 요청 한도에 도달했습니다. 잠시 후 다시 시도하세요.",e);
                    string code=response==null?"":" (HTTP "+(int)response.StatusCode+")";
                    throw new IOException("GitHub에 연결하지 못했습니다"+code+". 네트워크를 확인하세요.",e);
                }
            }
            if(res.StatusCode==HttpStatusCode.OK)return res;
            using(res){
                Uri next;
                int status=(int)res.StatusCode;
                if(metadata || status<300 || status>=400 || !Uri.TryCreate(current,res.Headers["Location"],out next) || !IsAssetHost(next))
                    throw new IOException("허용된 GitHub 배포 서버로만 연결할 수 있습니다.");
                current=next;
            }
        }
        throw new IOException("GitHub 파일 주소가 너무 여러 번 변경되었습니다.");
    }
    static string Field(Map obj,string name){
        object value;
        return obj!=null && obj.TryGetValue(name,out value)?value as string:null;
    }
    static Package Parse(string group,bool nightly,string json){
        var info=new JavaScriptSerializer{MaxJsonLength=MaxMetadata}.DeserializeObject(json) as Map;
        var package=Target(group,nightly,Field(info,"tag_name"));
        object list;
        if(!info.TryGetValue("assets",out list) || !(list is object[]))throw new IOException("배포 파일 목록을 확인하지 못했습니다.");
        var found=((object[])list).OfType<Map>().Where(x=>Field(x,"name")==package.Asset).ToArray();
        if(found.Length!=1 || Field(found[0],"browser_download_url")!=package.Url || Field(found[0],"state")!="uploaded")
            throw new IOException("공식 Windows 배포 파일을 확인하지 못했습니다.");
        var asset=found[0];
        string digest=Field(asset,"digest")??"";
        if(!Regex.IsMatch(digest,@"\Asha256:[0-9a-fA-F]{64}\z"))throw new IOException("공식 SHA-256 검증 정보가 없습니다.");
        package.Hash=digest.Substring(7).ToLowerInvariant();
        object size;
        if(!asset.TryGetValue("size",out size) || !(size is int || size is long) ||
           (package.Size=Convert.ToInt64(size))<=0 || package.Size>MaxBytes)throw new IOException("배포 파일 크기 정보가 올바르지 않습니다.");
        return package;
    }
    public static Package Latest(string group,bool nightly){
        string url="https://api.github.com/repos/"+Repository(group,nightly)+"/releases/latest";
        using(var res=Request(url,true))
        using(var stream=res.GetResponseStream())
        using(var data=new MemoryStream()){
            var buffer=new byte[32768];
            int n;
            while((n=stream.Read(buffer,0,buffer.Length))>0){
                if(data.Length+n>MaxMetadata)throw new IOException("GitHub 배포 정보의 크기가 너무 큽니다.");
                data.Write(buffer,0,n);
            }
            try{return Parse(group,nightly,Encoding.UTF8.GetString(data.ToArray()));}
            catch(ArgumentException ex){throw new IOException("GitHub 배포 정보를 해석할 수 없습니다.",ex);}
            catch(InvalidOperationException ex){throw new IOException("GitHub 배포 정보를 해석할 수 없습니다.",ex);}
        }
    }
    static void Copy(Stream input,Stream output,long expected,Action<int> progress){
        if(expected<=0 || expected>MaxBytes)throw new IOException("지원 범위를 벗어난 파일 크기입니다.");
        var buffer=new byte[131072];
        int n,shown=-1;
        long total=0;
        var timer=Stopwatch.StartNew();
        while((n=input.Read(buffer,0,buffer.Length))>0){
            total+=n;
            if(total>expected)throw new IOException("파일이 지정된 크기보다 큽니다.");
            if(timer.Elapsed.TotalMinutes>20)throw new IOException("다운로드 시간이 너무 깁니다. 연결을 확인하세요.");
            output.Write(buffer,0,n);
            int percent=(int)(100*total/expected);
            if(progress!=null && percent!=shown){progress(percent);shown=percent;}
        }
        if(total!=expected)throw new IOException("파일이 일부만 다운로드되었습니다.");
    }
    // Never use entry paths as filesystem destinations. Only the exact required
    // archive entries are extracted, to filenames supplied by this program.
    static void Extract(ZipArchive zip,string entry,string path,List<string> created){
        var matches=zip.Entries.Where(e=>e.FullName==entry).ToArray();
        if(matches.Length!=1)throw new IOException("공식 배포본에서 "+Path.GetFileName(path)+" 파일을 확인할 수 없습니다.");
        using(var input=matches[0].Open())
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            created.Add(path);
            Copy(input,output,matches[0].Length,null);
        }
    }
    public static void Stage(Package p,string emptyFolder,Action<string> progress){
        if(p==null)throw new ArgumentNullException("p");
        var target=Target(p.Group,p.Nightly,(p.Group=="deno"?"v":"")+p.Version);
        long size=p.Size;
        string hash=p.Hash;
        if(p.Asset!=target.Asset || p.Url!=target.Url || size<=0 || size>MaxBytes || !Regex.IsMatch(hash??"",@"\A[0-9a-fA-F]{64}\z"))
            throw new IOException("공식 배포 정보를 다시 확인하세요.");
        string dir=Directory.CreateDirectory(emptyFolder).FullName;
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException("업데이트 임시 폴더에 연결 경로를 사용할 수 없습니다.");
        string temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".part");
        var created=new List<string>();
        if(progress==null)progress=delegate{};
        try{
            using(var response=Request(target.Url,false))
            using(var input=response.GetResponseStream())
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created.Add(temp);
                if(response.ContentLength>=0 && response.ContentLength!=size)throw new IOException("GitHub에 등록된 크기와 다릅니다.");
                Copy(input,file,size,percent=>progress(target.Asset+"  "+percent+"%"));
            }
            progress("SHA-256 확인 중…");
            if(!String.Equals(Engine.Hash(temp),hash,StringComparison.OrdinalIgnoreCase))
                throw new IOException("공식 SHA-256과 파일이 일치하지 않아 업데이트를 멈췄습니다.");
            if(target.Group=="yt"){
                File.Move(temp,Path.Combine(dir,"yt-dlp.exe"));
                return;
            }
            progress("검증한 배포 파일 압축 해제 중…");
            using(var stream=File.OpenRead(temp))
            using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)){
                if(target.Group=="deno")Extract(zip,"deno.exe",Path.Combine(dir,"deno.exe"),created);
                else foreach(string name in new[]{"ffmpeg.exe","ffprobe.exe"})
                    Extract(zip,Path.GetFileNameWithoutExtension(target.Asset)+"/bin/"+name,Path.Combine(dir,name),created);
            }
            File.Delete(temp);
        }catch{
            foreach(string path in created)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            throw;
        }
    }
}
