#!/usr/bin/env python3
"""Compara configuracoes do self-test pelas mesmas sementes.

    python3 tools/selftest/summary.py <mod>/selftest.jsonl [--labels a,b]

Le uma linha por partida (SelfTest.WriteSummary) e mostra, por rotulo, o
placar e a semana do fim em cada semente, a media e, entre dois rotulos, a
diferenca pareada semente a semente (o que tira a sorte da cidade da conta).

Da autopsia (Autopsy.cs): em que posicao do risco previsto pelo modelo estava
a estacao que estourou, e cada estacao que chegou a meio cronometro de lotacao
(alarme). Posicao 1 = a que o modelo achava mais arriscada; 0 = estacao nova,
sem previsao. Um modelo que enxerga o risco poe os alarmes no topo.

Mesma semente com impressao de mapa diferente = a semente nao pegou, e a
comparacao nao vale.
"""
import argparse
import json
import statistics
import sys
from collections import defaultdict


def mean_sd(v):
    if not v:
        return "-"
    if len(v) == 1:
        return f"{v[0]:.0f}"
    return f"{statistics.mean(v):.0f} ± {statistics.stdev(v):.0f}"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("jsonl")
    ap.add_argument("--labels", default="", help="so estes rotulos, nesta ordem (a,b)")
    a = ap.parse_args()

    runs = []
    with open(a.jsonl, encoding="utf-8") as f:
        for line in f:
            line = line.strip()
            if line:
                runs.append(json.loads(line))
    want = [x for x in a.labels.split(",") if x]
    if want:
        runs = [r for r in runs if r.get("label") in want]
    if not runs:
        print("nenhuma partida")
        return 1

    # a semente pegou? mesma (cidade, semente) tem que dar o mesmo mapa
    maps = defaultdict(set)
    for r in runs:
        maps[(r["city"], r["seed"])].add(r.get("map", ""))
    bad = {k: v for k, v in maps.items() if len(v) > 1}
    for (city, seed), v in bad.items():
        print(f"ATENCAO: {city} semente {seed} deu mapas diferentes: {sorted(v)}")

    by = defaultdict(lambda: defaultdict(list))
    for r in runs:
        by[r.get("label", "")][r["seed"]].append(r)
    labels = want or sorted(by)
    seeds = sorted({r["seed"] for r in runs})

    print(f"{'rotulo':<12} {'semente':>10}  {'placar':>6} {'sem':>3} {'apag':>4} {'ult10':>5}  fim")
    for lb in labels:
        for s in seeds:
            for r in by[lb].get(s, []):
                print(f"{lb:<12} {s:>10}  {r['score']:>6} {r['week']:>3} {r['lines_removed']:>4} "
                      f"{r['lines_removed_last10']:>5}  {r['end']}{over_note(r)}")
    print()
    print(f"{'rotulo':<12} {'partidas':>8}  {'placar':>12} {'semana':>9} {'apagadas':>10}")
    for lb in labels:
        rs = [r for s in seeds for r in by[lb].get(s, [])]
        print(f"{lb:<12} {len(rs):>8}  {mean_sd([r['score'] for r in rs]):>12} "
              f"{mean_sd([r['week'] for r in rs]):>9} {mean_sd([r['lines_removed'] for r in rs]):>10}")

    print()
    print(f"{'rotulo':<12} {'alarmes':>7} {'top3':>6} {'top10%':>7} {'posicao mediana':>16} {'sem previsao':>13}   game over (posicao/estacoes)")
    for lb in labels:
        rs = [r for s in seeds for r in by[lb].get(s, [])]
        ranks, ns = [], []
        for r in rs:
            al = r.get("alarms") or {}
            ranks += al.get("ranks", [])
            ns += al.get("n", [])
        known = [(k, n) for k, n in zip(ranks, ns) if k > 0]
        top3 = sum(1 for k, _ in known if k <= 3)
        top10 = sum(1 for k, n in known if n > 0 and k <= max(1, round(0.1 * n)))
        med = f"{statistics.median(k for k, _ in known):.0f}" if known else "-"
        ov = [f"{r['overflow']['pred_rank']}/{r['overflow']['pred_n']}" for r in rs if r.get("overflow")]
        pct = lambda x: f"{100 * x / len(known):.0f}%" if known else "-"
        print(f"{lb:<12} {len(ranks):>7} {pct(top3):>6} {pct(top10):>7} {med:>16} {len(ranks) - len(known):>13}   {' '.join(ov) or '-'}")

    if len(labels) >= 2:
        base = labels[0]
        for lb in labels[1:]:
            diffs = []
            for s in seeds:
                x, y = by[base].get(s), by[lb].get(s)
                if x and y:
                    diffs.append(statistics.mean(r["score"] for r in y) - statistics.mean(r["score"] for r in x))
            if diffs:
                wins = sum(1 for d in diffs if d > 0)
                print(f"\n{lb} - {base}, pareado por semente: placar {mean_sd(diffs)} "
                      f"({wins} de {len(diffs)} sementes a favor de {lb})")
    return 0


def over_note(r):
    o = r.get("overflow")
    if not o:
        return ""
    return f" @ estacao #{o.get('station')} ({o.get('shape')}, fila {o.get('queue')}/{o.get('cap')})"


if __name__ == "__main__":
    sys.exit(main())
