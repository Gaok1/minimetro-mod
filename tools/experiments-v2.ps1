<#
    Bateria ampliada de experimentos (todas as threads da maquina), sobre os
    snapshots de Londres. Resultados em entrega/experimentos/resultados/v2/.

      E1  populacao x geracoes: pop 50..2000, 3000 geracoes, curva do melhor nas
          geracoes 0,50,100,300,1000,2000,3000 (o prefixo de uma execucao longa
          e identico a uma execucao curta com a mesma semente)
      E2  um fator por vez em pop 200 / 1000 geracoes: elitismo, torneio,
          crossover, mutacao
      E2b elitismo (fracao da populacao) x populacao
      E3  configuracao final x original x busca aleatoria de mesmo orcamento
          (rodar depois de escolher a configuracao: -Only E3 -Final "pop,gens,elite,tour,cx,mut")

        .\tools\experiments-v2.ps1 [-Only E1,E2,E2b] [-Seeds 1-20] [-Threads 24]
#>
param(
    [string[]]$Only = @('E1', 'E2', 'E2b'),
    [string]$Seeds = '1-20',
    [int]$Threads = [Environment]::ProcessorCount,
    [string]$Final = ''
)
$ErrorActionPreference = 'Stop'
if (-not $env:DOTNET_ROOT -and (Test-Path 'D:\tools\dotnet')) { $env:DOTNET_ROOT = 'D:\tools\dotnet' }
$Repo = Split-Path -Parent $PSScriptRoot
$bench = Join-Path $Repo 'src\Bench\bin\Release\net8.0\mmga-bench.exe'
$snap = Join-Path $Repo 'entrega\experimentos\snapshots'
$out = Join-Path $Repo 'entrega\experimentos\resultados\v2'
New-Item -ItemType Directory -Force $out | Out-Null
$problems = (3, 5, 8 | ForEach-Object { Join-Path $snap "london_w${_}_s1.txt" }) -join ','

# o jogo pode estar aberto: as threads do AG ficam abaixo dele na fila do Windows
[Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal'

function Invoke-Grid([string]$tag, [string[]]$extra) {
    $csv = Join-Path $out "$tag.csv"
    $log = Join-Path $out "$tag.txt"
    Write-Host "== $tag"
    & $bench --grid --problem $problems --seeds $Seeds --threads $Threads --tag $tag --csv $csv @extra 2>&1 | Tee-Object -FilePath $log
}

if ($Only -contains 'E1') {
    Invoke-Grid 'E1_populacao' @('--pop', '50,100,200,500,1000,2000', '--gens', '3000', '--elite', '2.5%',
        '--checkpoints', '0,50,100,300,1000,2000,3000')
}
if ($Only -contains 'E2') {
    $base = @{ pop = '200'; gens = '1000'; elite = '5'; tour = '3'; cx = '0.8'; mut = '0.3' }
    $vary = [ordered]@{
        elite = '0,1,2,5,10,20,50'
        tour  = '2,3,5,8'
        cx    = '0.5,0.8,0.95'
        mut   = '0.1,0.3,0.5,0.8,1.0'
    }
    foreach ($k in $vary.Keys) {
        $a = @()
        foreach ($p in 'pop', 'gens', 'elite', 'tour', 'cx', 'mut') { $a += "--$p"; $a += $(if ($p -eq $k) { $vary[$k] } else { $base[$p] }) }
        Invoke-Grid "E2_$k" $a
    }
}
if ($Only -contains 'E2b') {
    Invoke-Grid 'E2b_elitismo_pop' @('--pop', '100,500', '--gens', '1000', '--elite', '0,1%,2.5%,5%,10%,20%')
}
if ($Only -contains 'E3') {
    if (-not $Final) { throw 'E3 precisa de -Final "pop,gens,elite,tour,cx,mut"' }
    $f = $Final -split ','
    Invoke-Grid 'E3_final' @('--pop', $f[0], '--gens', $f[1], '--elite', $f[2], '--tour', $f[3], '--cx', $f[4], '--mut', $f[5])
    Invoke-Grid 'E3_base' @('--pop', '80', '--gens', '300', '--elite', '2', '--tour', '3', '--cx', '0.8', '--mut', '0.3', '--random')
}
