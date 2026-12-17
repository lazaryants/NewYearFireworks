#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Thumbprint,
    [string]$OutputRoot = (Join-Path $env:USERPROFILE 'Arena76-Signing'),
    [string]$MSBuild,
    [string]$SignTool,
    [string]$ISCC,
    [string]$TimestampUrl = 'http://timestamp.digicert.com'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$signScript = Join-Path $PSScriptRoot 'Sign-File.ps1'
$projectFile = Join-Path $project 'NewYearFireworks.csproj'
$installerFile = Join-Path $project 'installer\NewYearFireworks.iss'
$pf86 = ${env:ProgramFiles(x86)}

if (-not $Thumbprint) {
    $Thumbprint = (Get-Content -LiteralPath (Join-Path $env:USERPROFILE 'Arena76-Signing\thumbprint.txt') -Raw).Trim()
}
$Thumbprint = $Thumbprint.Trim().ToUpperInvariant()
if ($Thumbprint -notmatch '^[0-9A-F]{40}$') { throw 'Invalid certificate thumbprint.' }
$cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
if (-not $cert.HasPrivateKey -or $cert.NotAfter -le (Get-Date) -or $cert.NotBefore -gt (Get-Date)) {
    throw 'The selected signing certificate is not usable.'
}
if ($TimestampUrl -notmatch '^https?://[A-Za-z0-9.-]+(?::[0-9]+)?(?:/[A-Za-z0-9._~/-]*)?$') {
    throw 'Specify a plain HTTP(S) timestamp URL.'
}
if (-not $MSBuild) {
    $vswhere = Join-Path $pf86 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) { throw 'vswhere not found.' }
    $MSBuild = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' |
        Select-Object -First 1
}
if (-not $SignTool) {
    $SignTool = Get-ChildItem -Path (Join-Path $pf86 'Windows Kits\10\bin') -Filter signtool.exe -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Directory.Name -eq 'x64' } |
        Sort-Object FullName -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ISCC) {
    $ISCC = Get-ChildItem -Path @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6*'),
        (Join-Path $pf86 'Inno Setup 6*'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6*')
    ) -Filter ISCC.exe -Recurse -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
foreach ($tool in @($MSBuild, $SignTool, $ISCC)) {
    if (-not $tool -or -not (Test-Path -LiteralPath $tool -PathType Leaf)) {
        throw 'A required tool is missing. Specify -MSBuild, -SignTool or -ISCC explicitly.'
    }
}
$SignTool = (Get-Item -LiteralPath $SignTool).FullName
if ($SignTool.Contains('$') -or $SignTool.Contains('"')) {
    throw 'SignTool path contains unsupported characters for Inno Setup.'
}
$issText = [IO.File]::ReadAllText($installerFile)
$versionMatch = [regex]::Match($issText, '(?m)^#define\s+MyAppVersion\s+"([0-9][0-9A-Za-z.-]*)"\s*$')
if (-not $versionMatch.Success) { throw 'Cannot determine installer version.' }
$version = $versionMatch.Groups[1].Value
if ([regex]::Matches($issText, '(?m)^\[Setup\]\r?$').Count -ne 1 -or
    $issText -match '(?im)^\s*(SignTool|SignedUninstaller)\s*=') {
    throw 'Unexpected installer signing configuration; review the source script.'
}

$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$stage = Join-Path $OutputRoot ('Release-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0,8))
$bin = Join-Path $stage 'bin\Release'
$work = Join-Path $stage 'package-work'
$dist = Join-Path $stage 'dist'
$null = New-Item -ItemType Directory -Path @($bin, (Join-Path $stage 'installer'), (Join-Path $stage 'Assets'), $work, $dist) -Force
Write-Host "Working directory: $stage"
Write-Host 'Building Release...'
& $MSBuild $projectFile /t:Rebuild /p:Configuration=Release /p:Platform=AnyCPU /m /verbosity:minimal
if ($LASTEXITCODE -ne 0) { throw "MSBuild failed (exit $LASTEXITCODE)." }

foreach ($name in @('NewYearFireworks.exe', 'NewYearFireworks.exe.config')) {
    Copy-Item -LiteralPath (Join-Path $project "bin\Release\$name") -Destination $bin
}
Copy-Item -LiteralPath (Join-Path $project 'Assets\NewYearFireworks.ico') -Destination (Join-Path $stage 'Assets')
$exe = Join-Path $bin 'NewYearFireworks.exe'
& $signScript -Path $exe -Thumbprint $Thumbprint -SignTool $SignTool -TimestampUrl $TimestampUrl

$iss = Join-Path $stage 'installer\NewYearFireworks.iss'
$issText = $issText -replace '(?m)^\[Setup\]\r?$', "[Setup]`r`nSignTool=Arena76`r`nSignedUninstaller=yes"
[IO.File]::WriteAllText($iss, $issText, [Text.UTF8Encoding]::new($true))

$signCommand = '$q' + $SignTool + '$q sign /v /s My /sha1 ' + $Thumbprint +
    ' /fd SHA256 /tr ' + $TimestampUrl + ' /td SHA256 $f'
$setupBase = "NewYearFireworks-Setup-$version-Signed"
Write-Host 'Building signed installer and uninstaller...'
& $ISCC "/SArena76=$signCommand" "/O$work" "/F$setupBase" $iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed (exit $LASTEXITCODE)." }
$setup = Join-Path $work "$setupBase.exe"
& $signScript -Path $setup -Thumbprint $Thumbprint -SignTool $SignTool -VerifyOnly

# Only final packages go into dist; Inno Setup's cached signed uninstaller stays in package-work.
Copy-Item -LiteralPath $setup -Destination $dist
$zip = Join-Path $dist "NewYearFireworks-Portable-$version-Signed.zip"
Compress-Archive -LiteralPath @($exe, (Join-Path $bin 'NewYearFireworks.exe.config'), (Join-Path $project 'README.md')) -DestinationPath $zip
Get-ChildItem -LiteralPath $dist -File |
    Sort-Object Name |
    ForEach-Object {
        $hash = Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256
        "$($hash.Hash.ToLowerInvariant())  $($_.Name)"
    } | Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Signed packages: $dist" -ForegroundColor Green
Write-Host 'Test the installed application and uninstaller signatures separately.'
