<#
    Compila o MiniMetroGA e instala no jogo (Windows).

        .\build.ps1                compila e instala (faz o setup se faltar algo)
        .\build.ps1 -Run           idem e abre o jogo
        .\build.ps1 -Run -Tail     idem e segue o log
        .\build.ps1 -Bench         compila tambem o runner de experimentos (src\Bench)
        .\build.ps1 -GameDir <pasta do MiniMetro>

    Setup (uma vez): baixa o Unity Doorstop 4.5.0 (x86) para a pasta do jogo,
    escreve doorstop_config.ini e baixa a IMGUIModule nao-stripada + netstandard
    para <jogo>\MiniMetroGA\lib. Tudo conferido por sha256.

    .NET SDK: usa o `dotnet` do PATH ou, se nao houver, o de D:\tools\dotnet
    (instalado com dotnet-install.ps1 -InstallDir D:\tools\dotnet). Nesse caso
    caches, NuGet e temporarios tambem ficam em D:\tools, nada vai para C:.
#>
[CmdletBinding()]
param(
    [string]$GameDir = "",
    [switch]$Run,
    [switch]$Tail,
    [switch]$Bench,
    [string]$Configuration = "Release",
    [string]$Tools = "D:\tools"
)

$ErrorActionPreference = "Stop"
$Repo    = Split-Path -Parent $MyInvocation.MyCommand.Path
$Project = Join-Path $Repo "src\MiniMetroGA\MiniMetroGA.csproj"

# ---- pasta do jogo ----
if (-not $GameDir) {
    $candidates = @("D:\SteamLibrary\steamapps\common\MiniMetro", (Split-Path -Parent $Repo),
                    "C:\Program Files (x86)\Steam\steamapps\common\MiniMetro")
    foreach ($c in $candidates) { if (Test-Path (Join-Path $c "MiniMetro.exe")) { $GameDir = $c; break } }
}
if (-not $GameDir -or -not (Test-Path (Join-Path $GameDir "MiniMetro.exe"))) {
    throw "MiniMetro.exe nao encontrado. Use -GameDir <pasta do jogo>."
}
$ModDir  = Join-Path $GameDir "MiniMetroGA"
$LogFile = Join-Path $ModDir "MiniMetroGA.log"
Write-Host "Jogo : $GameDir"
Write-Host "Mod  : $ModDir"

# ---- dotnet ----
$Dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $Dotnet) {
    $Dotnet = Join-Path $Tools "dotnet\dotnet.exe"
    if (-not (Test-Path $Dotnet)) { throw ".NET SDK nao encontrado (nem no PATH nem em $Tools\dotnet)." }
    foreach ($d in "dotnet-home", "nuget", "appdata", "localappdata", "tmp") { New-Item -ItemType Directory -Force (Join-Path $Tools $d) | Out-Null }
    $env:DOTNET_ROOT      = Join-Path $Tools "dotnet"
    $env:DOTNET_CLI_HOME  = Join-Path $Tools "dotnet-home"
    $env:NUGET_PACKAGES   = Join-Path $Tools "nuget"
    $env:APPDATA          = Join-Path $Tools "appdata"
    $env:LOCALAPPDATA     = Join-Path $Tools "localappdata"
    $env:TEMP             = Join-Path $Tools "tmp"
    $env:TMP              = $env:TEMP
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"

# ---- setup: Doorstop + lib ----
function Get-ZipMember([string]$Url, [string]$Member, [string]$Dest, [string]$Sha) {
    if ((Test-Path $Dest) -and ((Get-FileHash $Dest -Algorithm SHA256).Hash -eq $Sha)) { return }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ([IO.Path]::GetRandomFileName() + ".zip")
    Write-Host "baixando $(Split-Path -Leaf $Dest) de $Url" -ForegroundColor Cyan
    Invoke-WebRequest -UseBasicParsing $Url -OutFile $tmp
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($tmp)
    try {
        $entry = $zip.GetEntry($Member)
        if (-not $entry) { throw "$Member nao esta em $Url" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $Dest, $true)
    } finally { $zip.Dispose(); Remove-Item $tmp -Force }
    if ((Get-FileHash $Dest -Algorithm SHA256).Hash -ne $Sha) { Remove-Item $Dest; throw "sha256 de $Dest nao confere." }
}

$DoorstopUrl = "https://github.com/NeighTools/UnityDoorstop/releases/download/v4.5.0/doorstop_win_release_4.5.0.zip"
$UnityLibs   = "https://unity.bepinex.dev/libraries/2022.3.62.zip"
$Corlibs     = "https://unity.bepinex.dev/corlibs/2022.3.62.zip"
New-Item -ItemType Directory -Force (Join-Path $ModDir "lib"), (Join-Path $ModDir "bin") | Out-Null
Get-ZipMember $DoorstopUrl "x86/winhttp.dll" (Join-Path $GameDir "winhttp.dll") "CC643B54484F694A8E0E6641CAC79D74141009AFC9E24D826F6FD7FD48FD182A"
Get-ZipMember $UnityLibs "UnityEngine.IMGUIModule.dll" (Join-Path $ModDir "lib\UnityEngine.IMGUIModule.dll") "881B8FEB0C5CF9906A38B17DFA1AECCFD7AD99BC31D82CDDF0286A0FAED3B8CB"
Get-ZipMember $Corlibs "netstandard.dll" (Join-Path $ModDir "lib\netstandard.dll") "BF0B7EAC9010B75413E4EC1A07A3453BC6A68EEB8E916FBED7C1F2777841F7C7"
Set-Content -Path (Join-Path $GameDir ".doorstop_version") -Value "4.5.0" -Encoding ascii
@"
[General]
enabled=true
target_assembly=MiniMetroGA\bin\MiniMetroGA.dll
redirect_output_log=false
boot_config_override=
ignore_disable_switch=false

[UnityMono]
dll_search_path_override=MiniMetroGA\lib
debug_enabled=false
debug_address=127.0.0.1:10000
debug_suspend=false
"@ | Set-Content -Path (Join-Path $GameDir "doorstop_config.ini") -Encoding ascii

# ---- compilar ----
$running = Get-Process MiniMetro -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "MiniMetro aberto; fechando para liberar a DLL..." -ForegroundColor Yellow
    Stop-Process -Name MiniMetro -Force
    Start-Sleep -Milliseconds 800
}

& $Dotnet build $Project -c $Configuration -v m -nologo -p:GameDir="$GameDir"
if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao do mod." }

if ($Bench) {
    & $Dotnet build (Join-Path $Repo "src\Bench\Bench.csproj") -c $Configuration -v m -nologo
    if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao do Bench." }
}
Write-Host "OK." -ForegroundColor Green

if ($Run) {
    if (Test-Path $LogFile) { Remove-Item $LogFile -Force }
    Write-Host "Abrindo o jogo..."
    Start-Process -FilePath (Join-Path $GameDir "MiniMetro.exe") -WorkingDirectory $GameDir
    if ($Tail) {
        while (-not (Test-Path $LogFile)) { Start-Sleep -Milliseconds 300 }
        Get-Content $LogFile -Wait
    }
}
