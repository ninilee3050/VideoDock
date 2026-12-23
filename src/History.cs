using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

public partial class DockApp {
    // The JSONL on disk is oldest-first. Keep each untouched row verbatim,
    // even if it is unparseable or its path cannot be resolved on this PC.
    sealed class HistoryRow {
        public byte[] Raw;
        public Record Item;
    }
    static readonly UTF8Encoding HistoryUtf8=new UTF8Encoding(false,true);
    List<HistoryRow> historyRows;
    byte[] historyBytes;
    int historyHeader;

    void LoadHistory(){
        try{
            var bytes=File.ReadAllBytes(RecordsFile);
            var rows=new List<HistoryRow>();
            int invalid=0,unresolved=0;
            historyHeader=bytes.Length>=3 && bytes[0]==0xef && bytes[1]==0xbb && bytes[2]==0xbf?3:0;
            for(int start=historyHeader;start<bytes.Length;){
                int end=Array.IndexOf(bytes,(byte)'\n',start);
                int length=(end<0?bytes.Length:end+1)-start;
                var line=new HistoryRow{Raw=new byte[length]};
                Buffer.BlockCopy(bytes,start,line.Raw,0,length);
                rows.Add(line);
                start+=length;
                Record raw;
                try{
                    string text=HistoryUtf8.GetString(line.Raw);
                    if(String.IsNullOrWhiteSpace(text))continue;
                    raw=json.Deserialize<Record>(text);
                    if(raw==null || String.IsNullOrWhiteSpace(raw.FileName)){invalid++;continue;}
                }catch(Exception){invalid++;continue;}
                try{line.Item=portable.ConvertPaths(raw,false);}
                catch(Exception){
                    unresolved++;
                    raw.Unresolved=true;
                    line.Item=raw;
                }
            }
            if(invalid!=0)startupNotes.Add("읽지 못한 기록 "+invalid+"줄을 원본 그대로 보관했습니다.");
            if(unresolved!=0)startupNotes.Add("경로를 확인할 수 없는 기록 "+unresolved+"건이 있습니다. 포터블 폴더 경로를 짧게 바꿔 보세요.");
            if(invalid+unresolved>0)reports.Write("기록 읽기","HISTORY_PARTIAL",
                counters:"읽기 오류 "+invalid+"줄 · 경로 확인 필요 "+unresolved+"건",outcome:"일부 확인 필요");
            historyRows=rows;historyBytes=bytes;
            foreach(var row in rows.AsEnumerable().Reverse())if(row.Item!=null)records.Add(row.Item);
        }catch(Exception e){reports.Write("기록 읽기","HISTORY_READ",e);startupNotes.Add("기록 읽기 실패  "+e.Message);}
    }

    // Match an individual retry by path or by source and profile. A playlist
    // shares an address across entries, so only a path match is safe there.
    sealed class HistoryKeys {
        readonly HashSet<string> paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> origins=new HashSet<string>(StringComparer.Ordinal);
        static string SourceKey(Record r){
            var origin=r.Origin??r.Source;
            return r.Collection || String.IsNullOrEmpty(origin)?null:r.Profile+"|"+origin;
        }
        public bool Matches(Record r){
            return paths.Contains(r.Profile+"|"+r.FileName) || origins.Contains(SourceKey(r));
        }
        public void Add(Record r){
            paths.Add(r.Profile+"|"+r.FileName);
            string source=SourceKey(r);
            if(source!=null)origins.Add(source);
        }
    }
    void DeleteHistory(Record record){
        CommitHistory(null,record);
    }
    bool SaveHistoryBatch(List<Record> updates){
        return updates.Count==0 || CommitHistory(updates,null);
    }
    bool CommitHistory(List<Record> updates,Record remove){
        try{
            if(historyRows==null)throw new IOException("기록을 읽을 수 없습니다. 앱을 다시 열어 주세요.");
            var next=new List<HistoryRow>();
            var added=new List<HistoryRow>();
            var replaced=new HashSet<Record>();
            if(updates!=null){
                var keys=new HistoryKeys();
                foreach(var r in updates.AsEnumerable().Reverse()){
                    if(keys.Matches(r))continue;
                    keys.Add(r);
                    string line=json.Serialize(portable.ConvertPaths(r,true))+"\n";
                    added.Add(new HistoryRow{Item=r,Raw=HistoryUtf8.GetBytes(line)});
                }
                added.Reverse();
                foreach(var row in historyRows){
                    var r=row.Item;
                    if(r==null || r.Unresolved || !keys.Matches(r))next.Add(row);
                    else replaced.Add(r);
                }
            }else{
                foreach(var row in historyRows){
                    if(row.Item==null || (remove!=null && row.Item!=remove))next.Add(row);
                    else replaced.Add(row.Item);
                }
            }
            // An unterminated last line must not consume the next JSON object.
            if(added.Count>0 && next.Count>0){
                var last=next.Last();
                if(last.Raw.Last()!='\n')next[next.Count-1]=new HistoryRow{
                    Item=last.Item,Raw=last.Raw.Concat(new[]{(byte)'\n'}).ToArray()};
            }
            next.AddRange(added);
            byte[] bytes;
            using(var stream=new MemoryStream()){
                stream.Write(historyBytes,0,historyHeader);
                foreach(var row in next)stream.Write(row.Raw,0,row.Raw.Length);
                bytes=stream.ToArray();
            }
            if(!File.ReadAllBytes(RecordsFile).SequenceEqual(historyBytes))
                throw new IOException("기록이 외부에서 변경됐습니다. 앱을 다시 열어 주세요.");
            if(bytes.SequenceEqual(historyBytes))return true;
            if(replaced.Count!=0)Portable.AtomicBytes(RecordsFile+".bak",historyBytes);
            Portable.AtomicBytes(RecordsFile,bytes);
            historyRows=next;historyBytes=bytes;
            foreach(var r in replaced)records.Remove(r);
            foreach(var row in added)records.Insert(0,row.Item);
            FilterRecords();
            return true;
        }catch(Exception e){
            reports.Write("기록 저장",updates!=null?"HISTORY_WRITE":remove==null?"HISTORY_CLEAR":"HISTORY_DELETE",e);
            Status("기록 저장 오류  "+e.Message,true);
            return false;
        }
    }
}
