# Builds the two release files into out\release:
#   KaraokeX-Setup-<version>.exe and KaraokeX-<version>-win-x64.zip, plus SHA256SUMS.txt
# Usage: tools\release.ps1 -Build 20261223.1 [-Out D:\folder]
param([Parameter(Mandatory)][ValidatePattern('^[0-9A-Za-z][0-9A-Za-z._+-]{0,39}$')][string]$Build, [string]$Out)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not $Out) { $Out = Join-Path $root 'out' }
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$version = ([string]$props.Project.PropertyGroup.Version).Trim()
# without the site's public key no licence could be checked
if ((Get-Content (Join-Path $root 'src\KaraokeX.App\Rights.cs') -Raw) -notmatch 'BEGIN PUBLIC KEY') { throw 'Rights.cs has no public key' }
$app = Join-Path $Out "KaraokeX-$version"
$release = Join-Path $Out 'release'
foreach ($d in $app, $release) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
New-Item -ItemType Directory -Force $release | Out-Null

dotnet publish (Join-Path $root 'src\KaraokeX.App\KaraokeX.App.csproj') -c Release -r win-x64 --self-contained true -p:BuildStamp=$Build -p:DebugType=none -o $app --nologo -v q
if ($LASTEXITCODE) { throw 'publish failed' }
# our own SoundFont is not in git (see KaraokeX.App.csproj); it may only go out with its credits
foreach ($f in 'KaraokeX.exe', 'web\index.html', 'sounds\XMAN-Karaoke-GM.sf2', 'sounds\XMAN-Karaoke-GM-ATTRIBUTION.txt', 'sounds\GeneralUser-GS.sf2', 'sounds\fx\applause.wav', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt') { if (-not (Test-Path (Join-Path $app $f))) { throw "missing $f" } }
# the one that was approved on 2026-12-24; a changed font needs a new approval and a new checksum here
if ((Get-FileHash (Join-Path $app 'sounds\XMAN-Karaoke-GM.sf2') -Algorithm SHA256).Hash -ne 'aefa8cc63fbd2a8ac1e8e99600bdc07be5d4d6f7ae4ccc01dfe1c509e4472595') { throw 'this is not the approved XMAN Karaoke SoundFont' }
# only the program is published, never songs
$bad = Get-ChildItem $app -Recurse -File | Where-Object { $_.Extension -in '.emk', '.mid', '.kar', '.lyr', '.cur', '.dbf' -or ($_.Extension -eq '.sf2' -and $_.Name -notin 'XMAN-Karaoke-GM.sf2', 'GeneralUser-GS.sf2') }
if ($bad) { throw "these files must not be published: $($bad.Name -join ', ')" }

# Windows PowerShell would write folder names with backslashes, which other unzip programs dislike
[AppContext]::SetSwitch('Switch.System.IO.Compression.ZipFile.UseBackslash', $false)
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $release "KaraokeX-$version-win-x64.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is needed: https://jrsoftware.org/isdl.php' }
& $iscc /Qp "/DAppVersion=$version" "/DBuildStamp=$Build" "/DSource=$app" "/DOutput=$release" (Join-Path $root 'installer\KaraokeX.iss')
if ($LASTEXITCODE) { throw 'installer failed' }

$sums = Get-ChildItem $release -File | ForEach-Object { '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name }
[IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS.txt'), ($sums -join "`n") + "`n")
Get-ChildItem $release -File | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
