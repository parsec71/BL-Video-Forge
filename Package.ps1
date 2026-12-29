param([Parameter(Mandatory)][string]$Out,[string]$Bin="$PSScriptRoot\bin\Release\net48")
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
if(Test-Path -LiteralPath $Out){throw 'Select a fresh output directory'}
$dest=[IO.Directory]::CreateDirectory($Out).FullName
$setup="$dest\Setup"
$app=[IO.Directory]::CreateDirectory("$setup\App").FullName
foreach($name in 'BLVideoForge.exe','BLVideoForge.exe.config'){Copy-Item -LiteralPath "$Bin\$name" $app}
foreach($name in 'README.md','README.ru.md','LICENSE','THIRD_PARTY_NOTICES','Menu.ps1','ui-ru.png','ui-en.png'){Copy-Item -LiteralPath "$PSScriptRoot\$name" $app}
$hashes=[ordered]@{}
Get-ChildItem $app -File|ForEach-Object {$hashes[$_.Name]=(Get-FileHash -LiteralPath $_.FullName).Hash}
$code=(Get-Content Setup.ps1.in -Raw).Replace('@MANIFEST@',($hashes|ConvertTo-Json -Compress))
[IO.File]::WriteAllText("$setup\Setup.ps1",$code,[Text.Encoding]::UTF8)
Copy-Item README.md,README.ru.md,ui-en.png,ui-ru.png $setup
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app,"$dest\BL-Video-Forge-1.1.0-win-x64-portable.zip")
[IO.Compression.ZipFile]::CreateFromDirectory($setup,"$dest\BL-Video-Forge-1.1.0-win-x64-setup.zip")
Get-ChildItem $dest -Filter '*.zip'|ForEach-Object {(Get-FileHash -LiteralPath $_.FullName).Hash+'  '+$_.Name}|Set-Content "$dest\SHA256SUMS" -Encoding ASCII
