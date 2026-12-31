using System;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Collections.Generic;
using System.Text.Json;

// Public surface for the PowerShell front end. No paths, IDs or transcript data.
public sealed class PulseRow {
 public string date {get;init;}
 public string model {get;init;}
 public long? input_tokens {get;init;}
 public long? cached_input_tokens {get;init;}
 public long? output_tokens {get;init;}
 public long? reasoning_output_tokens {get;init;}
 public long? total_tokens {get;init;}
 public long? cache_write_input_tokens {get;init;}
 internal static PulseRow Make(Usage u,string name=null,string day=null)=>new(){
  date=day,model=name,input_tokens=u.Input,cached_input_tokens=u.Cached,output_tokens=u.Output,
  reasoning_output_tokens=u.Reason,total_tokens=u.Total,cache_write_input_tokens=u.Write
 };
}

public sealed class PulseReport {
 public string mode {get;internal set;}
 public string window {get;internal set;}
 public string timezone {get;internal set;}
 public string as_of {get;internal set;}
 public PulseRow[] daily {get;internal set;}
 public PulseRow[] models {get;internal set;}
 public PulseRow total {get;internal set;}
 public Dictionary<string,int> diagnostics {get;internal set;}
}

// Scan is independent of Store.Index (titles can be missing or ambiguous).
public static class PulseHistory {
 static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
 static readonly Usage Zero=new(0,0,0,0,0,0);
 internal sealed record Entry(DateTimeOffset At,string Turn,string Model,bool Direct,string Id,Usage Last,Usage Total);
 // Encode only normalized usage events. No messages or raw log fragments survive a scan.
 // Private temporary spool, shared by the history reader only. Windows deletes it
 // even on abnormal exit. Packets contain counters and identifiers, never prompts.
 internal sealed class Spool:IDisposable {
  FileStream file;
  static FileStream Open()=>new(Path.Combine(Path.GetTempPath(),Path.GetRandomFileName()),
   FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,8192,FileOptions.DeleteOnClose|FileOptions.RandomAccess);
  public sealed class Block {
   internal long Offset;
   internal int Length;
   internal byte[] Memory;
   internal Spool Owner;
   public byte[] Bytes(){
    if(Memory!=null)return Memory;
    var data=new byte[Length];Owner.file.Position=Offset;Owner.file.ReadExactly(data);return data;
   }
  }
  public Block Save(byte[] data){
   if(data.Length==0)return new Block{Memory=data};
   file??=Open();
   long offset=file.Length;file.Position=offset;file.Write(data);
   return new Block{Owner=this,Offset=offset,Length=data.Length};
  }
  public void Compact(IEnumerable<Part> live){
   if(file==null||file.Length<8*1024*1024)return;
   if(file.Length<2*live.Sum(x=>(long)x.Events.Length))return;
   var next=Open();
   try{
    var moved=new List<(Block,long)>();
    foreach(var part in live){
     var b=part.Events;if(b.Memory!=null)continue;
     var bytes=b.Bytes();moved.Add((b,next.Position));next.Write(bytes);
    }
    next.Flush();
    foreach(var (b,pos) in moved)b.Offset=pos;
   }catch{next.Dispose();throw;}
   file.Dispose();file=next;
  }
  public void Dispose(){file?.Dispose();file=null;}
 }
 internal sealed record Part(long Length,DateTime Stamp,DateTime Created,string Session,bool HasIdentity,bool Inherited,Spool.Block Events,
    int Errors,int Partial,long Offset,byte[] Guard,string Current,string Model);
 static byte[] Pack(List<Entry> rows,Dictionary<string,string> models){
  if(rows.Count==0&&models.Count==0)return Array.Empty<byte>();
  using var data=new MemoryStream();
  using(var w=new BinaryWriter(new System.IO.Compression.DeflateStream(data,System.IO.Compression.CompressionLevel.Optimal,true))){
   w.Write(models.Count);
   foreach(var (key,val) in models){w.Write(key);w.Write(val);}
   w.Write(rows.Count);
   void Number(long? x)=>w.Write7BitEncodedInt64(x.HasValue?x.Value+1:0);
   void WriteUsage(Usage u){
    w.Write(u!=null);if(u==null)return;
    Number(u.Input);Number(u.Cached);Number(u.Output);Number(u.Reason);Number(u.Total);Number(u.Write);
   }
   foreach(var e in rows){
    w.Write(e.At.UtcTicks);w.Write(e.Turn);w.Write(e.Model);w.Write(e.Direct);w.Write(e.Id);WriteUsage(e.Last);WriteUsage(e.Total);
   }
  }
  return data.ToArray();
 }
 static List<Entry> Unpack(byte[] bytes,Dictionary<string,string> models=null){
  if(bytes.Length==0)return new();
  using var r=new BinaryReader(new System.IO.Compression.DeflateStream(new MemoryStream(bytes),System.IO.Compression.CompressionMode.Decompress));
  for(int n=r.ReadInt32();n>0;n--){
   var key=r.ReadString();var value=r.ReadString();
   if(models!=null)models[key]=value;
  }
  int count=r.ReadInt32();
  var rows=new List<Entry>(count);
  long? Number(){long n=r.Read7BitEncodedInt64();return n==0?null:n-1;}
  Usage ReadUsage()=>r.ReadBoolean()?new Usage(Number(),Number(),Number(),Number(),Number(),Number()):null;
  for(int i=0;i<count;i++)rows.Add(new(new DateTimeOffset(r.ReadInt64(),TimeSpan.Zero),r.ReadString(),r.ReadString(),r.ReadBoolean(),r.ReadString(),ReadUsage(),ReadUsage()));
  return rows;
 }
 // Most of a large rollout is tool output. Check the outer type before buffering the line.
 static bool SkipLine(ReadOnlySpan<byte> bytes){
  var head=bytes[..Math.Min(bytes.Length,512)];
  int at=head.IndexOf("\"type\":\""u8);
  if(at<0)return false;
  var s=head[at..];
  return s.StartsWith("\"type\":\"response_item\""u8)||s.StartsWith("\"type\":\"compacted\""u8)||
    s.StartsWith("\"type\":\"world_state\""u8)||s.StartsWith("\"type\":\"event_msg\",\"payload\":{\"type\":\"item_"u8)||
    s.StartsWith("\"type\":\"event_msg\",\"payload\":{\"type\":\"user_message\""u8)||
    s.StartsWith("\"type\":\"event_msg\",\"payload\":{\"type\":\"agent_message\""u8);
 }
 static Usage Plus(Usage a,Usage b){
  checked {return new(a.Input+b.Input,a.Cached+b.Cached,a.Output+b.Output,
                      a.Reason+b.Reason,a.Total+b.Total,a.Write+b.Write);}
 }
 static Usage Normalize(Usage u,bool separateReasoning=false){
  if(u==null||u.Total!=null)return u;
  if(u.Input==null||u.Output==null)return null;
  return u with {Total=checked(u.Input+u.Output+(separateReasoning?(u.Reason??0):0))};
 }
 static string First(params string[] values)=>values.FirstOrDefault(v=>!string.IsNullOrWhiteSpace(v))??"";
 static string Label(string s){
  var chars=s[..Math.Min(160,s.Length)].ToCharArray();
  for(int i=0;i<chars.Length;i++)if(char.IsControl(chars[i])||char.GetUnicodeCategory(chars[i])==UnicodeCategory.Format)chars[i]='?';
  return new string(chars);
 }
 static DateTimeOffset Instant(string s){
  if(s!=null&&s.Length>=20&&s[10]=='T'&&(s.EndsWith('Z')||((s[^6]=='+'||s[^6]=='-')&&s[^3]==':'))
     &&DateTimeOffset.TryParse(s,Inv,DateTimeStyles.AdjustToUniversal,out var t))return t;
  throw new FormatException("Expected ISO timestamp with UTC offset");
 }
 static readonly string[] Keys={"input_tokens","cached_input_tokens","output_tokens","reasoning_output_tokens","total_tokens","cache_write_input_tokens"};
 static void Validate(JsonElement obj){
  foreach(var key in Keys)if(obj.Get(key).ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)&&obj.Num(key)==null)
   throw new FormatException("Invalid counter");
 }
 static Part Read(FileInfo f,byte[] buffer,Part old,Spool spool){
  long size=f.Length;var stamp=f.LastWriteTimeUtc;
  string stem=Path.GetFileNameWithoutExtension(f.Name);
  string sid=stem.Length>=36 && Guid.TryParseExact(stem[^36..],"D",out var guid)
   ?guid.ToString():f.Name;
  var entries=new List<Entry>();var models=new Dictionary<string,string>();
  string current="",model="";int errors=0;bool identified=false,inherited=false;
  void Accept(ReadOnlyMemory<byte> line){
   try{
    using var doc=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=256});
    var r=doc.RootElement;var p=r.Get("payload");var kind=r.Str("type");var type=p.Str("type");
    if(kind=="session_meta"){
     if(!identified){
      var identity=First(p.Str("id"),p.Str("thread_id"));
      if(identity.Length!=0){sid=identity;identified=true;inherited=First(p.Str("parent_thread_id"),p.Str("forked_from_id"))!="";}
     }
     model=First(p.Str("model"),model);return;
    }
    var turn=First(p.Str("turn_id"),current);
    if(kind=="turn_context"){current=turn;model=First(p.Str("model"),model);models[turn]=model;return;}
    if(kind=="event_msg"&&(type=="task_started"||type=="turn_started")){current=turn;inherited=false;return;}
    if(kind=="event_msg"&&type=="thread_settings_applied"){model=First(p.Get("thread_settings").Str("model"),model);return;}
    bool direct=kind=="token_usage_record";
    // Child rollouts can open with copied checkpoints for another turn.
    if(inherited){
     if(direct&&p.Str("thread_id")==sid)inherited=false;
     else return;
    }
    var info=p.Get("info");
    if(!direct&&(kind!="event_msg"||type!="token_count"||info.ValueKind!=JsonValueKind.Object))return;
    Validate(direct?p.Get("usage"):info.Get("last_token_usage"));
    Validate(direct?p.Get("thread_token_usage"):info.Get("total_token_usage"));
    var counters=Counters.Parse(p,direct);
    var last=Normalize(counters.Last,!direct&&info.Get("last_usage_includes_reasoning").ValueKind==JsonValueKind.False);
    var total=Normalize(counters.Thread);
    if(last==null&&total==null){errors++;return;}
    var name=First(counters.Model,models.GetValueOrDefault(turn),model,"unknown");
    entries.Add(new(Instant(r.Str("timestamp")),turn,Label(name),direct,First(counters.Id),last,total));
   }catch(Exception e) when(e is JsonException or FormatException or OverflowException or InvalidOperationException){errors++;}
  }
  // Re-read a small boundary sample to detect replacement or truncate-and-regrow.
  using var stream=f.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
  long offset=0;
  if(old!=null&&size>old.Length&&old.Created==f.CreationTimeUtc&&stamp>=old.Stamp){
   stream.Position=old.Offset-old.Guard.Length;
   stream.ReadExactly(buffer.AsSpan(0,old.Guard.Length));
   if(buffer.AsSpan(0,old.Guard.Length).SequenceEqual(old.Guard)){
    offset=old.Offset;sid=old.Session;identified=old.HasIdentity;inherited=old.Inherited;current=old.Current;model=old.Model;
    errors=old.Errors;entries=Unpack(old.Events.Bytes(),models);
   }
  }
  stream.Position=offset;
  using var tail=new MemoryStream();
  long remaining=size-offset;bool skip=false;long complete=offset;
  while(remaining>0){
   int n=stream.Read(buffer,0,(int)Math.Min(remaining,buffer.Length));
   if(n==0)throw new EndOfStreamException();
   remaining-=n;
   for(int i=0;i<n;){
    int j=Array.IndexOf(buffer,(byte)10,i,n-i);
    int len=(j<0?n:j)-i;
    if(!skip){
     ReadOnlyMemory<byte> bytes=buffer.AsMemory(i,len);
     if(tail.Length!=0||j<0){
      tail.Write(buffer,i,len);
      bytes=tail.GetBuffer().AsMemory(0,(int)tail.Length);
     }
     skip=SkipLine(bytes.Span);
     if(j>=0&&!skip)Accept(bytes);
    }
    if(j<0)break;
    i=j+1;complete=size-remaining-n+i;tail.SetLength(0);skip=false;
   }
  }
  byte[] guard=new byte[(int)Math.Min(complete,128)];
  stream.Position=complete-guard.Length;stream.ReadExactly(guard);
  var data=Pack(entries,models);
  var block=spool?.Save(data)??new Spool.Block{Memory=data};
  return new(size,stamp,f.CreationTimeUtc,sid,identified,inherited,block,errors,complete<size?1:0,complete,guard,current,model);
 }
 static IEnumerable<(Entry E,Usage U)> Reconcile(List<Entry> rows,Dictionary<string,int> d){
  var seen=new HashSet<Entry>();var ids=new HashSet<string>();var events=new List<Entry>();
  foreach(var e in rows.OrderBy(x=>x.At)){
   if(!seen.Add(e)||(e.Direct&&e.Id!=""&&!ids.Add(e.Id))){d["duplicates"]++;continue;}
   events.Add(e);
  }
  // Resolve both orders of direct/sample pairs before applying a date filter.
  // Equal cumulative values in different runs can be legitimate after reset.
  var runs=new int[events.Count];var anchored=new HashSet<int>();var paired=new HashSet<int>();
  var byId=new Dictionary<string,int>();
  var exact=new Dictionary<(string,Usage),Queue<int>>();
  var waiting=new Dictionary<(string,long?,long?,long?),Queue<int>>();
  int run=0;long? previous=null;
  for(int i=0;i<events.Count;i++){
   var e=events[i];
   if(e.Total!=null){
    if(previous!=e.Total.Total){run++;previous=e.Total.Total;}
    runs[i]=run;
   }
   if(!e.Direct||e.Last==null)continue;
   if(e.Id!="")byId[e.Id]=i;
   if(e.Total!=null)anchored.Add(run);
   if(e.Turn!=""&&e.Last.Input!=null&&e.Last.Output!=null){
    if(!exact.TryGetValue((e.Turn,e.Last),out var list))exact[(e.Turn,e.Last)]=list=new();
    list.Enqueue(i);
   }
   var key=(e.Turn,e.Last.Input,e.Last.Output,e.Last.Total);
   if(!waiting.TryGetValue(key,out var q))waiting[key]=q=new Queue<int>();
   q.Enqueue(i);
  }
  var samples=new HashSet<int>();
  for(int i=0;i<events.Count;i++){
   var e=events[i];if(e.Direct)continue;
   bool dup=e.Total!=null&&(anchored.Contains(runs[i])||!samples.Add(runs[i]));
   int j=byId.GetValueOrDefault(e.Id,-1);
   // A delayed snapshot can have a different cumulative baseline. Pair full
   // usage tuples one-to-one within the same turn, even beyond five seconds.
   if(j<0&&e.Id==""&&e.Last!=null&&exact.TryGetValue((e.Turn,e.Last),out var matches)){
    while(matches.Count>0&&paired.Contains(matches.Peek()))matches.Dequeue();
    if(matches.Count>0)j=matches.Dequeue();
   }
   if(j<0&&!dup&&e.Last!=null&&waiting.TryGetValue((e.Turn,e.Last.Input,e.Last.Output,e.Last.Total),out var q)){
    while(q.Count>0&&(paired.Contains(q.Peek())||(e.At-events[q.Peek()].At).TotalSeconds>5))q.Dequeue();
    if(q.Count>0){
     var direct=events[q.Peek()];
     if(Math.Abs((direct.At-e.At).TotalSeconds)<=5&&(e.Id==""||direct.Id=="")
         &&(e.Total==null||direct.Total==null))j=q.Dequeue();
    }
   }
   if(j>=0){
    paired.Add(j);
    if(events[j].Total==null)events[j]=events[j] with {Total=e.Total};
    dup=true;
   }
   if(dup){events[i]=null;d["duplicates"]++;}
  }
  Usage baseline=null,paid=Zero;
  foreach(var e in events){
   if(e==null)continue;
   if(e.Total==null){
    if(e.Last.Total>0){yield return (e,e.Last);paid=Plus(paid,e.Last);}
    continue;
   }
   var prior=baseline;var covered=paid;baseline=e.Total;paid=Zero;
   if(e.Direct&&e.Last!=null){
    if(prior!=null&&baseline.Total<prior.Total)d["resets"]++;
    if(e.Id==""&&prior!=null&&prior.Total==baseline.Total){d["duplicates"]++;continue;}
    long before=prior==null||baseline.Total<prior.Total?0:prior.Total.Value;
    if(baseline.Total-before-covered.Total>e.Last.Total)d["baselines"]++;
    if(e.Last.Total>0)yield return (e,e.Last);
    continue;
   }
   if(prior!=null&&prior.Total==baseline.Total){d["duplicates"]++;continue;}
   var inc=prior==null?null:baseline.Delta(prior);
   if(prior!=null&&inc==null)d["resets"]++;
   if(inc==null){
    // Never move an entire unknown prefix into the first visible day.
    if(e.Last==null||(covered.Total>0&&baseline.Total<=covered.Total)){d["baselines"]++;continue;}
    inc=e.Last;
    if(baseline.Total-inc.Total>covered.Total)d["baselines"]++;
   }else if(covered.Total>0){
    inc=inc.Delta(covered);
    if(inc==null){d["errors"]++;continue;}
   }
   // An unexplained cumulative jump cannot be attributed to a single request.
   if(e.Last!=null&&inc.Total>e.Last.Total){d["baselines"]++;inc=e.Last;}
   if(inc.Total>0)yield return (e,inc);
  }
 }

 internal static List<(Entry E,Usage U)> Scan(string home,Dictionary<string,Part> cache,out Dictionary<string,int> diagnostics,TotalsIndex totals=null){
  var d=diagnostics=new Dictionary<string,int>{{"files",0},{"errors",0},{"partial",0},{"duplicates",0},{"resets",0},{"baselines",0}};
  var groups=new Dictionary<string,List<Part>>();var buffer=new byte[65536];
  var stale=cache==null?null:new HashSet<string>(cache.Keys);
  bool found=false;
  foreach(string folder in new[]{"sessions","archived_sessions"}){
   var dir=new DirectoryInfo(Path.Combine(home,folder));
   if(!dir.Exists||dir.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
   found=true;
   var stack=new Stack<DirectoryInfo>();stack.Push(dir);
   while(stack.Count>0){
    var sub=stack.Pop();
    try{
     foreach(var child in sub.EnumerateDirectories())
      if(!child.Attributes.HasFlag(FileAttributes.ReparsePoint))stack.Push(child);
     foreach(var f in sub.EnumerateFiles("rollout-*.jsonl")){
      try{
       if(f.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
       var key=f.FullName;stale?.Remove(key);
       Part part=cache?.GetValueOrDefault(key);
       if(part==null||part.Length!=f.Length||part.Stamp!=f.LastWriteTimeUtc||part.Created!=f.CreationTimeUtc){
        part=Read(f,buffer,part,totals?.Storage);if(cache!=null)cache[key]=part;
       }
       d["files"]++;d["errors"]+=part.Errors;d["partial"]+=part.Partial;
       if(!groups.TryGetValue(part.Session,out var rows))groups[part.Session]=rows=new List<Part>();
       rows.Add(part);
      }catch(Exception e) when(e is IOException or UnauthorizedAccessException){d["errors"]++;}
     }
    }catch(Exception e) when(e is IOException or UnauthorizedAccessException){d["errors"]++;}
   }
  }
  if(stale!=null)foreach(var key in stale)cache.Remove(key);
  if(!found)throw new DirectoryNotFoundException("No sessions or archived_sessions directory");
  if(totals!=null){totals.Storage.Compact(cache.Values);totals.Update(groups,d);return null;}
  var ids=new HashSet<string>();var result=new List<(Entry E,Usage U)>();
  foreach(var pair in groups.Values.SelectMany(parts=>Reconcile(parts.SelectMany(p=>Unpack(p.Events.Bytes())).ToList(),d)).OrderBy(x=>x.E.At)){
   if(pair.E.Id!=""&&!ids.Add(pair.E.Id)){d["duplicates"]++;continue;}
   result.Add(pair);
  }
  return result;
 }
 internal sealed class TotalsIndex {
  // The dock only needs timestamps, amounts and response identity. Keep full rows compressed.
  readonly record struct Point(long Ticks,long Amount,Guid Id);
  // Fixed-size fingerprints only for the rolling totals. Full IDs stay in the compressed events.
  static Guid Key(string id){
   if(id.Length==0)return Guid.Empty;
   Span<byte> hash=stackalloc byte[32];
   System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(id.AsSpan()),hash);
   return new Guid(hash[..16]);
  }
  sealed record Series(Part[] Parts,Point[] Points,int Errors,int Resets,int Baselines,int Duplicates);
  internal readonly Spool Storage=new();
  readonly Dictionary<string,Series> sessions=new();
  (long Ticks,long Amount)[] recent=Array.Empty<(long,long)>();
  int duplicateIds;
  public long Day,Week;
  public void Clear(){Storage.Dispose();sessions.Clear();recent=Array.Empty<(long,long)>();duplicateIds=0;}
  public void Update(Dictionary<string,List<Part>> groups,Dictionary<string,int> d){
   bool changed=false;
   foreach(var k in sessions.Keys.Where(k=>!groups.ContainsKey(k)).ToArray()){sessions.Remove(k);changed=true;}
   foreach(var (sid,parts) in groups){
    if(!sessions.TryGetValue(sid,out var series)||!series.Parts.SequenceEqual(parts)){
     var counts=new Dictionary<string,int>{{"errors",0},{"duplicates",0},{"resets",0},{"baselines",0}};
     var events=parts.SelectMany(p=>Unpack(p.Events.Bytes())).ToList();
     var points=Reconcile(events,counts).Select(x=>new Point(x.E.At.UtcTicks,x.U.Total.Value,Key(x.E.Id))).ToArray();
     sessions[sid]=series=new(parts.ToArray(),points,counts["errors"],counts["resets"],counts["baselines"],counts["duplicates"]);
     changed=true;
    }
    d["errors"]+=series.Errors;d["duplicates"]+=series.Duplicates;d["resets"]+=series.Resets;d["baselines"]+=series.Baselines;
   }
   if(changed){
    duplicateIds=0;
    var seen=new HashSet<Guid>();
    var cutoff=DateTime.UtcNow.AddDays(-9).Ticks;
    var keep=new List<(long,long)>();
    foreach(var point in groups.Keys.SelectMany(key=>sessions[key].Points).OrderBy(pt=>pt.Ticks)){
     if(point.Id!=Guid.Empty&&!seen.Add(point.Id)){duplicateIds++;continue;}
     if(point.Ticks>=cutoff)keep.Add((point.Ticks,point.Amount));
    }
    recent=keep.ToArray();
   }
   d["duplicates"]+=duplicateIds;
   var now=DateTime.UtcNow;
   long lower=now.AddHours(-24).Ticks,first=now.ToLocalTime().Date.AddDays(-6).ToUniversalTime().Ticks;
   Day=Week=0;
   checked{foreach(var (time,n) in recent){
    if(time>=now.Ticks)break;
    if(time>=lower)Day+=n;
    if(time>=first)Week+=n;
   }}
  }
 }
 static TimeZoneInfo Zone(string name){
  if(name=="local")return TimeZoneInfo.Local;
  if(name=="UTC")return TimeZoneInfo.Utc;
  if(name.Length==6&&(name[0]=='+'||name[0]=='-')&&TimeSpan.TryParseExact(name[1..],@"hh\:mm",Inv,out var span))
   return TimeZoneInfo.CreateCustomTimeZone(name,name[0]=='-'?-span:span,name,name);
  return TimeZoneInfo.FindSystemTimeZoneById(name);
 }
 public static PulseReport Query(string home,string mode,string start,string end,string zone,string now){
  var t=string.IsNullOrEmpty(now)?DateTimeOffset.UtcNow:Instant(now);
  var tz=Zone(zone);
  DateTime Day(DateTimeOffset time)=>TimeZoneInfo.ConvertTime(time,tz).Date;
  DateTime Parse(string s)=>DateTime.ParseExact(s,"yyyy-MM-dd",Inv);
  string Date(DateTime day)=>day.ToString("yyyy-MM-dd",Inv);
  var first=Day(t);var last=first;var lower=t.AddHours(-24);
  switch(mode){
   case "last24h":break;
   case "last7d":first=last.AddDays(-6);break;
   case "date":first=last=Parse(start);break;
   case "range":first=Parse(start);last=Parse(end);break;
   default:throw new ArgumentException("Unknown mode");
  }
  if(last<first)throw new ArgumentException("Start must be <= end");
  var items=Scan(string.IsNullOrEmpty(home)?Store.Home:home,null,out var d);
  var days=new Dictionary<(string Day,string Model),Usage>();
  var models=new Dictionary<string,Usage>();var all=Zero;
  foreach(var (e,u) in items){
   var date=Day(e.At);
   if(mode=="last24h" ? e.At<lower||e.At>=t : date<first||date>last||(mode=="last7d"&&e.At>=t))continue;
   var key=(Date(date),e.Model);
   days[key]=Plus(days.GetValueOrDefault(key,Zero),u);
   models[e.Model]=Plus(models.GetValueOrDefault(e.Model,Zero),u);
   all=Plus(all,u);
  }
  return new PulseReport{
   mode=mode,timezone=zone,as_of=t.ToString("O",Inv),
   window=mode=="last24h"?$"[{lower:O}, {t:O})":$"{Date(first)} .. {Date(last)}",
   daily=days.OrderBy(p=>p.Key.Day,StringComparer.Ordinal).ThenBy(p=>p.Key.Model,StringComparer.Ordinal)
             .Select(p=>PulseRow.Make(p.Value,p.Key.Model,p.Key.Day)).ToArray(),
   models=models.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>PulseRow.Make(p.Value,p.Key)).ToArray(),
   total=PulseRow.Make(all),diagnostics=d
  };
 }
}
