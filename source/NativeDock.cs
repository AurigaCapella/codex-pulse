using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.IO;

static unsafe class NativeDock {
 [DllImport("DockNative",EntryPoint="RunPanel")]
 static extern int RunPanel(delegate* unmanaged<char*,int,char*,int,int> lookup,int showDashboard);
 static Dictionary<string,string> titles;
 static long refresh,retry;
 static string ShortTokens(long? value){
  if(value is not long n)return "—";
  string[] units={"","K","M","B","T","P","E"};
  double v=n;int i=0;
  while(v>=999.95&&i<units.Length-1){v/=1000;i++;}
  return v.ToString("0.#")+units[i]+" tok";
 }
 static string Number(long? n)=>n?.ToString("N0")??"—";
 static string Seconds(long? ms)=>ms.HasValue?$"{ms/1000.0:0.0}s":"—";
 static double? Rate(long? a,long? b)=>b>0?100.0*a/b:null;
 static double? Speed(long? a,long? b)=>b>0?1000.0*a/b:null;
 // The single native reader calls this only for a selected or preloaded title.
 [UnmanagedCallersOnly]
 static int Lookup(char* name,int mode,char* buffer,int capacity){
  try{
   if(mode==-2){HistoryDock.Start();return 1;}
   if(mode==-3){Dashboard.Open();return 1;}
   if(mode<0){Store.Clear();titles=null;return 0;}
   string title=new(name);
   var now=Environment.TickCount64;
   if(titles==null||now>=refresh||(now>=retry&&!titles.ContainsKey(title))){
    titles=Store.Index();refresh=now+30000;retry=now+1500;
   }
   if(!titles.TryGetValue(title,out string file)||file==null)return 0;
   var s=Store.Read(file,mode>0);
   var c=Rate(s.Context,s.Limit);var hit=Rate(s.Sum?.Cached,s.Sum?.Input);var v=Speed(s.Output,s.Window);
   string[] text=new string[22];
   text[0]=c.HasValue?$"{c:0}%":"—";text[1]=hit.HasValue?$"{hit:0}%":"—";
   text[2]=v.HasValue?$"{v:0.#} TPS":"—";text[3]=Seconds(s.Delay);
   text[4]=c>=80?"1":"0";
   long? all=s.Sum?.Total??(s.Sum?.Input+s.Sum?.Output);
   text[17]=ShortTokens(all);
   if(mode>0){
    text[18]=Number(all);
    HistoryDock.Fill(text);
    var u=s.Used;var rate=Rate(u?.Cached,u?.Input);
    text[5]=s.Model??"最近一轮";
    text[6]=s.State switch{"running"=>"生成中","complete"=>"已完成","interrupted"=>"已中断",_=>"暂无记录"};
    text[7]=Number(u?.Total);text[8]=Speed(u?.Output,s.Span)?.ToString("0.0")??"—";
    text[9]=rate.HasValue?$"{rate:0.0}%":"—";
    text[10]=Number(u?.Input)+" / "+Number(u?.Output);
    text[11]=Number(u?.Reason);
    text[12]=Number(u?.Cached)+" / "+Number(u?.Input-u?.Cached);
    text[13]=(s.Estimate&&s.First!=null?"≈":"")+Seconds(s.First)+" / "+Seconds(s.Duration);
    text[14]=s.Requests.ToString();
    text[15]=Number(s.Context)+" / "+Number(s.Limit);
    text[16]=((int)Math.Clamp((rate??0)*10,0,1000)).ToString();
   }
   for(int i=0;i<text.Length;i++){
    var src=(text[i]??"").AsSpan();
    int len=Math.Min(capacity-1,src.Length);
    src[..len].CopyTo(new Span<char>(buffer+i*capacity,len));buffer[i*capacity+len]='\0';
   }
   return 1;
  }catch{return -1;}
 }
 static int Main(string[] args){
  if(args.Length==2 && args[0]=="--check" && Guid.TryParse(args[1],out var id)){
   foreach(var row in Store.Index())if(row.Value!=null&&Store.Id(row.Value)==id.ToString()){
    var s=Store.Read(row.Value,true);
    Console.WriteLine($"{s.Context} {s.Limit} {s.Sum?.Input} {s.Sum?.Cached} {s.Output} {s.Window} {s.Delay} {s.Used?.Input} {s.Used?.Output} {s.Requests} {s.Sum?.Total} {ShortTokens(s.Sum?.Total)}");
    return 0;
   }
   return 1;
  }
  return RunPanel(&Lookup,Array.IndexOf(args,"--dashboard")>=0?1:0);
 }
}


