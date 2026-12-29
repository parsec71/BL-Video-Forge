param([Parameter(Mandatory)][string]$Scratch,[Parameter(Mandatory)][string]$FFmpeg,[Parameter(Mandatory)][string]$FFprobe,[Parameter(Mandatory)][string]$Mpv,[string]$Bin="$PSScriptRoot\bin\Release\net48")
$ErrorActionPreference='Stop'
if(Test-Path -LiteralPath $Scratch){throw 'Use a new folder'}
$d=[IO.Directory]::CreateDirectory($Scratch).FullName
$env:TEMP=$env:TMP=$d
Copy-Item "$Bin\BLVideoForge.exe","$Bin\BLVideoForge.exe.config" $d
Set-Location $d
$FFmpeg,$FFprobe,$Mpv|Set-Content tools.txt -Encoding UTF8
$csc="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
foreach($name in 'Qa','BatchTest'){
 Copy-Item "$PSScriptRoot\$name.cs.in" "$name.cs"
 & $csc /nologo "$name.cs"
 if($LASTEXITCODE){throw $name}}
New-Item -ItemType Directory BatchDemo\Sub|Out-Null
& $FFmpeg -v error -n -f lavfi -i 'testsrc2=size=480x270:rate=24' -f lavfi -i 'sine=frequency=400:sample_rate=44100' -t 5 -c:v libx264 -c:a aac -pix_fmt yuv420p 'Образец 01.mp4'
if($LASTEXITCODE){throw 'Fixture'}
Copy-Item 'Образец 01.mp4' BatchDemo\Sub
foreach($ext in 'mp4','mov','mkv'){
 $f="Образец 01.$ext"
 if($ext -ne 'mp4'){$f="Demo $ext.$ext";& $FFmpeg -v error -n -i 'Образец 01.mp4' -c copy $f}
 $hash=(Get-FileHash $f).Hash
 if($ext -eq 'mp4'){'Language=ru'|Set-Content BLVideoForge.settings.ini}else{'Language=en'|Set-Content BLVideoForge.settings.ini}
 .\Qa.exe $f $ext
 if($LASTEXITCODE){throw $ext}
 if($ext -eq 'mov'){.\Qa.exe $f trim exact;if($LASTEXITCODE){throw 'trim'}}
 if((Get-FileHash $f).Hash -ne $hash){throw 'Source modified'}
}
.\BatchTest.exe
if($LASTEXITCODE){throw 'Batch'}
foreach($file in Get-ChildItem -File -Filter '*_*.*'|Where-Object Extension -in '.mp4','.mkv'){
 $data=& $FFprobe -v error -show_streams -show_format -of json $file.FullName |ConvertFrom-Json
 if(!$data.streams.Where({$_.disposition.attached_pic -eq 1}) -or !$data.streams.Where({$_.codec_type -eq 'audio'})){throw $file.Name}
 if($file.Name -match '_slice' -and [double]$data.format.duration -ge 5){throw 'Trim duration'}
}
'PASS'
