$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$cache = Join-Path $root 'native\webview2'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$manifest = Join-Path $root 'native\app.manifest'
$feed = 'https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2'
$core = 'Microsoft.Web.WebView2.Core.dll'
$winForms = 'Microsoft.Web.WebView2.WinForms.dll'
$loader = 'WebView2Loader.dll'
$dependencies = @($core, $winForms, $loader)

function Test-WebView2Files([string] $directory) {
    foreach ($file in $dependencies) {
        if (!(Test-Path -LiteralPath (Join-Path $directory $file) -PathType Leaf)) { return $false }
    }

    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $directory $loader)))
    try {
        if ($reader.BaseStream.Length -lt 64 -or $reader.ReadUInt16() -ne 0x5a4d) { return $false }
        $reader.BaseStream.Position = 60
        $header = $reader.ReadInt32()
        if ($header -lt 64 -or $header -gt ($reader.BaseStream.Length - 6)) { return $false }
        $reader.BaseStream.Position = $header
        return ($reader.ReadUInt32() -eq 0x4550 -and $reader.ReadUInt16() -eq 0x8664)
    } finally {
        $reader.Dispose()
    }
}

function Receive-NuGetFile([string] $uri, [string] $destination) {
    try {
        Invoke-WebRequest -Uri $uri -OutFile $destination -UseBasicParsing -TimeoutSec 60
    } catch {
        $node = Get-Command node.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if (!$node) { throw }
        # Node 24 can use an environment proxy when Windows PowerShell's TLS stack cannot.
        $download = @'
const fs = require('node:fs');
fetch(process.argv[1], { signal: AbortSignal.timeout(90000) }).then(async response => {
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    fs.writeFileSync(process.argv[2], Buffer.from(await response.arrayBuffer()));
}).catch(error => { console.error(error); process.exitCode = 1; });
'@
        & $node.Source --use-env-proxy -e $download $uri $destination
        if ($LASTEXITCODE -ne 0) { throw }
    }
}

if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw "Compiler not found: $compiler" }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

if (!(Test-WebView2Files $dist)) {
    if (Test-WebView2Files $cache) {
        foreach ($file in $dependencies) {
            Copy-Item -LiteralPath (Join-Path $cache $file) -Destination $dist -Force
        }
    } else {
        $temp = Join-Path ([IO.Path]::GetTempPath()) ('keypulse-webview2-' + [Guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Path $temp | Out-Null
        $originalTls = [Net.ServicePointManager]::SecurityProtocol
        try {
            [Net.ServicePointManager]::SecurityProtocol = $originalTls -bor [Net.SecurityProtocolType]::Tls12
            $index = Join-Path $temp 'index.json'
            Receive-NuGetFile "$feed/index.json" $index
            $version = (Get-Content -LiteralPath $index -Raw | ConvertFrom-Json).versions |
                Where-Object { $_ -match '^\d+\.\d+\.\d+(\.\d+)?$' } |
                Sort-Object { [Version] $_ } -Descending | Select-Object -First 1
            if (!$version) { throw 'No stable WebView2 SDK version found on NuGet.' }

            Write-Host "Downloading Microsoft.Web.WebView2 $version (x64)"
            $package = Join-Path $temp 'webview2.nupkg'
            Receive-NuGetFile "$feed/$version/microsoft.web.webview2.$version.nupkg" $package
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $zip = [IO.Compression.ZipFile]::OpenRead($package)
            try {
                $target = @('net462', 'net45') | Where-Object {
                    $null -ne $zip.GetEntry("lib/$_/$core") -and $null -ne $zip.GetEntry("lib/$_/$winForms")
                } | Select-Object -First 1
                if (!$target) { throw 'The WebView2 SDK has no supported .NET Framework assembly pair.' }

                $entries = @("lib/$target/$core", "lib/$target/$winForms", "runtimes/win-x64/native/$loader")
                for ($i = 0; $i -lt $dependencies.Count; $i++) {
                    $entry = $zip.GetEntry($entries[$i])
                    if ($null -eq $entry) { throw "Missing WebView2 SDK entry: $($entries[$i])" }
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $temp $dependencies[$i]))
                }
            } finally {
                $zip.Dispose()
            }
            if (!(Test-WebView2Files $temp)) { throw 'The WebView2 loader is not x64.' }
            foreach ($file in $dependencies) {
                Copy-Item -LiteralPath (Join-Path $temp $file) -Destination $dist -Force
            }
        } finally {
            [Net.ServicePointManager]::SecurityProtocol = $originalTls
            # Only this script's temporary files are removed.
            foreach ($file in @('index.json', 'webview2.nupkg') + $dependencies) {
                $temporaryFile = Join-Path $temp $file
                if (Test-Path -LiteralPath $temporaryFile) { Remove-Item -LiteralPath $temporaryFile -Force }
            }
            [IO.Directory]::Delete($temp)
        }
    }
}

$executable = Join-Path $dist 'KeyPulse.exe'
$arguments = @(
    '/target:winexe', '/platform:x64', '/optimize+', '/nologo', '/codepage:65001',
    "/out:$executable", "/win32manifest:$manifest",
    '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll',
    "/reference:$(Join-Path $wpf 'PresentationFramework.dll')",
    "/reference:$(Join-Path $wpf 'PresentationCore.dll')",
    "/reference:$(Join-Path $wpf 'WindowsBase.dll')", '/reference:System.Xaml.dll',
    '/reference:System.Web.Extensions.dll', "/reference:$(Join-Path $dist $core)",
    "/reference:$(Join-Path $dist $winForms)", (Join-Path $root 'native\KeyPulse.cs')
)
& $compiler @arguments
if ($LASTEXITCODE -ne 0) { throw "C# compilation failed (exit code $LASTEXITCODE)." }

$source = Join-Path $root 'src'
$distSource = Join-Path $dist 'src'
New-Item -ItemType Directory -Path $distSource -Force | Out-Null
foreach ($item in @('settings', 'bridge.js')) {
    Copy-Item -LiteralPath (Join-Path $source $item) -Destination $distSource -Recurse -Force
}

$size = (Get-ChildItem -LiteralPath $dist -Recurse -File | Measure-Object Length -Sum).Sum
Write-Host ('Built {0} ({1:N0} bytes)' -f $executable, (Get-Item -LiteralPath $executable).Length)
Write-Host ('dist total: {0:N2} MB ({1:N0} bytes)' -f ($size / 1MB), $size)
