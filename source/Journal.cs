using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using System.Text;
using J=System.Text.Json.JsonElement;

static class Fields {
 public static J Get(this J p,string k)=>p.ValueKind==JsonValueKind.Object && p.TryGetProperty(k,out var q)?q:default;
 public static string Str(this J p,string k)=>p.Get(k) is {ValueKind:JsonValueKind.String} x?x.GetString():null;
 public static long? Num(this J p,string k)=>p.Get(k) is {ValueKind:JsonValueKind.Number} x && x.TryGetInt64(out var v)&&v>=0?v:null;
}
record Usage(long? Input,long? Cached,long? Output,long? Reason,long? Total,long? Write){
 public static Usage Parse(J x)=>x.ValueKind!=JsonValueKind.Object?null:new(x.Num("input_tokens"),x.Num("cached_input_tokens"),x.Num("output_tokens"),x.Num("reasoning_output_tokens"),x.Num("total_tokens"),x.Num("cache_write_input_tokens"));
 public Usage Delta(Usage a){
  if(a==null)return this;
  var u=new Usage(Input-a.Input,Cached-a.Cached,Output-a.Output,Reason-a.Reason,Total-a.Total,Write-a.Write);
  return u.Input<0||u.Cached<0||u.Output<0||u.Reason<0||u.Total<0||u.Write<0?null:u;
 }
}
// Both readers decode the same wire fields. Never add the nested snapshots.
readonly record struct Counters(Usage Last,Usage Thread,string Id,string Model) {
 public static Counters Parse(J p,bool direct){
  var info=p.Get("info");
  var raw=direct?p.Get("usage"):info.Get("last_token_usage");
  return new(Usage.Parse(raw),Usage.Parse(direct?p.Get("thread_token_usage"):info.Get("total_token_usage")),
   p.Str("response_id")??raw.Str("response_id")??info.Str("response_id"),
   p.Str("response_model")??raw.Str("response_model")??info.Str("response_model")??p.Str("model")??info.Str("model"));
 }
}
sealed class Turn {
 public string Id,Model,State="running";
 public Usage Baseline,Direct,Sample;
 public Usage Used=>Direct??Sample;
 public int Requests,Samples;
 public HashSet<string> Ids=new(),Models=new();
 public long? Start,First,Last,TTFT,Duration;
 public long? Delay=>TTFT??(First>=Start?First-Start:null);
 public long? Window=>Duration!=null&&Delay!=null?Duration-Delay:Last-First;
}
record Stats(long? Context,long? Limit,Usage Sum,long? Output,long? Window,long? Delay,
 string Model,string State,Usage Used,int Requests,long? Duration,long? First,bool Estimate,long? Span);

