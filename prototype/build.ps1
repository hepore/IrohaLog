# Build a single-file exe with the in-box .NET Framework compiler.
# No .NET SDK, Rust, or Node required.
$ErrorActionPreference = 'Stop'

$proto = $PSScriptRoot
$root  = Split-Path -Parent $proto
$fw    = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpf   = Join-Path $fw 'WPF'
$csc   = Join-Path $fw 'csc.exe'

if (-not (Test-Path $csc)) { throw "csc.exe not found: $csc" }

$refs = @(
    (Join-Path $wpf 'PresentationFramework.dll'),
    (Join-Path $wpf 'PresentationCore.dll'),
    (Join-Path $wpf 'WindowsBase.dll'),
    (Join-Path $fw  'System.Xaml.dll'),
    (Join-Path $fw  'System.dll'),
    (Join-Path $fw  'System.Core.dll'),
    (Join-Path $fw  'System.Drawing.dll'),
    (Join-Path $fw  'System.Windows.Forms.dll')
)
foreach ($r in $refs) { if (-not (Test-Path $r)) { throw "missing assembly: $r" } }
$refArgs = $refs | ForEach-Object { "/r:$_" }

$sources = Get-ChildItem (Join-Path $proto 'src') -Filter *.cs | ForEach-Object { $_.FullName }
if ($sources.Count -eq 0) { throw 'no .cs files under src' }

$outDir = Join-Path $root 'dist'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }
$exe = Join-Path $outDir 'IrohaLog.exe'
if (Test-Path $exe) { Remove-Item -LiteralPath $exe -Force }

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    "/out:$exe",
    "/win32manifest:$(Join-Path $proto 'app.manifest')",
    "/resource:$(Join-Path $root 'assets\concept\iroha-tea-v1.png'),iroha-tea-v1.png"
)

# Optional second pose: drop iroha-book-v1.png into assets/concept and it gets embedded.
$book = Join-Path $root 'assets\concept\iroha-book-v1.png'
if (Test-Path $book) {
    $cscArgs += "/resource:$book,iroha-book-v1.png"
    Write-Host 'embedding companion pose: iroha-book-v1.png'
}

$cscArgs += $refArgs
$cscArgs += $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "compile failed (exit $LASTEXITCODE)" }

$f = Get-Item $exe
'OK -> {0}  ({1:N0} KB)' -f $f.FullName, ($f.Length / 1KB)
