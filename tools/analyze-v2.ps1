<#
    Resume os CSVs de entrega/experimentos/resultados/v2 (experiments-v2.ps1):
    imprime as tabelas e grava os dados das figuras/tabelas do artigo em
    entrega/artigo/figs/ (v2_*.dat, v2_*.tex).

        .\tools\analyze-v2.ps1
#>
$ErrorActionPreference = 'Stop'
$ci = [Globalization.CultureInfo]::InvariantCulture
$Repo = Split-Path -Parent $PSScriptRoot
$res = Join-Path $Repo 'entrega\experimentos\resultados\v2'
$figs = Join-Path $Repo 'entrega\artigo\figs'
function D($s) { [double]::Parse($s, $ci) }
function N($v, $d = 4) { ([double]$v).ToString("F$d", $ci) }
function Comma($v, $d = 4) { (N $v $d).Replace('.', '{,}') }
function Week($p) { [int]($p -replace '.*_w(\d+)_.*', '$1') }
function Stats($vals) {
    $v = @($vals | Sort-Object); $n = $v.Count
    $m = ($v | Measure-Object -Average).Average
    $sd = if ($n -gt 1) { [math]::Sqrt((($v | ForEach-Object { ($_ - $m) * ($_ - $m) }) | Measure-Object -Sum).Sum / ($n - 1)) } else { 0 }
    $med = if ($n % 2) { $v[[int][math]::Floor($n / 2)] } else { ($v[$n / 2 - 1] + $v[$n / 2]) / 2 }
    [pscustomobject]@{ n = $n; mean = $m; sd = $sd; med = $med; min = $v[0]; max = $v[-1] }
}

# Mann-Whitney U bilateral, aproximacao normal com correcao de empates
function MannWhitney($a, $b) {
    $all = @(); foreach ($x in $a) { $all += , @($x, 0) }; foreach ($x in $b) { $all += , @($x, 1) }
    $all = $all | Sort-Object { $_[0] }
    $n = $all.Count; $ranks = New-Object double[] $n; $i = 0; $tie = 0.0
    while ($i -lt $n) {
        $j = $i; while ($j + 1 -lt $n -and $all[$j + 1][0] -eq $all[$i][0]) { $j++ }
        $r = ($i + $j) / 2.0 + 1; for ($k = $i; $k -le $j; $k++) { $ranks[$k] = $r }
        $t = $j - $i + 1; $tie += $t * $t * $t - $t; $i = $j + 1
    }
    $n1 = @($a).Count; $n2 = @($b).Count; $r1 = 0.0
    for ($k = 0; $k -lt $n; $k++) { if ($all[$k][1] -eq 0) { $r1 += $ranks[$k] } }
    $u1 = $r1 - $n1 * ($n1 + 1) / 2.0
    $mu = $n1 * $n2 / 2.0
    $sigma = [math]::Sqrt($n1 * $n2 / 12.0 * (($n + 1) - $tie / ($n * ($n - 1))))
    if ($sigma -eq 0) { return 1.0 }
    $z = ($u1 - $mu) / $sigma
    # p bilateral pela normal (erf de Abramowitz-Stegun 7.1.26)
    $x = [math]::Abs($z) / [math]::Sqrt(2); $t = 1 / (1 + 0.3275911 * $x)
    $erf = 1 - (((((1.061405429 * $t - 1.453152027) * $t) + 1.421413741) * $t - 0.284496736) * $t + 0.254829592) * $t * [math]::Exp(-$x * $x)
    return [math]::Max(0.0, 1 - $erf)
}
function P($p) { if ($p -lt 0.001) { '$<$0{,}001' } else { Comma $p 3 } }

