param([string]$ExecutablePath)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
}
$output = Join-Path $PSScriptRoot 'dist'
[void](New-Item -ItemType Directory -Path $output -Force)
$exe = if ([string]::IsNullOrWhiteSpace($ExecutablePath)) { Join-Path $output 'UsageWidget.exe' } else { $ExecutablePath }
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
$framework = Split-Path -Parent $compiler
$accessibility = @('UIAutomationClient.dll','UIAutomationTypes.dll','WindowsBase.dll' | ForEach-Object {
    '/r:' + (Join-Path $framework ('WPF/' + $_))
})
$manifest = Join-Path $PSScriptRoot 'Widget.manifest'
$icon = Join-Path $PSScriptRoot 'UsageWidget.ico'
$mascotResources = @('relaxed', 'focused', 'reset' | ForEach-Object {
    $sprite = Join-Path $PSScriptRoot "assets/sd-mascot-$_.png"
    "/resource:$sprite,UsageWidget.Mascot.$_.png"
})
$webViewVersion = '1.0.4370.26'
$sdk = Join-Path $PSScriptRoot "obj/webview2/$webViewVersion"
[void](New-Item -ItemType Directory -Path $sdk -Force)
$archive = Join-Path $sdk 'package.nupkg'
$webViewHash = '1C0DACAC84B70109B3FD42F90C53A0BA942ABC3A87590D7A4E0CCD86E4A06CF4'
if (!(Test-Path -LiteralPath $archive)) {
    $download = Join-Path $sdk 'package.download'
    try {
        $packageUrl = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webViewVersion/microsoft.web.webview2.$webViewVersion.nupkg"
        Invoke-WebRequest -UseBasicParsing -Uri $packageUrl -OutFile $download -TimeoutSec 60
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $download).Hash -ne $webViewHash) {
            throw '다운로드한 WebView2 패키지의 해시가 예상 값과 다릅니다.'
        }
        Move-Item -LiteralPath $download -Destination $archive
    } finally {
        if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
    }
}
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $archive).Hash -ne $webViewHash) {
    throw '빌드 캐시의 WebView2 패키지 해시가 예상 값과 다릅니다.'
}
$architecture = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') {
    'arm64'
} elseif ([Environment]::Is64BitOperatingSystem) { 'x64' } else { 'x86' }
$coreName = 'Microsoft.Web.WebView2.Core.dll'
$formsName = 'Microsoft.Web.WebView2.WinForms.dll'
$assets = [ordered]@{
    $coreName = "lib/net462/$coreName"
    $formsName = "lib/net462/$formsName"
    'WebView2Loader.dll' = "runtimes/win-$architecture/native/WebView2Loader.dll"
    'WebView2-LICENSE.txt' = 'LICENSE.txt'
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$package = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($asset in $assets.GetEnumerator()) {
        $entry = $package.GetEntry($asset.Value)
        if ($null -eq $entry) { throw "WebView2 패키지에 $($asset.Value) 파일이 없습니다." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $sdk $asset.Key), $true)
    }
} finally { $package.Dispose() }
$webViewRefs = @($coreName, $formsName) | ForEach-Object { '/r:' + (Join-Path $sdk $_) }
& $compiler /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ "/win32manifest:$manifest" "/win32icon:$icon" "/out:$exe" /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Security.dll $mascotResources $accessibility $webViewRefs $sources
if ($LASTEXITCODE -ne 0) { throw '위젯을 빌드하지 못했습니다.' }
$exeFolder = Split-Path -Parent (Get-Item -LiteralPath $exe).FullName
foreach ($asset in $assets.Keys) {
    Copy-Item -LiteralPath (Join-Path $sdk $asset) -Destination $exeFolder -Force
}
Get-Item -LiteralPath $exe
