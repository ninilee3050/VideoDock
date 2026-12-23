using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

public partial class DockApp {
    // YouTube already supplies a site-wide video id. Generic site ids may
    // just be the last path component of two completely unrelated pages.
    static string OutputTag(Job j){
        string host=new Uri(j.Url).Host;
        if(host=="youtube.com" || host=="youtu.be" || host.EndsWith(".youtube.com",StringComparison.OrdinalIgnoreCase))
            return "";
        return " ["+j.Source.Substring(0,12)+"]";
    }

    // --no-overwrites protects existing media but would reuse a zero-byte
    // placeholder. Only set aside empty, tracked files for this very job.
    void PrepareRetry(Job job){
        string folder=Path.GetFullPath(job.O.Folder).TrimEnd('\\')+"\\";
        foreach(var row in records.Where(r=>!r.Unresolved && r.Profile==job.Profile && (r.Origin??r.Source)==job.Source)){
            foreach(string file in new[]{row.FileName}.Concat(row.Files??new string[0]).Distinct()){
                if(!File.Exists(file))continue;
                string path=Path.GetFullPath(file);
                if(!path.StartsWith(folder,StringComparison.OrdinalIgnoreCase))continue;
                var f=new FileInfo(path);
                if(f.Length!=0 || (f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                if(!Regex.IsMatch(f.Extension,@"^\.(mp4|mkv|webm|mov|mp3|flac|wav|m4a|srt|jpg|jpeg)$",RegexOptions.IgnoreCase))continue;
                string target=Path.Combine(f.DirectoryName,".vd-empty-"+Guid.NewGuid().ToString("N")+".bak");
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Delete)){
                    if(stream.Length!=0)continue;
                    File.Move(path,target);
                }
                job.Note("빈 파일을 따로 보관했습니다. "+target);
            }
        }
    }

    class ResultSet {
        public readonly List<Record> Rows=new List<Record>();
        public readonly List<string> Notes=new List<string>();
        public int MissingSubs, MissingThumbs, MissingEmbed, InvalidMedia;
        public Exception Issue;
        public bool HistoryFailed;
        public string Error;
    }

    void ReportAttempt(Job j,ResultSet result,string step,int? exitCode,Exception exception){
        var r=result??new ResultSet();
        // History I/O errors have their own event. Only report a second
        // incident here if media or requested extras were also affected.
        if(r.HistoryFailed && !j.Error && exception==null &&
           r.MissingSubs+r.MissingThumbs+r.MissingEmbed+r.InvalidMedia==0)return;
        string code;
        if(exception!=null)code="JOB_EXCEPTION";
        else if(j.SubtitleLimited && r.MissingSubs>0)code="SUBTITLE_HTTP_429";
        else if(j.Signal!=null && (j.Error || j.Signal.Contains("HTTP_")))code=j.Signal;
        else if(r.InvalidMedia>0)code=j.O.Clip?"CLIP_INVALID":"MEDIA_INVALID";
        else if(r.MissingSubs>0)code="SUBTITLE_MISSING";
        else if(r.MissingEmbed>0)code="SUBTITLE_EMBED";
        else if(r.MissingThumbs>0)code="THUMBNAIL_MISSING";
        else code=j.Signal??(j.Error?"TOOL_ERROR":"NO_OUTPUT");
        if(exception==null){
            if(code.StartsWith("SUBTITLE_"))step="자막 처리";
            else if(code.StartsWith("THUMBNAIL_"))step="썸네일 처리";
            else if(j.Error)step=j.Items.Count==0?"영상 정보 조회":"다운로드";
        }
        string counters="대기열  시도 "+j.Attempts+"회 · 동시 작업 설정 "+j.Concurrency+"개 · 경과 "+
            (int)(DateTime.UtcNow-j.StartedUtc).TotalSeconds+"초 · yt-dlp 종료 코드 "+(exitCode.HasValue?exitCode.Value.ToString():"-")
            +Environment.NewLine+"결과  감지 "+j.Items.Count+" · 저장 "+r.Rows.Count+" · 미디어 오류 "+r.InvalidMedia+
            " · 자막 누락 "+r.MissingSubs+" · 합치기 실패 "+r.MissingEmbed+" · 썸네일 누락 "+r.MissingThumbs;
        reports.Write(step,code,exception??r.Issue,j.Url,j.O,counters,j.Partial?"일부 저장":"실패");
    }

