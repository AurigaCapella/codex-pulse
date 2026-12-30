$assetCode='static class DashboardAssets { public static byte[] Get(string name)=>name switch {'
foreach($file in Get-ChildItem "$PSScriptRoot/dashboard" -File){
 $encoded=[Convert]::ToBase64String([IO.File]::ReadAllBytes($file.FullName))
 $assetCode+='"'+$file.Name+'"=>System.Convert.FromBase64String("'+$encoded+'"),'
}
$assetCode+='_=>null};}'
$assetCode