# ------------------------------------------------------------------ E1
$e1f = Join-Path $res 'E1_populacao.csv'
if (Test-Path $e1f) {
    $e1 = Import-Csv $e1f
    $gens = 0, 50, 100, 300, 1000, 2000, 3000
    Write-Host "`n== E1: melhor fitness medio (20 sementes) por populacao e geracao"
    $tab = @()
    foreach ($w in 3, 5, 8) {
        foreach ($g in ($e1 | Where-Object { (Week $_.problema) -eq $w } | Group-Object { [int]$_.populacao } | Sort-Object { [int]$_.Name })) {
            $row = [ordered]@{ semana = $w; pop = [int]$g.Name }
            foreach ($gg in $gens) { $row["g$gg"] = (Stats ($g.Group | ForEach-Object { D $_."f_g$gg" })).mean }
            $s = Stats ($g.Group | ForEach-Object { D $_.fitness_final })
            $row.sd = $s.sd; $row.min = $s.min
            $row.tempo = ($g.Group | ForEach-Object { D $_.tempo_ms } | Measure-Object -Average).Average / 1000
            $row.evals = ($g.Group | ForEach-Object { D $_.avaliacoes } | Measure-Object -Average).Average
            $row.gerMelhor = ($g.Group | ForEach-Object { D $_.ger_melhor } | Measure-Object -Average).Average
            $tab += [pscustomobject]$row
        }
    }
    $tab | Format-Table semana, pop, @{n = 'g100'; e = { N $_.g100 } }, @{n = 'g300'; e = { N $_.g300 } }, @{n = 'g1000'; e = { N $_.g1000 } },
        @{n = 'g3000'; e = { N $_.g3000 } }, @{n = 'dp'; e = { N $_.sd } }, @{n = 'min'; e = { N $_.min } }, @{n = 'ger_melhor'; e = { N $_.gerMelhor 0 } },
        @{n = 't_s'; e = { N $_.tempo 1 } } -AutoSize | Out-String -Width 200 | Write-Host

    # curva por geracao (uma serie por populacao) para cada semana
    foreach ($w in 3, 5, 8) {
        $lines = @('gen ' + (($tab | Where-Object semana -eq $w | ForEach-Object { "p$($_.pop)" }) -join ' '))
        foreach ($gg in $gens) {
            if ($gg -eq 0) { continue }
            $lines += "$gg " + (($tab | Where-Object semana -eq $w | ForEach-Object { N $_."g$gg" }) -join ' ')
        }
        [IO.File]::WriteAllText((Join-Path $figs "v2_pop_w$w.dat"), ($lines -join "`n") + "`n")
    }

    # tabela: fitness medio em G=300 e G=3000 e tempo, por semana e populacao
    $t = @('% gerado por tools/analyze-v2.ps1')
    foreach ($w in 3, 5, 8) {
        $first = $true
        foreach ($r in ($tab | Where-Object semana -eq $w)) {
            $lab = if ($first) { "\multirow{$(@($tab | Where-Object semana -eq $w).Count)}{*}{$w}" } else { '' }; $first = $false
            $t += "$lab & $($r.pop) & $(Comma $r.g300) & $(Comma $r.g1000) & $(Comma $r.g3000) & $(Comma $r.min) \\"
        }
        if ($w -ne 8) { $t += '\midrule' }
    }
    [IO.File]::WriteAllText((Join-Path $figs 'v2_pop_tab.tex'), ($t -join "`n") + "`n")
}

# ------------------------------------------------------------------ E2
$factors = [ordered]@{ elite = 'elitismo_n'; tour = 'torneio'; cx = 'crossover'; mut = 'mutacao' }
$names = @{ elite = 'Elitismo $E$'; tour = 'Torneio $k$'; cx = 'Cruzamento $p_c$'; mut = 'Muta\c{c}\~ao $p_m$' }
$e2tab = @('% gerado por tools/analyze-v2.ps1')
foreach ($k in $factors.Keys) {
    $f = Join-Path $res "E2_$k.csv"
    if (-not (Test-Path $f)) { continue }
    $rows = Import-Csv $f
    Write-Host "`n== E2 ($k): media (dp) do fitness final, pop 200, 1000 geracoes"
    $levels = $rows | Group-Object $factors[$k] | Sort-Object { D $_.Name }
    $first = $true
    foreach ($l in $levels) {
        $cells = @(); $txt = "  $($k)=$($l.Name)"
        foreach ($w in 3, 5, 8) {
            $s = Stats ($l.Group | Where-Object { (Week $_.problema) -eq $w } | ForEach-Object { D $_.fitness_final })
            $cells += "$(Comma $s.mean) $(if ($s.sd -lt 0.00005) { '' } else { '\,{\scriptsize$\pm$' + (Comma $s.sd 4) + '}' })"
            $txt += "   w$($w): $(N $s.mean) ± $(N $s.sd)"
        }
        Write-Host $txt
        $lab = if ($first) { "\multirow{$(@($levels).Count)}{*}{$($names[$k])}" } else { '' }; $first = $false
        $val = if ($k -eq 'cx' -or $k -eq 'mut') { Comma (D $l.Name) 2 } else { $l.Name }
        $e2tab += "$lab & $val & " + ($cells -join ' & ') + ' \\'
    }
    if ($k -ne 'mut') { $e2tab += '\midrule' }
}
[IO.File]::WriteAllText((Join-Path $figs 'v2_ofat_tab.tex'), ($e2tab -join "`n") + "`n")

# ------------------------------------------------------------------ E2b
$f = Join-Path $res 'E2b_elitismo_pop.csv'
if (Test-Path $f) {
    $rows = Import-Csv $f
    Write-Host "`n== E2b: elitismo (fracao) x populacao, media do fitness final"
    $dat = @('elite p100w3 p500w3 p100w5 p500w5 p100w8 p500w8')
    foreach ($el in ($rows | Group-Object elitismo | Sort-Object { D ($_.Name.TrimEnd('%')) })) {
        $line = (D $el.Name.TrimEnd('%')).ToString($ci); $txt = "  elite $($el.Name):"
        foreach ($w in 3, 5, 8) {
            foreach ($pop in 100, 500) {
                $s = Stats ($el.Group | Where-Object { (Week $_.problema) -eq $w -and [int]$_.populacao -eq $pop } | ForEach-Object { D $_.fitness_final })
                $line += ' ' + (N $s.mean); $txt += "  w$w/p$($pop) $(N $s.mean)"
            }
        }
        $dat += $line; Write-Host $txt
    }
    [IO.File]::WriteAllText((Join-Path $figs 'v2_elite.dat'), ($dat -join "`n") + "`n")
}

