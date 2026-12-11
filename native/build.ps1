$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw ".NET Framework C# compiler not found at $compiler"
}

$source = Join-Path $PSScriptRoot 'KeyHook.cs'
$output = Join-Path $PSScriptRoot 'KeyHook.exe'

& $compiler /target:exe /optimize+ /nologo /warn:4 /warnaserror+ /codepage:65001 `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "/out:$output" $source
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
if (-not (Test-Path -LiteralPath $output -PathType Leaf)) {
    throw "The compiler did not produce $output"
}

Write-Host "Built $output"
