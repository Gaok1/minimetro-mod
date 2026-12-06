<#
    Captura snapshots sem mao humana: abre o jogo com o mod, pula para a semana
    pedida, grava o snapshot e fecha (ver src/MiniMetroGA/Control/AutoCapture.cs).

        .\tools\capture.ps1 -City london -Weeks 2,4,6 -Seeds 1
        .\tools\capture.ps1 -City london -Weeks 5 -Seeds 1,2,3

    Os arquivos vao para entrega/experimentos/snapshots/<cidade>_w<semana>_s<semente>.txt.
    O mod precisa estar instalado (.\build.ps1).
#>
param(
    [string]$City = "london",
    [int[]]$Weeks = @(4),
    [int[]]$Seeds = @(1),
    [string]$GameDir = "D:\SteamLibrary\steamapps\common\MiniMetro",
    [int]$TimeoutSec = 120
)
$ErrorActionPreference = "Stop"
$Repo = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $GameDir "MiniMetro.exe"
$src = Join-Path $GameDir "MiniMetroGA\experiments\snapshots"
$dst = Join-Path $Repo "entrega\experimentos\snapshots"
$log = Join-Path $GameDir "MiniMetroGA\MiniMetroGA.log"
New-Item -ItemType Directory -Force $dst | Out-Null

if (Get-Process MiniMetro -ErrorAction SilentlyContinue) { throw "Feche o jogo antes de capturar." }

# O Unity do jogo para o Update sem foco: traz a janela para frente assim que ela existir.
Add-Type -Namespace Win -Name U32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
'@
function Focus-Window($proc) {
    for ($i = 0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 500
        $proc.Refresh()
        if ($proc.HasExited) { return }
        $h = $proc.MainWindowHandle
        if ($h -ne [IntPtr]::Zero) {
            [Win.U32]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)   # ALT: libera o SetForegroundWindow
            [Win.U32]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
            [Win.U32]::ShowWindow($h, 9) | Out-Null               # SW_RESTORE
            [Win.U32]::SetForegroundWindow($h) | Out-Null
            return
        }
    }
}

foreach ($seed in $Seeds) {
    foreach ($week in $Weeks) {
        $name = "{0}_w{1}_s{2}.txt" -f $City, $week, $seed
        Remove-Item (Join-Path $src $name) -ErrorAction SilentlyContinue
        $env:MINIMETROGA_CAPTURE = $City
        $env:MINIMETROGA_CAPTURE_WEEK = "$week"
        $env:MINIMETROGA_CAPTURE_SEED = "$seed"
        $env:MINIMETROGA_CAPTURE_QUIT = "1"
        Write-Host ("captura {0}..." -f $name) -NoNewline
        $p = Start-Process -FilePath $exe -WorkingDirectory $GameDir -PassThru
        Focus-Window $p
        if (-not $p.WaitForExit($TimeoutSec * 1000)) {
            Stop-Process -Id $p.Id -Force
            Write-Host " tempo esgotado"
        }
        $file = Join-Path $src $name
        if (Test-Path $file) {
            Copy-Item $file $dst -Force
            $line = Select-String -Path $log -Pattern "CAPTURE fim" | Select-Object -Last 1
            Write-Host (" ok  " + ($line.Line -replace '^.*CAPTURE fim: ', ''))
        } else {
            $line = Select-String -Path $log -Pattern "CAPTURE" | Select-Object -Last 1
            Write-Host (" falhou  " + $line.Line)
        }
    }
}
Remove-Item Env:MINIMETROGA_CAPTURE*
