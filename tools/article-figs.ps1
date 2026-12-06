<#
    Gera os dados das figuras do artigo a partir de entrega/experimentos:
      figs/conv_w5.dat         media (10 sementes) do melhor fitness por geracao, reparo x penalidade
      figs/net_w5_ag.tex       rede do AG (melhor semente, reparo) em TikZ
      figs/net_w5_guloso.tex   rede do guloso em TikZ

        .\tools\article-figs.ps1
#>
param([string]$Week = "5")
$ErrorActionPreference = "Stop"
$ci = [Globalization.CultureInfo]::InvariantCulture
$Repo = Split-Path -Parent $PSScriptRoot
$exp = Join-Path $Repo "entrega\experimentos"
$out = Join-Path $Repo "entrega\artigo\figs"
New-Item -ItemType Directory -Force $out | Out-Null
function N($v, $d = 4) { ([double]$v).ToString("F$d", $ci) }

# ---- convergencia
$series = @{}
foreach ($k in 'repair', 'penalty') {
    $rows = Import-Csv (Join-Path $exp "resultados\w${Week}_${k}_conv.csv")
    $series[$k] = $rows | Group-Object { [int]$_.geracao } | ForEach-Object {
        [pscustomobject]@{ g = [int]$_.Name; m = ($_.Group | ForEach-Object { [double]::Parse($_.melhor, $ci) } | Measure-Object -Average).Average }
    } | Sort-Object g
}
$lines = @("gen repair penalty")
for ($i = 0; $i -lt $series['repair'].Count; $i++) {
    $g = $series['repair'][$i].g
    if ($g % 5 -ne 0 -and $i -ne $series['repair'].Count - 1) { continue }
    $lines += "$g " + (N $series['repair'][$i].m) + " " + (N $series['penalty'][$i].m)
}
[IO.File]::WriteAllText((Join-Path $out "conv_w$Week.dat"), ($lines -join "`n") + "`n")

# ---- redes
$snap = Get-Content (Join-Path $exp "snapshots\london_w${Week}_s1.txt")
$shapes = @(); $st = @(); $water = @()
for ($i = 0; $i -lt $snap.Count; $i++) {
    $t = $snap[$i].Trim() -split '\s+'
    switch ($t[0]) {
        'shapes' { $shapes = $t[2..($t.Count - 1)] }
        'stations' { $n = [int]$t[1]; for ($j = 1; $j -le $n; $j++) { $s = $snap[$i + $j].Trim() -split '\s+'; $st += , @([double]::Parse($s[0], $ci), [double]::Parse($s[1], $ci), [int]$s[2]) } }
        'water' { $n = [int]$t[1]; for ($j = 1; $j -le $n; $j++) { $s = $snap[$i + $j].Trim() -split '\s+'; $water += , @($s | ForEach-Object { [double]::Parse($_, $ci) }) } }
    }
}
$minX = ($st | ForEach-Object { $_[0] } | Measure-Object -Minimum).Minimum - 80; $maxX = ($st | ForEach-Object { $_[0] } | Measure-Object -Maximum).Maximum + 80
$minY = ($st | ForEach-Object { $_[1] } | Measure-Object -Minimum).Minimum - 80; $maxY = ($st | ForEach-Object { $_[1] } | Measure-Object -Maximum).Maximum + 80
$scale = 8.0 / ($maxX - $minX)   # 8 cm de largura
function X($v) { N (($v - $minX) * $scale) 2 }
function Y($v) { N (($v - $minY) * $scale) 2 }
$mark = @{ CIRCLE = 'circle'; SQUARE = 'rectangle'; TRIANGLE = 'regular polygon,regular polygon sides=3,inner sep=1.2pt'; DIAMOND = 'diamond,inner sep=1.4pt';
           STAR = 'star,star points=5,inner sep=1.1pt'; CROSS = 'cross out,draw,thick'; WEDGE = 'isosceles triangle,inner sep=1.2pt'; PENTAGON = 'regular polygon,regular polygon sides=5,inner sep=1.3pt' }
$colors = 'red!80!black', 'blue!80!black', 'green!55!black', 'orange!90!black', 'violet', 'cyan!60!black', 'brown', 'magenta'

function Draw-Net($network, $file) {
    $o = @("% gerado por tools/article-figs.ps1", "\begin{tikzpicture}[st/.style={draw,fill=white,minimum size=4pt,inner sep=1.5pt}]")
    $o += "\clip (0,0) rectangle ($(X $maxX),$(Y $maxY));"
    foreach ($w in $water) { $o += "\draw[cyan!40,line width=2pt] ($(X $w[0]),$(Y $w[1])) -- ($(X $w[2]),$(Y $w[3]));" }
    $li = 0
    foreach ($part in ($network -split '\|')) {
        $part = $part.Trim(); if (-not $part) { continue }
        $ids = ($part -split ':')[1] -split '-' | ForEach-Object { [int]$_ }
        $pts = $ids | ForEach-Object { "($(X $st[$_][0]),$(Y $st[$_][1]))" }
        $o += "\draw[$($colors[$li % $colors.Count]),line width=1.3pt,line join=round] " + ($pts -join ' -- ') + ";"
        $li++
    }
    for ($i = 0; $i -lt $st.Count; $i++) {
        $o += "\node[st,$($mark[$shapes[$st[$i][2]]])] at ($(X $st[$i][0]),$(Y $st[$i][1])) {};"
    }
    $o += "\end{tikzpicture}"
    [IO.File]::WriteAllText((Join-Path $out $file), ($o -join "`n") + "`n")
}
$runs = Import-Csv (Join-Path $exp "resultados\w${Week}_repair.csv")
$bestAg = $runs | Where-Object metodo -eq 'AG' | Sort-Object { [double]::Parse($_.fitness_final, $ci) } | Select-Object -First 1
$greedy = $runs | Where-Object metodo -eq 'guloso'
Draw-Net $bestAg.rede "net_w${Week}_ag.tex"
Draw-Net $greedy.rede "net_w${Week}_guloso.tex"
"figuras em $out (AG semente $($bestAg.semente), F $($bestAg.fitness_final); guloso F $($greedy.fitness_final))"
