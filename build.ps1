param(
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$version = '1.0.0'
$project = Join-Path $root 'PlayniteSteamShortcut\PlayniteSteamShortcut.csproj'
$extensionFolderName = 'PlayniteSteamShortcut_9C4E7A31-6B2D-4C8F-9A1B-2D5E8F0C3A71'

Push-Location $root
try {
    dotnet build $project -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Build non riuscita.' }

    $output = Join-Path $root 'PlayniteSteamShortcut\bin\Release\net462'
    $stage = Join-Path $root 'dist\PlayniteSteamShortcut'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force $stage | Out-Null

    Copy-Item (Join-Path $output 'PlayniteSteamShortcut.dll') $stage
    Copy-Item (Join-Path $output 'extension.yaml') $stage
    Copy-Item (Join-Path $output 'icon.png') $stage

    $pext = Join-Path $root ("dist\PlayniteSteamShortcut_{0}.pext" -f $version)
    $zip = Join-Path $root ("dist\PlayniteSteamShortcut_{0}.zip" -f $version)
    if (Test-Path $pext) { Remove-Item $pext -Force }
    if (Test-Path $zip) { Remove-Item $zip -Force }

    # Compress-Archive only accepts .zip, while Playnite expects a .pext file.
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force
    Move-Item $zip $pext

    Write-Host ''
    Write-Host "Pacchetto creato: $pext" -ForegroundColor Green

    if ($Install) {
        $playnite = Get-Process Playnite.DesktopApp, Playnite.FullscreenApp -ErrorAction SilentlyContinue
        if ($playnite) {
            throw 'Playnite e'' aperto. Chiudilo, poi rilancia: .\build.ps1 -Install'
        }

        # Remove the previous technical name, otherwise Playnite would load both.
        $legacyTarget = Join-Path $env:APPDATA 'Playnite\Extensions\SteamPlayLink_9C4E7A31-6B2D-4C8F-9A1B-2D5E8F0C3A71'
        if (Test-Path $legacyTarget) { Remove-Item $legacyTarget -Recurse -Force }

        $target = Join-Path $env:APPDATA "Playnite\Extensions\$extensionFolderName"
        if (Test-Path $target) { Remove-Item $target -Recurse -Force }
        New-Item -ItemType Directory -Force $target | Out-Null
        Copy-Item (Join-Path $stage '*') $target

        Write-Host "Installato in: $target" -ForegroundColor Green
        Write-Host 'Avvia Playnite: il plugin comparira'' in Estensioni -> Generiche.'
    }
}
finally {
    Pop-Location
}

