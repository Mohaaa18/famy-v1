$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'The Windows .NET Framework compiler is missing.' }

$versionSource = Join-Path $root 'Version.cs'
$version = [regex]::Match((Get-Content -Raw $versionSource), 'AssemblyInformationalVersion\("([^"]+)"\)').Groups[1].Value
if (-not $version) { throw 'AssemblyInformationalVersion is missing.' }

$dist = Join-Path $root 'dist'
$stage = Join-Path $dist ('.famy-build-' + [Guid]::NewGuid().ToString('N'))
$portable = Join-Path $stage 'FAMY AI'
New-Item -ItemType Directory -Force -Path (Join-Path $portable 'illustrations') | Out-Null
$keepPrevious = $false

try {
    $framework = Split-Path -Parent $compiler
    $wpfRefs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object {
        "/r:$(Join-Path $framework ('WPF\' + $_ + '.dll'))"
    }
    $manifest = Join-Path $root 'app.manifest'
    $icon = Join-Path $root 'FAMY.ico'
    $common = '/noconfig','/nologo','/target:winexe','/platform:anycpu','/codepage:65001','/optimize+',"/win32manifest:$manifest","/win32icon:$icon",
        '/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll'
    $appSources = 'Booth.cs','PhotoCore.cs','Operator.cs','DesktopUi.cs','BoothServices.cs','Localization.cs','Validation.cs','Version.cs' |
        ForEach-Object { Join-Path $root $_ }
    $theme = Join-Path $root 'Theme.xaml'
    $app = Join-Path $portable 'FAMY AI.exe'
    & $compiler @common "/out:$app" "/resource:$theme,Famy.Theme" /r:System.Net.Http.dll /r:System.Runtime.Serialization.dll /r:System.Web.Extensions.dll /r:System.Security.dll /r:System.Xaml.dll /r:System.Xml.dll @wpfRefs @appSources
    if ($LASTEXITCODE -ne 0) { throw 'FAMY AI compilation failed.' }

    $catalogue = Join-Path $root 'modes.json'
    Copy-Item -LiteralPath $catalogue,(Join-Path $root 'FAMY AI.exe.config') -Destination $portable
    $styles = Get-Content -LiteralPath $catalogue -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($styles.Count -ne 24 -or @($styles.id | Sort-Object -Unique).Count -ne 24 -or @($styles.prompt | Sort-Object -Unique).Count -ne 24) {
        throw 'Expected 24 distinct styles and prompts.'
    }
    foreach ($style in $styles) {
        foreach ($field in 'name','nameEn','summary','summaryEn','category','prompt','id') {
            if ([string]::IsNullOrWhiteSpace($style.$field)) { throw "Missing catalogue field $field." }
        }
        if ($style.image -cne "illustrations/$($style.id).jpg") { throw 'Unexpected illustration path.' }
        if ($style.image -cnotmatch '^illustrations/[a-z0-9-]+\.jpg$') { throw "Invalid demo image path for $($style.id)." }
        Copy-Item -LiteralPath (Join-Path $root $style.image) -Destination (Join-Path $portable 'illustrations')
    }

    $payload = Join-Path $stage 'payload.zip'
    Compress-Archive -Path (Join-Path $portable '*') -DestinationPath $payload
    $installerName = "FAMY-AI-Setup-$version.exe"
    $setup = Join-Path $stage $installerName
    & $compiler @common "/out:$setup" "/resource:$payload,Payload" /r:System.Windows.Forms.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.CSharp.dll (Join-Path $root 'Setup.cs') (Join-Path $root 'Localization.cs') $versionSource
    if ($LASTEXITCODE -ne 0) { throw 'FAMY AI installer compilation failed.' }

    $published = Join-Path $dist 'FAMY AI'
    $previous = Join-Path $stage 'previous'
    $publishedSetup = Join-Path $dist $installerName
    $publishLock = New-Object Threading.Mutex($false,'Local\FamyAi.Build')
    try {
        try { $null = $publishLock.WaitOne() }
        catch [Threading.AbandonedMutexException] {}
        try {
            if (Test-Path -LiteralPath $published) {
                function Assert-PackagedTree([string]$ExistingFolder, [string]$NewFolder) {
                    if ((Get-Item -LiteralPath $ExistingFolder -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
                        throw 'A linked directory was found in the previous portable build.'
                    }
                    foreach ($entry in Get-ChildItem -LiteralPath $ExistingFolder -Force) {
                        $next = Join-Path $NewFolder $entry.Name
                        if ($entry.PSIsContainer -and [IO.Directory]::Exists($next)) {
                            Assert-PackagedTree $entry.FullName $next
                        } elseif ($entry.PSIsContainer -or ![IO.File]::Exists($next) -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                            throw 'Extra files found in the previous portable build. Keep personal files outside the build folder.'
                        }
                    }
                }
                Assert-PackagedTree $published $portable
                [IO.Directory]::Move($published,$previous)
            }
            try {
                [IO.Directory]::Move($portable,$published)
                try {
                    if ([IO.File]::Exists($publishedSetup)) {
                        [IO.File]::Replace($setup,$publishedSetup,(Join-Path $stage 'previous-installer.exe'))
                    } else {
                        [IO.File]::Move($setup,$publishedSetup)
                    }
                } catch {
                    [IO.Directory]::Move($published,$portable)
                    throw
                }
            } catch {
                if (Test-Path -LiteralPath $previous) {
                    $keepPrevious = $true
                    [IO.Directory]::Move($previous,$published)
                    $keepPrevious = $false
                }
                throw
            }
        } finally { $publishLock.ReleaseMutex() }
    } finally { $publishLock.Dispose() }
    Get-Item -LiteralPath (Join-Path $published 'FAMY AI.exe'),$publishedSetup
} finally {
    if (!$keepPrevious) {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        $expectedStage = [IO.Path]::GetFullPath($stage)
        $workspacePrefix = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
        if ($resolvedStage -eq $expectedStage -and $resolvedStage.StartsWith($workspacePrefix,[StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
