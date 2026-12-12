param([switch]$Anonymous, [string]$AppPath)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$VerbosePreference = 'SilentlyContinue'
$DebugPreference = 'SilentlyContinue'
$endpoint = [uri]'https://openrouter.ai/api/v1/key'
$keyFile = Join-Path $env:LOCALAPPDATA 'FAMY AI\Data\router.dpapi'
$headers = @{ Accept = 'application/json' }
$secretBytes = $null
$shouldRequest = $Anonymous.IsPresent
$authenticated = $false
$failure = $false

Write-Output 'Diagnostic FAMY AI / GET https://openrouter.ai/api/v1/key'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::SystemDefault
Write-Output ('TLS PowerShell : ' + [Net.ServicePointManager]::SecurityProtocol)
try {
    $proxy = [Net.WebRequest]::DefaultWebProxy
    if ($null -eq $proxy -or $proxy.IsBypassed($endpoint)) { Write-Output 'Proxy .NET : connexion directe.' }
    else { Write-Output 'Proxy .NET : utilise pour cet endpoint.' }
} catch { Write-Output ('Proxy .NET : lecture en echec, HRESULT 0x' + $_.Exception.GetBaseException().HResult.ToString('X8')) }

if (-not $Anonymous) {
    $credential = ([string]$env:OPENROUTER_API_KEY).Trim()
    $keySource = 'OPENROUTER_API_KEY'
    try {
        if ($credential.Length -eq 0) {
            $keySource = 'DPAPI'
            Add-Type -AssemblyName System.Security
            $secretBytes = [Security.Cryptography.ProtectedData]::Unprotect(
                [IO.File]::ReadAllBytes($keyFile), $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
            $credential = [Text.Encoding]::UTF8.GetString($secretBytes)
        }
        if ($credential -notmatch '\A[!-~]+\z') { throw [FormatException]::new() }
        $headers['Authorization'] = 'Bearer ' + $credential
        $shouldRequest = $true
        Write-Output ($keySource + ' : lecture reussie.')
    } catch {
        $issue = $_.Exception.GetBaseException()
        Write-Output ($keySource + ' : ' + $issue.GetType().Name + ' 0x' + $issue.HResult.ToString('X8'))
        $failure = $true
    } finally {
        if ($null -ne $secretBytes) { [Array]::Clear($secretBytes, 0, $secretBytes.Length) }
        $credential = $null
    }
}
if ($shouldRequest) {
    try {
        $result = Invoke-WebRequest -Uri $endpoint -Method Get -Headers $headers -UseBasicParsing -MaximumRedirection 0 -TimeoutSec 20
        Write-Output ('PowerShell : HTTP ' + [int]$result.StatusCode)
        if ([int]$result.StatusCode -eq 200) {
            try {
                $document = ConvertFrom-Json -InputObject $result.Content -ErrorAction Stop
                $authenticated = -not $Anonymous -and $document.data -is [PSCustomObject]
                if ($authenticated) { Write-Output 'PowerShell : authentification et structure JSON valides.' }
                else { Write-Output 'PowerShell : reponse inattendue pour la verification authentifiee.' }
            } catch { Write-Output 'PowerShell : le corps HTTP 200 ne contient pas le JSON attendu.' }
        }
        if (-not $authenticated) { $failure = $true }
    } catch {
        for ($issue = $_.Exception; $null -ne $issue; $issue = $issue.InnerException) {
            $line = 'PowerShell : ' + $issue.GetType().Name + ' 0x' + $issue.HResult.ToString('X8')
            if ($issue -is [Net.WebException]) {
                $line += ' / ' + $issue.Status
                if ($issue.Response -is [Net.HttpWebResponse]) { $line += ' / HTTP ' + [int]$issue.Response.StatusCode }
            }
            if ($issue -is [Net.Sockets.SocketException]) { $line += ' / Winsock ' + $issue.NativeErrorCode + ' / ' + $issue.SocketErrorCode }
            Write-Output $line
        }
        $failure = $true
    } finally {
        $headers.Remove('Authorization')
        $result = $null
        $document = $null
    }
}

if (-not $AppPath) {
    $AppPath = Join-Path $PSScriptRoot 'dist\FAMY AI\FAMY AI.exe'
}
if (Test-Path -LiteralPath $AppPath -PathType Leaf) {
    $probeFile = Join-Path ([IO.Path]::GetTempPath()) ('famy-probe-' + [guid]::NewGuid().ToString('N') + '.txt')
    try {
        $flag = if ($Anonymous) { '--openrouter-probe-anonymous' } else { '--openrouter-probe' }
        $appProbe = Start-Process -FilePath $AppPath -ArgumentList @($flag, ('"' + $probeFile + '"')) -WindowStyle Hidden -Wait -PassThru
        if (Test-Path -LiteralPath $probeFile) { Write-Output ('FAMY AI : ' + [IO.File]::ReadAllText($probeFile).Trim()) }
        else { Write-Output 'FAMY AI : le processus de verification n a produit aucun resultat.' }
        if ($appProbe.ExitCode -ne 0) { $failure = $true }
    } catch {
        Write-Output ('FAMY AI : erreur de lancement, HRESULT 0x' + $_.Exception.GetBaseException().HResult.ToString('X8'))
        $failure = $true
    } finally {
        if (Test-Path -LiteralPath $probeFile) { Remove-Item -LiteralPath $probeFile -Force -ErrorAction SilentlyContinue }
    }
}
if ($failure) { exit 1 }
