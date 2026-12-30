using System;
using System.Collections.Generic;
using System.Threading;

// One background reader owns the normalized file cache.
static class HistoryDock {
 static readonly object gate=new();
 static readonly Dictionary<string,PulseHistory.Part> cache=new();
 static string day="—",week="—",status="正在统计本地日志…";
 static readonly AutoResetEvent wake=new(false);
 static volatile byte[] snapshot="{\"waiting\":true}"u8.ToArray();
 public static byte[] Snapshot=>snapshot;
 public static void Request()=>wake.Set();
 public static void Start(){
  new Thread(()=>{while(true){Refresh();wake.WaitOne(30000);}}){IsBackground=true,Name="Taffrail history"}.Start();
 }
 public static void Fill(string[] text){
  lock(gate){
   text[19]=day;text[20]=week;text[21]=status;
  }
 }
 static void Refresh(){
  string a="—",b="—",note="本地日志读取失败";
  try{
   var rows=PulseHistory.Scan(Store.Home,cache,out var d);
   var now=DateTimeOffset.UtcNow;var lower=now.AddHours(-24);
   var start=now.LocalDateTime.Date.AddDays(-6);
   long rolling=0,seven=0;
   checked {
    foreach(var (e,u) in rows){
     if(e.At>=now)continue;
     if(e.At>=lower)rolling+=u.Total.Value;
     if(e.At.LocalDateTime.Date>=start)seven+=u.Total.Value;
    }
   }
   bool gaps=d["errors"]+d["partial"]+d["baselines"]+d["resets"]>0;
   note=$"本地日志 · 非订阅额度 · {now.LocalDateTime:HH:mm}"+(gaps?" · 可能不全":"");
   if(d["files"]>0){a=rolling.ToString("N0");b=seven.ToString("N0");}
   else note="未读到本地会话日志";
   snapshot=Dashboard.Encode(rows,d,now);
  }catch(Exception){cache.Clear();snapshot="{\"failed\":true}"u8.ToArray();}
  lock(gate){
   day=a;week=b;status=note;

  }
 }
}
