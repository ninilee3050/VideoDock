param([string]$ReleaseExe)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'build'
New-Item -ItemType Directory -Force -Path $out | Out-Null
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$payload = Join-Path $out 'payload.zip'
$originalHash = '107BA6A067BB6BF9B47FA4A727371A85E458A6D4D41CDB56B2DA67458E4CF1D9'
$payloadHash = '8840CCCBEAFDEBBE6C9D513441B8FB405CC7876D61DD704C4B7E2EB6471958B9'
if (!$ReleaseExe) { $ReleaseExe = Join-Path $root 'VideoDock-2.3.3.exe' }
if (!(Test-Path -LiteralPath $payload) -or (Get-FileHash -LiteralPath $payload).Hash -ne $payloadHash) {
    if ((Get-FileHash -LiteralPath $ReleaseExe).Hash -ne $originalHash) {
        throw 'Use the original VideoDock-2.3.3.exe from the v2.3.3 release.'
    }
    $path = (Resolve-Path -LiteralPath $ReleaseExe).Path
    $assembly = [Reflection.Assembly]::LoadFile($path)
    $resource = $assembly.GetManifestResourceStream('payload')
    try {
        $file = [IO.File]::Create($payload)
        try { $resource.CopyTo($file) } finally { $file.Dispose() }
    } finally { $resource.Dispose() }
    if ((Get-FileHash -LiteralPath $payload).Hash -ne $payloadHash) { throw 'Payload verification failed.' }
}
$opts = @(
    '/nologo','/codepage:65001','/platform:x64','/optimize+','/target:winexe',
    '/r:System.IO.Compression.dll','/r:System.Web.Extensions.dll','/r:System.Web.dll',
    '/r:System.Windows.Forms.dll','/r:System.Xaml.dll','/r:System.Drawing.dll',
    "/r:$net\WPF\WindowsBase.dll","/r:$net\WPF\PresentationCore.dll","/r:$net\WPF\PresentationFramework.dll",
    '/resource:manifest.txt,manifest','/resource:..\build\payload.zip,payload','/win32icon:app.ico',
    '/resource:v21.xaml,ui','/resource:Help.xaml,help','/resource:app.ico,icon','/out:..\build\VideoDock-2.3.3.exe'
)
Push-Location (Join-Path $root 'src')
try {
    & "$net\csc.exe" @opts Engine.cs Download.cs App21.cs Preview.cs Queue.cs Help.cs Portable.cs Releases.cs Updates.cs MediaCheck.cs History.cs Results.cs ErrorReports.cs ReportWindow.cs
    if ($LASTEXITCODE -ne 0) { throw 'C# compilation failed.' }
} finally { Pop-Location }
Get-FileHash -LiteralPath (Join-Path $out 'VideoDock-2.3.3.exe')