    // An error page with a final extension otherwise blocks all subsequent
    // retries with --no-overwrites. Never remove the contents, touch earlier
    // files, or rename a usable intermediate of a failed format conversion.
    static void PreserveInvalid(Job job,string path,ResultSet result){
        if(job.Stopping || !File.Exists(path))return;
        try{
            string folder=Path.GetFullPath(job.O.Folder).TrimEnd('\\')+"\\";
            var file=new FileInfo(path);
            if(!file.FullName.StartsWith(folder,StringComparison.OrdinalIgnoreCase)
                || file.CreationTimeUtc<job.StartedUtc
                || (file.Attributes&FileAttributes.ReparsePoint)!=0)return;
            if(!Regex.IsMatch(file.Extension,@"^\.(mp4|webm|mov|mkv|wav|mp3|m4a|flac|srt|jpg|jpeg)$",RegexOptions.IgnoreCase))return;
            string retained=Path.Combine(file.DirectoryName,".vd-invalid-"+Guid.NewGuid().ToString("N")+".bak");
            using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Delete)){
                File.Move(file.FullName,retained);
            }
            result.Notes.Add("검사에 실패한 파일을 따로 보관했습니다. "+retained);
        }catch(Exception ex){result.Notes.Add("파일을 원래 위치에 유지했습니다. "+ex.Message);}
    }

    // No WPF collections are touched here. Probe the actual files, including
    // when yt-dlp reports a postprocessing error after writing valid media.
    static ResultSet InspectOutputs(Job job,string tools,string tag){
        var result=new ResultSet();
        var o=job.O;
        foreach(var item in job.Items){
            bool media=o.Format<6;
            MediaCheck check=null;
            if(media){
                check=MediaCheck.Inspect(tools,item.Path,o);
                if(!check.Valid){
                    result.InvalidMedia++;
                    if(!String.IsNullOrEmpty(item.Path)){
                        result.Error=check.Error;
                        result.Notes.Add(item.Title+" · "+check.Error);
                        if(check.InvalidContent)PreserveInvalid(job,item.Path,result);
                    }
                    foreach(string sub in item.Subs.Where(s=>s!=null && s.Contains(o.CaptionTemp)))PreserveInvalid(job,sub,result);
                    continue;
                }
                if(o.Clip && o.Subs && item.Subs.Length>0){
                    try{
                        item.Subs=Download.SyncClip(tools,item.Path,item.Subs,o);
                        if(o.Embed)check=MediaCheck.Inspect(tools,item.Path,o);
                    }catch(Exception ex){
                        result.Issue=ex;
                        result.Notes.Add("구간 자막 처리 오류 · "+ex.Message);
                        item.Subs=new string[0];
                    }
                }
            }
            var subs=item.Subs.Where(MediaCheck.Caption).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var thumbs=item.Thumbs.Where(MediaCheck.Picture).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach(string sub in item.Subs.Except(subs,StringComparer.OrdinalIgnoreCase))PreserveInvalid(job,sub,result);
            foreach(string pic in item.Thumbs.Except(thumbs,StringComparer.OrdinalIgnoreCase))PreserveInvalid(job,pic,result);
            if(!o.Clip && o.Embed && check!=null && check.TrackCount==0 && subs.Length>0){
                try{check=Download.EmbedAvailable(tools,item.Path,subs,o);}
                catch(Exception ex){result.Issue=ex;result.Notes.Add("자막 합치기 오류 · "+ex.Message);}
            }
            bool missingSub=o.Subs && subs.Length<(o.Language==3?2:1);
            bool missingThumb=o.Thumb && thumbs.Length==0;
            bool missingEmbed=o.Embed && check!=null && !check.Embedded;
            if(missingSub)result.MissingSubs++;
            if(missingThumb)result.MissingThumbs++;
            if(missingEmbed && !missingSub)result.MissingEmbed++;
            string file=o.Format==6?subs.FirstOrDefault():o.Format==7?thumbs.FirstOrDefault():item.Path;
            if(missingSub||missingThumb||missingEmbed){
                string why=String.Join(" · ",new[]{
                    missingSub?"자막 누락":null,missingThumb?"썸네일 누락":null,
                    missingEmbed?"영상에 자막을 합치지 못했습니다.":null
                }.Where(s=>s!=null));
                result.Notes.Add(item.Title+" · "+why);
            }
            if(String.IsNullOrEmpty(file))continue;
            bool incomplete=missingSub||missingThumb||missingEmbed;
            result.Rows.Add(new Record{
                Title=item.Title, FileName=file, Files=subs.Concat(thumbs).ToArray(),
                Profile=job.Profile, When=DateTime.Now.ToString("yyyy.MM.dd  HH:mm"),
                Key=incomplete?null:item.Key, Source=incomplete||o.Mode!=0?null:job.Source,
                Origin=job.Source, OutputTag=tag, Collection=o.Mode!=0
            });
        }
        return result;
    }

    void FinishJob(Job j,ResultSet result){
        Options o=j.O;
        int saved=result.Rows.Count;
        if(saved>0)j.Result=result.Rows[saved-1].FileName;
        string failure=Job.Hint(j.Log);
        foreach(string note in result.Notes)j.Note(note);
        bool recorded=saved==0 || SaveHistoryBatch(result.Rows);
        result.HistoryFailed=!recorded;
        if(j.Stopping){j.State="중지";j.Info="작업을 중지했습니다.";return;}
        if(saved==0){
            j.State="실패";
            if(!String.IsNullOrEmpty(result.Error))j.Info=result.Error;
            else if(j.Error)j.Info=failure;
            else if(j.Items.Count==0 && o.Mode!=0){j.State="완료";j.Info="조건에 맞는 새 항목이 없습니다.";}
            else if(o.Clip && o.Format<6)j.Info="구간 시작 시각과 영상 길이를 확인하세요.";
            else if(o.Format==6)j.Info="저장 가능한 자막이 없습니다.";
            else if(o.Format==7)j.Info="저장 가능한 썸네일이 없습니다.";
            else j.Info="저장된 파일이 없습니다. 상세 기록을 확인하세요.";
            return;
        }
        j.State="완료";
        var missing=new List<string>();
        bool multi=o.Mode!=0;
        if(result.InvalidMedia>0)missing.Add("미디어 "+result.InvalidMedia+"개 실패");
        if(result.MissingSubs>0)missing.Add(j.SubtitleLimited?"자막 요청 제한(429)":multi?"자막 "+result.MissingSubs+"개 누락":"자막 누락");
        if(result.MissingThumbs>0)missing.Add(multi?"썸네일 "+result.MissingThumbs+"개 누락":"썸네일 누락");
        if(result.MissingEmbed>0)missing.Add("자막 합치기 실패");
        if(j.Error && missing.Count==0)missing.Add("추가 오류 · 상세 확인");
        if(!recorded)missing.Add("기록 저장 실패");
        j.Partial=missing.Count>0;
        if(!j.Partial){j.Info=saved>1?saved+"개 저장":Path.GetFileName(j.Result);return;}
        string what=multi?saved+"/"+j.Items.Count+"개":o.Format<2?"영상":o.Format<6?"음원":o.Format==6?"자막":"썸네일";
        j.Info=what+" 저장 · "+String.Join(" · ",missing);
        j.Note(j.Info);
        if(result.MissingSubs>0)j.Note("나중에 같은 주소로 ‘자막만 (SRT)’을 선택하면 영상 없이 자막만 요청합니다.");
        if(result.MissingEmbed>0)j.Note("영상과 별도 자막 파일은 남아 있습니다.");
    }
}
