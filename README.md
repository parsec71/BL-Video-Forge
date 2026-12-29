# BL Video Forge 1.1.0
[Русский](README.ru.md) • Windows x64, .NET Framework 4.8

Choose a frame in mpv or supply a cover image. Write a verified copy, trim a clip or normalize a problematic container. Files stay local. The English/Russian selector saves your choice next to the executable. Russian is the default. External tool diagnostics can use their own language.

![Frame selection on synthetic video](ui-en.png)

## First run
Extract the portable ZIP to a private writable directory. Run BLVideoForge.exe. Install or extract your own trusted x64 tools from [FFmpeg](https://ffmpeg.org/download.html) and [mpv](https://mpv.io/installation/). Keep each distribution's support files intact. Point the first-run dialog to ffmpeg.exe, ffprobe.exe and mpv.exe and click Save. Alternatively put the first two next to the app and the third in mpv\mpv.exe. Reconfigure with BLVideoForge.exe --tools. No automatic downloads. The lightweight app ZIP contains no media tools.

## Workflow and safeguards
- Drop a video, pause and select a frame. START creates a sibling _normalized file with the actual output extension. A numbered suffix avoids overwriting. MOV goes to MP4. The pipeline tries direct attachment, remux and optional H.264/AAC fallback. An Explorer thumbnail depends on Windows codecs and the thumbnail provider.
- Set both trim points for _slice.mp4. Fast cuts depend on keyframes. Accurate cuts re-encode. Preserve masters and inspect audio, subtitles, color and metadata before archiving. Some formats or streams may be unsupported.
- To request in-place processing for a single eligible file, hold Shift when clicking START and explicitly confirm. This can replace the original after validation. MOV, trims and folder jobs always produce copies. Source size and timestamp changes stop commit. These checks cannot detect every possible edit. Failure leaves the source in place. Keep your own backup.
- Dropping a folder selects recursive processing. START scans with ffprobe. Reparse points, temporary files and names ending in _normalized or _slice (including numbered results) are skipped. Use dedicated trusted folders. Allow enough free space for intermediate media beside each source.
- Settings are local in BLVideoForge.settings.ini and tools.txt. Do not share those files. Session logging requires a logs.enabled marker next to the app. Failed processing may create a local _BLVideoForge_ERRORS report with file paths.

## Setup and Explorer
Extract the setup ZIP. In regular x64 PowerShell run the first command below. The second adds an optional single-file command to your user's Explorer menu for MP4, MOV, MKV and M4V. It opens the selected file without starting processing. Windows 11 may list it under Show more options. No default association or thumbnail provider is changed. A conflicting verb stops the script.

~~~powershell
.\Setup.ps1 -Action Install -Language en
.\Setup.ps1 -Action Menu -Language en
~~~

Use -DryRun to check a step. The default is a new folder in %LOCALAPPDATA%\Programs. Supply the same -Destination with a new absolute path to each command if needed. Before moving or deleting the installation, close the app, run .\Setup.ps1 -Action RemoveMenu if enabled, then .\Setup.ps1 -Action Remove. Settings and user files remain. Portable users can run Menu.ps1 -Language en explicitly and Menu.ps1 -Remove from the same directory. No administrator privileges required.

## Build from source
Use Windows x64, .NET SDK 10 and the NuGet reference assemblies for net48 (1.0.3, build only). Run dotnet build -c Release then .\Package.ps1 -Out "$PWD\out" in a clean source folder. Run .\Test.ps1 with a new scratch folder and the three trusted executable paths. The GUI tests use a desktop session. Only test generated media. See THIRD_PARTY_NOTICES. MIT covers original application code and artwork. The older Black Lotus 1.0.2 freeware package retains its own terms.
