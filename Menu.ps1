param([ValidateSet('ru','en')]$Language='ru',[switch]$Remove,[switch]$DryRun)
$ErrorActionPreference='Stop'
$launcher=Join-Path $PSScriptRoot 'BLVideoForge.exe'
if(!(Test-Path -LiteralPath $launcher)){throw $launcher}
$cu=[Microsoft.Win32.Registry]::CurrentUser
$cmd='"'+$launcher+'" "%1"'
$icon='"'+$launcher+'",0'
$text=@('Открыть в BL Video Forge','Open in BL Video Forge')
$keys=foreach($ext in 'mp4','mov','mkv','m4v'){"Software\Classes\SystemFileAssociations\.$ext\shell\BLVideoForge"}
foreach($key in $keys){
 if([Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($key)){throw $key}
 $k=$cu.OpenSubKey($key)
 if(!$k){continue}
 $c=$k.OpenSubKey('command')
 try{if(!$c -or $c.ValueCount -ne 1 -or $c.SubKeyCount -or $c.GetValue('') -ne $cmd -or $k.ValueCount -ne 3 -or $k.SubKeyCount -ne 1 -or $k.GetValue('Icon') -ne $icon -or $k.GetValue('MultiSelectModel') -ne 'Single' -or $text -notcontains $k.GetValue('MUIVerb')){throw $key}}finally{if($c){$c.Close()};$k.Close()}
}
$keys
if($DryRun){return}
foreach($key in $keys){
 if($Remove){if($cu.OpenSubKey($key)){$cu.DeleteSubKey("$key\command");$cu.DeleteSubKey($key)};continue}
 $k=$cu.CreateSubKey($key)
 try{$k.SetValue('MUIVerb',$text[[int]($Language -eq 'en')]);$k.SetValue('Icon',$icon);$k.SetValue('MultiSelectModel','Single');$c=$k.CreateSubKey('command');$c.SetValue('',$cmd);$c.Close()}finally{$k.Close()}
}
