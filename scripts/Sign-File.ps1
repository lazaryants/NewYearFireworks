#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Path,
    [string]$Thumbprint,
    [string]$SignTool,
    [string]$TimestampUrl = 'http://timestamp.digicert.com',
    [switch]$VerifyOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $Thumbprint) {
    $Thumbprint = (Get-Content -LiteralPath (Join-Path $env:USERPROFILE 'Arena76-Signing\thumbprint.txt') -Raw).Trim()
}
$Thumbprint = $Thumbprint.Trim().ToUpperInvariant()
if ($Thumbprint -notmatch '^[0-9A-F]{40}$') {
    throw 'Expected a 40-character certificate thumbprint.'
}
if (-not $SignTool) {
    $SignTool = Get-ChildItem -Path (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin') -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq 'x64' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $SignTool -or -not (Test-Path -LiteralPath $SignTool -PathType Leaf)) {
    throw 'SignTool not found. Install Windows SDK Signing Tools or pass -SignTool.'
}
$file = Get-Item -LiteralPath $Path
if ($file.PSIsContainer) { throw 'Specify a single file, not a directory.' }
$fullPath = $file.FullName

if (-not $VerifyOnly) {
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
    if (-not $cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)) {
        throw 'The selected certificate has no accessible private key or is outside its validity period.'
    }
    $previous = Get-AuthenticodeSignature -LiteralPath $fullPath
    if ($previous.Status -ne 'NotSigned') {
        throw "Refusing to overwrite an existing or invalid signature: $fullPath"
    }
    & $SignTool sign /v /s My /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $fullPath
    if ($LASTEXITCODE -ne 0) { throw "SignTool signing failed (exit $LASTEXITCODE)." }
}

& $SignTool verify /pa /v $fullPath
if ($LASTEXITCODE -ne 0) { throw "SignTool verification failed (exit $LASTEXITCODE)." }
$sig = Get-AuthenticodeSignature -LiteralPath $fullPath
if ($sig.Status -ne 'Valid' -or -not $sig.SignerCertificate -or
    $sig.SignerCertificate.Thumbprint -ne $Thumbprint -or -not $sig.TimeStamperCertificate) {
    throw "Expected valid signature, selected signer and trusted timestamp: $fullPath"
}
Write-Host "Verified: $fullPath" -ForegroundColor Green
