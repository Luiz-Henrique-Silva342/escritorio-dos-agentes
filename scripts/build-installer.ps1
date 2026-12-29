# Gera dist\EscritorioSetup.exe, com o app e o .NET dentro.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
$files = Join-Path $dist 'files'
$payload = Join-Path $dist 'payload.zip'
$dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

function Invoke-Dotnet {
    & $dotnet @args --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Falhou: dotnet $args" }
}

# Limpa só o conteúdo: a própria pasta pode estar aberta no Explorador ou em um terminal.
if (Test-Path -LiteralPath $dist) { Get-ChildItem -LiteralPath $dist -Force | Remove-Item -Recurse -Force }

Invoke-Dotnet publish "$root\src\Escritorio.App" -c Release -r win-x64 --self-contained -o $files `
    -p:DebugType=none -p:SatelliteResourceLanguages=pt-BR

# O mesmo programa sem o pacote embutido serve de desinstalador.
$setup = "$root\src\Escritorio.Setup"
Invoke-Dotnet build $setup -c Release -o "$dist\uninstaller" -p:DebugType=none
Copy-Item "$dist\uninstaller\EscritorioSetup.exe" "$files\Uninstall.exe"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, $payload)
Invoke-Dotnet build $setup -c Release -o "$dist\installer" -p:DebugType=none "-p:Payload=$payload"
Move-Item "$dist\installer\EscritorioSetup.exe" $dist
Remove-Item "$dist\uninstaller", "$dist\installer", $files, $payload -Recurse

$result = Get-Item "$dist\EscritorioSetup.exe"
Write-Host ("Instalador pronto: {0} ({1:0} MB)" -f $result.FullName, ($result.Length / 1MB))