// Read only complete records. Never retain messages, tool payloads or transcript text.
sealed class Journal {
 readonly byte[] chunk=new byte[32768];
 readonly Dictionary<string,Turn> turns=new();
 readonly List<Turn> order=new();
 Turn current;
 string model;
 long? context,limit;
 Usage sum,previous;
 long offset;
 DateTime stamp;
 public readonly string Path;
 public Journal(string path){Path=path;}
 Turn Find(string id){
  if(string.IsNullOrEmpty(id))return current;
  if(!turns.TryGetValue(id,out var t)){
   turns[id]=t=new Turn{Id=id,Model=model,Baseline=sum};
   order.Add(t);
  }
  return t;
 }
 // For compact JSONL the record and event types precede the payload.
 // Fall back to parsing unknown layouts rather than dropping counters.
 bool Skip(ReadOnlySpan<byte> bytes){
  var head=bytes[..Math.Min(bytes.Length,1024)];
  int tag=head.IndexOf("\"type\":\""u8);
  if(tag>=0 && head[tag..].StartsWith("\"type\":\"compacted\""u8)){context=null;return true;}
  if(head.IndexOf("\"type\":\"response_item\""u8)>=0||head.IndexOf("\"type\":\"world_state\""u8)>=0||head.IndexOf("\"type\":\"session_meta\""u8)>=0)return true;
  if(head.IndexOf("\"type\":\"event_msg\""u8)<0)return false;
  if(head.IndexOf("\"type\":\"item_completed\""u8)>=0||head.IndexOf("\"type\":\"item_started\""u8)>=0){
   int at=head.IndexOf("\"item\":{\"type\":\""u8);
   if(at>=0 && at+36<head.Length)return !head[at..].StartsWith("\"item\":{\"type\":\"AgentMessage\""u8);
  }
  return head.IndexOf("\"type\":\"user_message\""u8)>=0||head.IndexOf("\"type\":\"agent_message\""u8)>=0;
 }
 void Append(ReadOnlyMemory<byte> line){
  using var doc=JsonDocument.Parse(line);
  var root=doc.RootElement; var p=root.Get("payload");var kind=root.Str("type");
  if(kind=="compacted"){context=null;return;}
  if(kind!="turn_context"&&kind!="token_usage_record"&&kind!="event_msg")return;
  var t=Find(p.Str("turn_id"));
  long? Time()=>DateTimeOffset.TryParse(root.Str("timestamp"),out var ts)?ts.ToUnixTimeMilliseconds():null;
  if(kind=="turn_context"){model=p.Str("model")??model;if(t!=null)t.Model=model;return;}
  if(kind=="token_usage_record"){
   if(t==null)return;
   var record=Counters.Parse(p,true);var last=record.Last;
   var rid=record.Id;
   if(last!=null&&(string.IsNullOrEmpty(rid)||t.Ids.Add(rid))){
    t.Requests++; t.Last=Time()??t.Last;
    var response=record.Model;
    if(!string.IsNullOrEmpty(response))t.Models.Add(response);
   }
   t.Direct=Usage.Parse(p.Get("turn_token_usage"))??t.Direct;
   sum=record.Thread??sum;
   context=(last?.Input+last?.Output)??context;
   return;
  }
  switch(p.Str("type")){
   case "task_started":case "turn_started":
    if(t!=null){current=t;t.Start=Time();t.Baseline=sum;t.State="running";}
    limit=p.Num("model_context_window")??limit;break;
   case "task_complete":case "turn_completed":case "turn_aborted":
    if(t!=null){t.State=p.Str("type")=="turn_aborted"?"interrupted":"complete";t.TTFT=p.Num("time_to_first_token_ms");t.Duration=p.Num("duration_ms");}break;
   case "token_count":
    var info=p.Get("info");limit=info.Num("model_context_window")??limit;
    var sample=Counters.Parse(p,false);var total=sample.Thread;var last=sample.Last;
    if(last==null||total==null)break;
    context=last.Input+last.Output+(info.Get("last_usage_includes_reasoning").ValueKind==JsonValueKind.False?last.Reason??0:0)??context;
    if(previous==total)break;
    previous=sum=total;
    if(t!=null){t.Sample=total.Delta(t.Baseline);t.Samples++;if(t.Requests==0)t.Last=Time()??t.Last;}break;
   case "thread_settings_applied":model=p.Get("thread_settings").Str("model")??model;break;
   case "item_started":case "item_completed":
    if(t!=null&&p.Get("item").Str("type")=="AgentMessage"&&p.Num("started_at_ms") is long at)t.First=Math.Min(t.First??at,at);
    break;
   case "thread_rolled_back":
    for(long k=p.Num("num_turns")??0;k>0&&order.Count>0;k--){turns.Remove(order[^1].Id);order.RemoveAt(order.Count-1);}
    current=order.LastOrDefault();break;
  }
 }
 public Stats Read(bool details){
  var f=new FileInfo(Path);
  if(f.Length<offset || (offset==f.Length&&stamp!=f.LastWriteTimeUtc)){turns.Clear();order.Clear();current=null;sum=previous=null;model=null;context=limit=null;offset=0;}
  long added=f.Length-offset;
  if(offset<f.Length){
   using var stream=File.Open(Path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
   stream.Position=offset;
   var buf=chunk;using var line=new MemoryStream();
   int n;bool skipping=false;
   while((n=stream.Read(buf))>0){
    int i=0;
    while(i<n){
     int j=Array.IndexOf(buf,(byte)10,i,n-i);
     int count=(j<0?n:j)-i;
     if(!skipping){
      ReadOnlyMemory<byte> bytes=buf.AsMemory(i,count);
      if(line.Length!=0||j<0){
       line.Write(buf,i,count);
       bytes=line.GetBuffer().AsMemory(0,(int)line.Length);
      }
      skipping=Skip(bytes.Span);
      if(j>=0&&!skipping){
       try{Append(bytes);}catch(JsonException){}
      }
     }
     if(j<0)break;
     skipping=false;line.SetLength(0);i=j+1;offset=stream.Position-n+i;
    }
   }
   stamp=f.LastWriteTimeUtc;
  }
  if(added>16*1024*1024 && GC.GetTotalMemory(false)>5*1024*1024)
   GC.Collect(2,GCCollectionMode.Aggressive,true,true);
  var t=order.LastOrDefault();var timed=order.FindLast(x=>x.Delay!=null);
  string m=t?.Model;
  if(details&&t!=null){
   var models=new HashSet<string>(t.Models);
   var trace=System.IO.Path.Combine(Store.Home,"context-traces",Store.Id(Path)+".jsonl");
   if(File.Exists(trace)){
    foreach(var row in File.ReadLines(trace)){
     try{using var d=JsonDocument.Parse(row);var response=d.RootElement.Get("response");
      if(t.Ids.Contains(response.Str("id"))&&response.Str("model") is string name)models.Add(name);
     }catch(JsonException){}
    }
   }
   if(models.Count>0)m=string.Join(" / ",models);
  }
  return new(context,limit,sum,timed?.Used?.Output,timed?.Window,timed?.Delay,m,t?.State,t?.Used,
    t==null?0:t.Requests>0?t.Requests:t.Samples,t?.Duration,t?.Delay,t?.TTFT==null,t?.Window);
 }
}
static class Store {
 public static readonly string Home=Environment.GetEnvironmentVariable("CODEX_HOME")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
 public static string Id(string path)=>Path.GetFileNameWithoutExtension(path)[^36..];
 public static Dictionary<string,string> Index(){
  var names=new Dictionary<string,string>();var files=new Dictionary<string,string>();
  using var reader=new StreamReader(File.Open(Path.Combine(Home,"session_index.jsonl"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete));
  while(reader.ReadLine() is string line){
   try{using var d=JsonDocument.Parse(line);var r=d.RootElement;if(r.Str("id") is string id&&r.Str("thread_name") is string title)names[id]=title;}catch(JsonException){}
  }
  foreach(var folder in new[]{"archived_sessions","sessions"}){
   var dir=Path.Combine(Home,folder);if(!Directory.Exists(dir))continue;
   foreach(var file in Directory.EnumerateFiles(dir,"rollout-*.jsonl",SearchOption.AllDirectories))
    if(Path.GetFileNameWithoutExtension(file).Length>=36)files[Id(file)]=file;
  }
  var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
  foreach(var entry in files)if(names.TryGetValue(entry.Key,out var name)&&!result.TryAdd(name,entry.Value))result[name]=null;
  return result;
 }
 static readonly object gate=new();
 static Journal active;
 public static Stats Read(string file,bool details){
  lock(gate){if(active?.Path!=file)active=new Journal(file);return active.Read(details);}
 }
 public static void Clear(){lock(gate)active=null;}
}


