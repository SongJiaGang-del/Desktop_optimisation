# Builds dist/Droplet-Setup-<version>.exe: the program with .NET included, in one file that installs it.
# Needs the .NET 9 SDK. The installer itself is built with the C# compiler that comes with Windows.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$work = Join-Path $PSScriptRoot 'obj'          # ignored by git
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$version = ([xml](Get-Content "$root\app\Droplet.csproj" -Raw -Encoding UTF8)).Project.PropertyGroup.Version
if ($version -isnot [string]) { $version = @($version | Where-Object { $_ })[0] }

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$files = New-Item -ItemType Directory "$work\files"

# Not a single file here: Windows then shares the libraries between our processes, and nothing has to be unpacked at the start.
dotnet publish "$root\app\Droplet.csproj" -c Release -o $files --self-contained true -p:PublishSingleFile=false --nologo -v q
if ($LASTEXITCODE) { throw 'The program could not be built.' }
Copy-Item "$root\dist\*.md", "$root\dist\*.cmd" $files

Set-Content "$work\Version.cs" -Encoding UTF8 @"
using System.Reflection;
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
[assembly: AssemblyTitle("Droplet Setup")]
[assembly: AssemblyProduct("Droplet")]
"@

function Build-Setup($out, $extra) {
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$out" "/win32icon:$root\app\Droplet.ico" "/win32manifest:$PSScriptRoot\setup.manifest" `
        /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll @extra "$PSScriptRoot\Setup.cs" "$work\Version.cs"
    if ($LASTEXITCODE) { throw "$out could not be built." }
}
Build-Setup "$files\Uninstall.exe" @()

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, "$work\payload.zip", 'Optimal', $false)
$out = "$root\dist\Droplet-Setup-$version.exe"
Build-Setup $out @("/resource:$work\payload.zip,payload")
Get-Item $out | Select-Object FullName, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
