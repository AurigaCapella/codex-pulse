# Run in a fresh pwsh. All fixtures are synthetic.
$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path $PSScriptRoot -Parent) 'source'
$tmp=[IO.Directory]::CreateTempSubdirectory('taffrail-check-')
try {
 $asset=Join-Path $tmp.FullName 'DashboardAssets.cs'
 [IO.File]::WriteAllText($asset,(& "$source/Assets.ps1"))
 $test=Join-Path $tmp.FullName 'Tests.cs'
 @'
using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.IO.Compression;
using System.Collections.Generic;
public class TaffrailRegression{
 public static void Run(string home){
  var dir=Directory.CreateDirectory(Path.Combine(home,"sessions"));
  var file=Path.Combine(dir.FullName,"rollout-test.jsonl");
  var cache=new Dictionary<string,PulseHistory.Part>();
  var idx=new PulseHistory.TotalsIndex();
  var now=DateTimeOffset.UtcNow.AddMinutes(-1);
  string Event(int n)=>"{\"timestamp\":\""+now.AddSeconds(n).ToString("O")+"\",\"type\":\"token_usage_record\",\"payload\":{\"response_id\":\"r"+n+"\",\"usage\":{\"input_tokens\":8,\"output_tokens\":2,\"total_tokens\":10}}}";
  void Check(int count,int partial=0){
   PulseHistory.Scan(home,cache,out var d,idx);
   var a=PulseHistory.Scan(home,cache,out var f);
   var b=PulseHistory.Scan(home,null,out var g);
   if(a.Count!=count||!a.SequenceEqual(b)||idx.Day!=10*count||idx.Week!=10*count||d["partial"]!=partial||f.Any(kv=>kv.Value!=g[kv.Key]))throw new Exception("Incremental/full mismatch");
   if(a.Any(x=>x.E.Model!="test-model"))throw new Exception("Lost model");
   using var gzip=new GZipStream(new MemoryStream(Dashboard.Encode(a,f,now)),CompressionMode.Decompress);
   using var json=JsonDocument.Parse(gzip);
   if(json.RootElement.GetProperty("charges").GetArrayLength()!=count)throw new Exception("JSON mismatch");
  }
  try{
   var head="{\"type\":\"session_meta\",\"payload\":{\"id\":\"demo\"}}\n{\"type\":\"turn_context\",\"payload\":{\"model\":\"test-model\",\"turn_id\":\"x\"}}\n";
   File.WriteAllText(file,head+Event(0)+"\n");
   Check(1);
   var old=cache[file];Check(1);
   if(!ReferenceEquals(old,cache[file]))throw new Exception("Unchanged file reread");
   File.AppendAllText(file,Event(1)[..45]);Check(1,1);
   File.AppendAllText(file,Event(1)[45..]+"\n"+Event(2)+"\n");Check(3);
   var archived=Path.Combine(Directory.CreateDirectory(Path.Combine(home,"archived_sessions")).FullName,"rollout-other.jsonl");
   File.Copy(file,archived);Check(3);
   File.Delete(archived);Check(3);
   File.WriteAllText(file,head+Event(4)+"\n");Check(1);
   File.WriteAllText(file,head+Event(5)+"\n"+Event(6)+"\n");Check(2);
   File.AppendAllText(file,"{\"type\":\"response_item\",\"payload\":{\"data\":\""+new string('x',3000000)+"\"}}\n"+Event(7)+"\n");Check(3);
   File.Delete(file);Check(0);
  }finally{idx.Clear();}
 }
}
'@ | Set-Content $test
 Add-Type -Path (@((Get-ChildItem $source -Filter '*.cs').FullName)+$asset+$test) -CompilerOptions '/unsafe'
 [TaffrailRegression]::Run($tmp.FullName)
 'Incremental scan, cache reuse, deduplication, truncation, partial lines and dashboard JSON passed.'
} finally { $tmp.Delete($true) }
