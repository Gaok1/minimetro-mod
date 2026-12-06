<#
    Teste A/B do modelo com frota dentro do jogo (src/MiniMetroGA/Control/AutoValidate.cs).
    Para cada mapa (cidade, semana, semente) e cada modelo (static, fleet) abre o
    jogo, pula para a semana, otimiza, aplica, mede N dias e fecha. Mesmo mapa e
    mesma semente do AG nos dois modelos.

        .\tools\validate-fleet.ps1 -GameDir D:\tools\mmtest\MiniMetro -Weeks 5,8 -Seeds 1,2,3

    Use uma copia do jogo: a validacao concede upgrades e roda partidas inteiras.
    Resultado: <GameDir>\MiniMetroGA\experiments\validate.csv
#>
param(
    [Parameter(Mandatory)][string]$GameDir,
    [string]$City = "london",
    [int[]]$Weeks = @(5),
    [int[]]$Seeds = @(1),
    [string[]]$Models = @("static", "fleet"),
    [int]$GaSeed = 1,
    [int]$Days = 10,
    [int]$Warmup = 1,
    [int]$Speed = 4,
    [int]$Carriages = 0,
    [int]$TimeoutSec = 900,
    [switch]$StealFocus   # traz a janela para frente; sem ele so avisa o jogo de que tem foco (WM_ACTIVATE)
)
$ErrorActionPreference = "Stop"
$exe = Join-Path $GameDir "MiniMetro.exe"
$log = Join-Path $GameDir "MiniMetroGA\MiniMetroGA.log"
if (Get-Process MiniMetro -ErrorAction SilentlyContinue) { throw "Feche o jogo antes de validar." }

Add-Type -Namespace Win -Name U32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
'@
function Focus-Window($proc) {
    $h = $proc.MainWindowHandle
    if ($h -eq [IntPtr]::Zero) { return }
    if (-not $StealFocus) {
        # o Unity so roda Update com foco: diz a janela que ela esta ativa sem tira-la do fundo
        [Win.U32]::PostMessage($h, 0x1C, [IntPtr]1, [IntPtr]::Zero) | Out-Null   # WM_ACTIVATEAPP
        [Win.U32]::PostMessage($h, 0x06, [IntPtr]1, [IntPtr]::Zero) | Out-Null   # WM_ACTIVATE (WA_ACTIVE)
        [Win.U32]::PostMessage($h, 0x07, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null # WM_SETFOCUS
        return
    }
    [Win.U32]::keybd_event(0x12, 0, 0, [UIntPtr]::Zero)
    [Win.U32]::keybd_event(0x12, 0, 2, [UIntPtr]::Zero)
    [Win.U32]::ShowWindow($h, 9) | Out-Null
    [Win.U32]::SetForegroundWindow($h) | Out-Null
}

foreach ($seed in $Seeds) {
    foreach ($week in $Weeks) {
        foreach ($model in $Models) {
            $env:MINIMETROGA_CAPTURE = $City
            $env:MINIMETROGA_CAPTURE_WEEK = "$week"
            $env:MINIMETROGA_CAPTURE_SEED = "$seed"
            $env:MINIMETROGA_CAPTURE_QUIT = "1"
            $env:MINIMETROGA_VALIDATE = $model
            $env:MINIMETROGA_VALIDATE_GASEED = "$GaSeed"
            $env:MINIMETROGA_VALIDATE_DAYS = "$Days"
            $env:MINIMETROGA_VALIDATE_WARMUP = "$Warmup"
            $env:MINIMETROGA_VALIDATE_SPEED = "$Speed"
            $env:MINIMETROGA_VALIDATE_CARRIAGES = "$Carriages"
            Write-Host ("{0}_w{1}_s{2} {3}..." -f $City, $week, $seed, $model) -NoNewline
            $prev = [Win.U32]::GetForegroundWindow()
            $p = Start-Process -FilePath $exe -WorkingDirectory $GameDir -PassThru
            $sentBack = $StealFocus
            $deadline = (Get-Date).AddSeconds($TimeoutSec)
            # o Unity do jogo para sem foco: devolve o foco enquanto roda
            while (-not $p.HasExited -and (Get-Date) -lt $deadline) {
                Start-Sleep -Seconds 2
                $p.Refresh()
                if (-not $p.HasExited) {
                    # ao abrir a janela vem para frente: manda para tras e devolve o foco a quem tinha
                    if (-not $sentBack -and $p.MainWindowHandle -ne [IntPtr]::Zero) {
                        [Win.U32]::SetWindowPos($p.MainWindowHandle, [IntPtr]1, 0, 0, 0, 0, 0x13) | Out-Null  # HWND_BOTTOM, sem ativar
                        if ($prev -ne [IntPtr]::Zero) { [Win.U32]::SetForegroundWindow($prev) | Out-Null }
                        $sentBack = $true
                    }
                    Focus-Window $p
                }
            }
            if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; Write-Host " tempo esgotado" -NoNewline }
            $line = Select-String -Path $log -Pattern "VALIDATE fim|CAPTURE fim" | Select-Object -Last 1
            Write-Host ("  " + ($line.Line -replace '^.*(VALIDATE|CAPTURE) fim: ', ''))
        }
    }
}
Remove-Item Env:MINIMETROGA_CAPTURE*, Env:MINIMETROGA_VALIDATE*
