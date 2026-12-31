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
 static readonly PulseHistory.TotalsIndex totals=new();
 static long lastDashboard,version;
 public static byte[] Version(){
  _=Snapshot;
  return System.Text.Encoding.ASCII.GetBytes(Interlocked.Read(ref version).ToString(System.Globalization.CultureInfo.InvariantCulture));
 }
 public static byte[] Snapshot{
  get{
   long now=Environment.TickCount64;
   long last=Interlocked.Exchange(ref lastDashboard,now);
   if(last==0||now-last>15000)Request();
   return snapshot;
  }
 }
 public static void Request()=>wake.Set();
 public static void Start(){
  new Thread(()=>{while(true){Refresh();if(GC.GetTotalMemory(false)>7*1024*1024)GC.Collect(2,GCCollectionMode.Aggressive,true,true);wake.WaitOne(30000);}}){IsBackground=true,Name="Taffrail history"}.Start();
 }
 public static void Fill(string[] text){
  lock(gate){
   text[19]=day;text[20]=week;text[21]=status;
  }
 }
 static void Refresh(){
  string a="—",b="—",note="本地日志读取失败";
  try{
   PulseHistory.Scan(Store.Home,cache,out var d,totals);
   long rolling=totals.Day,seven=totals.Week;
   var now=DateTimeOffset.UtcNow;
   bool gaps=d["errors"]+d["partial"]+d["baselines"]+d["resets"]>0;
   note=$"本地日志 · 非订阅额度 · {now.LocalDateTime:HH:mm}"+(gaps?" · 可能不全":"");
   if(d["files"]>0){a=rolling.ToString("N0");b=seven.ToString("N0");}
   else note="未读到本地会话日志";
   long last=Interlocked.Read(ref lastDashboard);
   if(last!=0&&Environment.TickCount64-last<15000){
    var rows=PulseHistory.Scan(Store.Home,cache,out var full);
    var finished=DateTimeOffset.UtcNow;
    snapshot=Dashboard.Encode(rows,full,finished);
    Interlocked.Exchange(ref version,finished.ToUnixTimeMilliseconds());
   }else{snapshot="{\"waiting\":true}"u8.ToArray();Interlocked.Exchange(ref version,0);}
  }catch(Exception){cache.Clear();totals.Clear();Interlocked.Exchange(ref version,-1);snapshot="{\"failed\":true}"u8.ToArray();}
  lock(gate){
   day=a;week=b;status=note;

  }
 }
}
