#!/usr/bin/env bash
# Roda o self-test em lote: cada configuracao contra as mesmas sementes, para
# separar o efeito da configuracao da sorte da cidade.
#
#   tools/selftest/batch.sh [opcoes] ROTULO[:VAR=valor[,VAR=valor...]] ...
#
# Opcoes:
#   --seeds "11 22 33"   sementes da cidade (default: 11 22 33)
#   --city london        cidade (default: london)
#   --week N             largada avancada (MINIMETROGA_SELFTEST_START_WEEK)
#   --seconds S          teto de tempo real por partida (default: 900)
#   --repeat N           cada (configuracao, semente) N vezes (default: 1)
#   --game-dir DIR       pasta do jogo (default: Steam em ~/.local/share)
#
# Exemplo, peso de mexer 1 x 10 com largada na semana 6:
#
#   tools/selftest/batch.sh --week 6 \
#       peso1:MINIMETROGA_SELFTEST_CHANGE_WEIGHT=1 \
#       peso10:MINIMETROGA_SELFTEST_CHANGE_WEIGHT=10
#
# As partidas alternam configuracao dentro de cada semente. Cada uma acrescenta
# uma linha em <mod>/selftest.jsonl (com o rotulo) e deixa o log em
# <mod>/runs/<rotulo>_s<semente>[_<k>].log. No fim roda summary.py.

set -euo pipefail

REPO="$(cd "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/../.." && pwd -P)"
GAME_DIR="$HOME/.local/share/Steam/steamapps/common/MiniMetro"
SEEDS="11 22 33"
CITY=london
WEEK=0
SECONDS_CAP=900
REPEAT=1
CONFIGS=()

while [ $# -gt 0 ]; do
    case "$1" in
        --seeds) SEEDS="$2"; shift 2 ;;
        --city) CITY="$2"; shift 2 ;;
        --week) WEEK="$2"; shift 2 ;;
        --seconds) SECONDS_CAP="$2"; shift 2 ;;
        --repeat) REPEAT="$2"; shift 2 ;;
        --game-dir) GAME_DIR="$2"; shift 2 ;;
        -h|--help) sed -n '2,25p' "$0"; exit 0 ;;
        *) CONFIGS+=("$1"); shift ;;
    esac
done
[ ${#CONFIGS[@]} -gt 0 ] || CONFIGS=("padrao")

MOD_DIR="$GAME_DIR/MiniMetroGA"
[ -x "$MOD_DIR/run.sh" ] || { echo "sem $MOD_DIR/run.sh (rode ./build.sh)" >&2; exit 1; }
mkdir -p "$MOD_DIR/runs"

LAUNCH=("$MOD_DIR/run.sh")
# NixOS: o executavel da Steam precisa do ambiente FHS
if command -v steam-run >/dev/null 2>&1; then LAUNCH=(steam-run "$MOD_DIR/run.sh"); fi

labels=()
for cfg in "${CONFIGS[@]}"; do labels+=("${cfg%%:*}"); done

run_one() {
    local cfg="$1" seed="$2" k="$3"
    local label="${cfg%%:*}" vars=""
    [ "$cfg" != "$label" ] && vars="${cfg#*:}"
    local env_args=(
        MINIMETROGA_SELFTEST="$CITY"
        MINIMETROGA_SELFTEST_SEED="$seed"
        MINIMETROGA_SELFTEST_LABEL="$label"
        MINIMETROGA_SELFTEST_SECONDS="$SECONDS_CAP"
        MINIMETROGA_SELFTEST_QUIT=1
    )
    [ "$WEEK" != "0" ] && env_args+=(MINIMETROGA_SELFTEST_START_WEEK="$WEEK")
    if [ -n "$vars" ]; then
        IFS=',' read -r -a extra <<< "$vars"
        env_args+=("${extra[@]}")
    fi
    local name="${label}_s${seed}"
    [ "$REPEAT" -gt 1 ] && name="${name}_${k}"
    echo "== $name  ${vars:-(padrao)}"
    rm -f "$MOD_DIR/MiniMetroGA.log"
    # teto: a partida + abrir o jogo + a largada avancada
    if ! env "${env_args[@]}" timeout --kill-after=20 $((SECONDS_CAP + 240)) "${LAUNCH[@]}" >/dev/null 2>&1; then
        echo "   (o jogo saiu com erro ou estourou o tempo)"
    fi
    cp -f "$MOD_DIR/MiniMetroGA.log" "$MOD_DIR/runs/$name.log" 2>/dev/null || true
    grep -h "SELFTEST FIM\|SELFTEST FALHOU" "$MOD_DIR/runs/$name.log" 2>/dev/null | sed 's/^/   /' || true
}

for seed in $SEEDS; do
    for ((k = 1; k <= REPEAT; k++)); do
        for cfg in "${CONFIGS[@]}"; do
            run_one "$cfg" "$seed" "$k"
        done
    done
done

python3 "$REPO/tools/selftest/summary.py" "$MOD_DIR/selftest.jsonl" --labels "$(IFS=,; echo "${labels[*]}")"
