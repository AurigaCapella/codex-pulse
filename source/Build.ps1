param([string]$ToolsRoot="$PSScriptRoot/../aot",[switch]$LinkOnly)
$bin="$PSScriptRoot/obj"
New-Item -ItemType Directory -Force $bin | Out-Null
$a=(Resolve-Path $ToolsRoot).Path
$vc="Contents/VC/Tools/MSVC/14.44.35207"
$tools="$a/Microsoft.VC.14.44.17.14.Tools.HostX64.TargetX64.base/$vc/bin/Hostx64/x64"
$headers="$a/Microsoft.VC.14.44.17.14.CRT.Headers.base/$vc/include"
$libdir="$a/Microsoft.VC.14.44.17.14.CRT.x64.Desktop.base/$vc/lib/x64"
$sdk="$a/microsoft.windows.sdk.cpp/c/Include/10.0.26100.0"
$libs="$a/microsoft.windows.sdk.cpp.x64/c"
$rt="$a/native/runtimes/win-x64"
$n="$rt/native"
if(!$LinkOnly){
$ErrorActionPreference='Stop'
$dir=$PSScriptRoot
Add-Type -AssemblyName Microsoft.CodeAnalysis.CSharp
$lib="$env:ProgramFiles/dotnet/shared"
$paths=@('Microsoft.NETCore.App') | ForEach-Object { (Get-ChildItem "$lib/$_" -Directory -Filter '10.0.*' | Sort-Object {[version]$_.Name} -Descending | Select-Object -First 1).FullName }
$refs=[Collections.Generic.List[Microsoft.CodeAnalysis.MetadataReference]]::new()
$files=@{}
foreach($p in $paths){foreach($dll in Get-ChildItem $p -Filter '*.dll'){
 if($dll.Name -match '^(System\.|WindowsBase|Presentation(Core|Framework)|UIAutomation(Client|Types)|Microsoft.Win32)' -and $dll.Name -notmatch 'Native|\.ni\.'){
 $files[$dll.Name]=$dll.FullName
 }
}}
foreach($path in $files.Values){$refs.Add([Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($path))}
$trees=[Collections.Generic.List[Microsoft.CodeAnalysis.SyntaxTree]]::new()
foreach($file in Get-ChildItem $dir -Filter '*.cs'){$trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($file.FullName),$null,$file.Name))}
$assetCode=& "$dir/Assets.ps1"
$trees.Add([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($assetCode))
$options=[Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::WindowsApplication).WithAllowUnsafe($true).WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release)
$comp=[Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create("CodexTaffrail",$trees,$refs,$options)
$out=[IO.MemoryStream]::new()
$result=$comp.Emit($out)
if(!$result.Success){$result.Diagnostics | ForEach-Object {$_.ToString()};throw 'Build failed'}
[IO.File]::WriteAllBytes("$bin/CodexTaffrail.dll",$out.ToArray())

$ilc="$a/runtime.win-x64.microsoft.dotnet.ilcompiler/tools/ilc.exe"
$argsIL=@("$bin/CodexTaffrail.dll","-o:$bin/Dock.obj","--directpinvoke:DockNative","--directpinvokelist:$a/microsoft.dotnet.ilcompiler/build/WindowsAPIs.txt","--directpinvoke:System.Globalization.Native","--directpinvoke:System.IO.Compression.Native","--generateunmanagedentrypoints:System.Private.CoreLib,HIDDEN","--initassembly:System.Private.CoreLib","--initassembly:System.Private.TypeLoader","--initassembly:System.Private.Reflection.Execution","--parallelism:4","-O","--optimize-space","--feature:System.Globalization.Invariant=true","--runtimeopt:System.Globalization.Invariant=true","--feature:System.Diagnostics.Tracing.EventSource.IsSupported=false","--feature:System.Resources.UseSystemResourceKeys=true","--runtimeknob:System.GC.ConserveMemory=8")
foreach($dll in Get-ChildItem "$rt/lib/net10.0/*.dll","$n/System.Private*.dll"){$argsIL+="-r:$($dll.FullName)"}
$argsIL | Set-Content "$bin/ilc.rsp" -Encoding utf8NoBOM
& $ilc "@$bin/ilc.rsp"
if($LASTEXITCODE){throw "ILC $LASTEXITCODE"}
}
& "$tools/cl.exe" /nologo /c /utf-8 /MT /O1 /EHsc /std:c++17 /DUNICODE /D_UNICODE /I"$headers" /I"$sdk/um" /I"$sdk/shared" /I"$sdk/ucrt" /I"$sdk/winrt" "/Fo$bin/view.obj" "$PSScriptRoot/view.cpp"
if($LASTEXITCODE){throw "CL $LASTEXITCODE"}
& "$tools/link.exe" /nologo /map:"$bin/native.map" /stack:8388608 /subsystem:windows /entry:wmainCRTStartup /opt:ref /opt:icf /incremental:no "/libpath:$a/Microsoft.VC.14.44.17.14.CRT.x64.Store.base/$vc/lib/x64" /NODEFAULTLIB:libucrt.lib /DEFAULTLIB:ucrt.lib "/OUT:$PSScriptRoot/CodexTaffrail.exe" "/libpath:$libdir" "/libpath:$libs/um/x64" "/libpath:$libs/ucrt/x64" "/libpath:$n" "$bin/Dock.obj" "$bin/view.obj" "$n/bootstrapper.obj" Runtime.WorkstationGC.lib Runtime.VxsortDisabled.lib eventpipe-disabled.lib standalonegc-disabled.lib aotminipal.lib System.Globalization.Native.Aot.lib System.IO.Compression.Native.Aot.lib zlibstatic.lib brotlicommon.lib brotlienc.lib brotlidec.lib shell32.lib advapi32.lib bcrypt.lib crypt32.lib iphlpapi.lib kernel32.lib mswsock.lib ncrypt.lib normaliz.lib ntdll.lib ole32.lib oleaut32.lib secur32.lib user32.lib version.lib ws2_32.lib gdiplus.lib gdi32.lib uuid.lib uiautomationcore.lib
if($LASTEXITCODE){throw "LINK $LASTEXITCODE"}






