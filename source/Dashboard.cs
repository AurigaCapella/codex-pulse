using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

static class Dashboard {
 static readonly string prefix="/"+Convert.ToHexString(RandomNumberGenerator.GetBytes(24))+"/";
 static readonly SemaphoreSlim slots=new(8);
 static string host;

 // Called on the Win32 thread only. Never bind a public interface.
 public static void Open(){
  if(host==null){
   var server=new TcpListener(IPAddress.Loopback,0);
   server.Start(12);
   host="127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port;
   _=Listen(server);
  }
  Process.Start(new ProcessStartInfo("http://"+host+prefix){UseShellExecute=true});
 }
 static async Task Listen(TcpListener server){
  while(true){
   await slots.WaitAsync();
   try{var client=await server.AcceptTcpClientAsync();_=Handle(client);}
   catch(SocketException){slots.Release();await Task.Delay(1000);}
  }
 }
 static async Task Handle(TcpClient client){
  try{
   using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(15));
   var token=stop.Token;var stream=client.GetStream();
   var buf=new byte[8192];int n=0;string request;
   do{
    if(n==buf.Length)return;
    int got=await stream.ReadAsync(buf.AsMemory(n),token);
    if(got==0)return;
    n+=got;request=Encoding.ASCII.GetString(buf,0,n);
   }while(!request.Contains("\r\n\r\n"));
   var lines=request.Split("\r\n");
   var parts=lines[0].Split(' ');
   if(parts.Length!=3||parts[0]!="GET"||!parts[1].StartsWith(prefix,StringComparison.Ordinal))return;
   int hosts=0;
   foreach(var line in lines){
    if(line.StartsWith("Host:",StringComparison.OrdinalIgnoreCase)){
     if(line[5..].Trim()!=host)return;
     hosts++;
    }
    if(line.StartsWith("Sec-Fetch-Site:",StringComparison.OrdinalIgnoreCase)
       &&line[15..].Trim() is not ("none" or "same-origin"))return;
   }
   if(hosts!=1)return;
   string path=parts[1][prefix.Length..];
   if(path=="")path="index.html";
   byte[] body;string mime;
   if(path=="version"){
    body=HistoryDock.Version();mime="application/json";
   }else if(path is "stats" or "refresh"){
    if(path=="refresh")HistoryDock.Request();
    body=HistoryDock.Snapshot;mime="application/json";
   }else{
    body=DashboardAssets.Get(path);
    if(body==null)return;
    mime=path switch{"index.html"=>"text/html","style.css"=>"text/css","logo.svg"=>"image/svg+xml",_=>"text/javascript"};
   }
   var head=Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {mime}; charset=utf-8\r\nContent-Length: {body.Length}\r\n"+
    (body.Length>2&&body[0]==31&&body[1]==139?"Content-Encoding: gzip\r\n":"")+
    "Cache-Control: no-store\r\nConnection: close\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n"+
    "Cross-Origin-Resource-Policy: same-origin\r\nContent-Security-Policy: frame-ancestors 'none'\r\n\r\n");
   await stream.WriteAsync(head.AsMemory(),token);
   await stream.WriteAsync(body.AsMemory(),token);
  }catch(Exception e) when(e is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}
  finally{client.Dispose();slots.Release();}
 }
 // Explicit JSON fields keep Native AOT independent of reflection metadata.
 internal static byte[] Encode(List<(PulseHistory.Entry E,Usage U)> rows,Dictionary<string,int> d,DateTimeOffset now){
  using var stream=new MemoryStream();
  using(var gz=new System.IO.Compression.GZipStream(stream,System.IO.Compression.CompressionLevel.Fastest,true)){
  using var w=new Utf8JsonWriter(gz);
  w.WriteStartObject();w.WriteNumber("updated",now.ToUnixTimeMilliseconds());
  w.WriteStartObject("d");foreach(var kv in d)w.WriteNumber(kv.Key,kv.Value);w.WriteEndObject();
  w.WriteStartArray("charges");
  void Value(long? n){if(n.HasValue)w.WriteNumberValue(n.Value);else w.WriteNullValue();}
  int count=0;
  foreach(var (e,u) in rows){
   if(++count%512==0)w.Flush();
   w.WriteStartObject();w.WriteNumber("at",e.At.ToUnixTimeMilliseconds());w.WriteString("name",e.Model);
   w.WriteStartArray("u");
   Value(u.Input);Value(u.Cached);Value(u.Output);Value(u.Reason);Value(u.Total);Value(u.Write);
   w.WriteEndArray();w.WriteEndObject();
  }
  w.WriteEndArray();w.WriteEndObject();w.Flush();
  }
  return stream.ToArray();
 }
}
