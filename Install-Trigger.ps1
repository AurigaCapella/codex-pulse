param([string]$Program=(Join-Path $PSScriptRoot "CodexTaffrail.exe"))
$ErrorActionPreference="Stop"
$Program=(Resolve-Path -LiteralPath $Program).Path
$sid=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value
$service=New-Object -ComObject Schedule.Service
$service.Connect()
$task=$service.NewTask(0)
$task.RegistrationInfo.Description='Launch or wake Codex Taffrail when Windows starts the Codex desktop app.'
$task.Principal.UserId=$sid
$task.Principal.LogonType=3
$task.Principal.RunLevel=0
$task.Settings.MultipleInstances=0
$task.Settings.ExecutionTimeLimit='PT0S'
$task.Settings.DisallowStartIfOnBatteries=$false
$task.Settings.StopIfGoingOnBatteries=$false
$task.Settings.AllowDemandStart=$true
$trigger=$task.Triggers.Create(0)
$trigger.Subscription=@"
<QueryList><Query Id="0" Path="Microsoft-Windows-AppModel-Runtime/Admin"><Select Path="Microsoft-Windows-AppModel-Runtime/Admin">*[System[EventID=201] and EventData[Data[@Name='ApplicationName']='OpenAI.Codex_2p2nqsd0c76g0!App']]</Select></Query></QueryList>
"@
$action=$task.Actions.Create(0)
$action.Path=$Program
$action.WorkingDirectory=Split-Path $Program
$folder=$service.GetFolder('\')
$name="Codex Taffrail - Launch $sid"
$registered=$folder.RegisterTaskDefinition($name,$task,2,$sid,$null,3)
$registered.State