# ------------------------------------------------------------------ E1 x configuracao original
# original: pop 80, 300 geracoes, elitismo 2 (resultados/wN_repair.csv, 10 sementes)
if (Test-Path $e1f) {
    Write-Host "`n== Configuracao grande (E1, pop 2000, 3000 geracoes) x original (pop 80, 300 geracoes)"
    $t = @('% gerado por tools/analyze-v2.ps1')
    foreach ($w in 3, 5, 8) {
        $old = Import-Csv (Join-Path $Repo "entrega\experimentos\resultados\w${w}_repair.csv")
        $gr = D ($old | Where-Object metodo -eq 'guloso').fitness_final
        $aO = @($old | Where-Object metodo -eq 'AG' | ForEach-Object { D $_.fitness_final })
        $aB = @($e1 | Where-Object { (Week $_.problema) -eq $w -and [int]$_.populacao -eq 2000 } | ForEach-Object { D $_.fitness_final })
        $sO = Stats $aO; $sB = Stats $aB; $p = MannWhitney $aB $aO
        $red = 100 * (1 - $sB.mean / $sO.mean); $redG = 100 * (1 - $sB.mean / $gr)
        Write-Host ("  w{0}: guloso {1} | original {2}±{3} (min {4}) | grande {5}±{6} (min {7}) | -{8}% vs original, -{9}% vs guloso | p={10}" -f $w,
            (N $gr), (N $sO.mean), (N $sO.sd), (N $sO.min), (N $sB.mean), (N $sB.sd), (N $sB.min), (N $red 1), (N $redG 1), (N $p 6))
        $t += "$w & $(Comma $gr) & $(Comma $sO.mean)\,{\scriptsize`$\pm`$$(Comma $sO.sd)} & $(Comma $sB.mean)\,{\scriptsize`$\pm`$$(Comma $sB.sd)} & $(Comma $sB.min) & $(Comma $red 1)\% & $(P $p) \\"
    }
    }

# ------------------------------------------------------------------ E3
# ajustada (E3_final) x base (E3_base, com busca aleatoria de mesmo orcamento) x guloso
$ff = Join-Path $res 'E3_final.csv'; $fb = Join-Path $res 'E3_base.csv'
if ((Test-Path $ff) -and (Test-Path $fb)) {
    $fin = Import-Csv $ff; $bas = Import-Csv $fb
    Write-Host "`n== E3: ajustada x base x aleatoria x guloso (20 sementes)"
    $t = @('% gerado por tools/analyze-v2.ps1')
    foreach ($w in 3, 5, 8) {
        $gr = D (Import-Csv (Join-Path $Repo "entrega\experimentos\resultados\w${w}_repair.csv") | Where-Object metodo -eq 'guloso').fitness_final
        $sel = { param($rows, $m) @($rows | Where-Object { (Week $_.problema) -eq $w -and $_.metodo -eq $m } | ForEach-Object { D $_.fitness_final }) }
        $aF = & $sel $fin 'AG'; $aB = & $sel $bas 'AG'; $rB = & $sel $bas 'aleatoria'
        $sF = Stats $aF; $sB = Stats $aB; $sR = Stats $rB
        $p = MannWhitney $aF $aB; $pr = MannWhitney $aB $rB
        $ev = ($fin | Where-Object { (Week $_.problema) -eq $w -and $_.metodo -eq 'AG' } | ForEach-Object { D $_.avaliacoes } | Measure-Object -Average).Average
        Write-Host ("  w{0}: guloso {1} | aleat {2}±{3} | base {4}±{5} (min {6}) p(base<aleat)={7} | ajustada {8}±{9} (min {10}) p(aj<base)={11} | -{12}% vs base | {13:N0} aval." -f $w,
            (N $gr), (N $sR.mean), (N $sR.sd), (N $sB.mean), (N $sB.sd), (N $sB.min), (N $pr 6), (N $sF.mean), (N $sF.sd), (N $sF.min), (N $p 6), (N (100 * (1 - $sF.mean / $sB.mean)) 1), $ev)
        $t += "$w & $(Comma $gr) & $(Comma $sR.mean) & $(Comma $sB.mean)\,{\scriptsize`$\pm`$$(Comma $sB.sd)} & $(Comma $sF.mean)\,{\scriptsize`$\pm`$$(Comma $sF.sd)} & $(Comma $sF.min) & $(P $p) \\"
    }
    [IO.File]::WriteAllText((Join-Path $figs 'v2_final_tab.tex'), ($t -join "`n") + "`n")
}