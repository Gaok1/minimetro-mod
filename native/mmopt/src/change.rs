//! Quanto custa sair da rede atual para a do genoma.
//!
//! O Applier (`Core/Applier.cs`) mexe na rede como um jogador mexeria, e cada
//! tipo de mexida tem um preco diferente na partida:
//!   - linha IGUAL (mesmas paradas, a menos de sentido e de rotacao do loop):
//!     fica como esta, os trens nem percebem;
//!   - linha que so GANHA estacoes (a atual e subsequencia da nova, mesmo tipo
//!     de linha): o Applier estica a ponta pelo terminal e encaixa no meio
//!     arrastando o trecho, com os trens rodando. Custo quase zero. Menos
//!     quando o trecho arrastado cruza agua e um trecho novo tambem: sem
//!     travessia livre na hora o jogo recusa o gesto e o Applier redesenha a
//!     linha (Londres, 2026-09-25, 0 livres, duas rodadas). Essa edicao conta
//!     como desmontar (`temp_crossings`);
//!   - qualquer outra mudanca: a linha e desmontada (`Line.Mothball`, como o
//!     jogador apagando: os trens terminam o trecho e DESEMBARCAM todo mundo na
//!     proxima estacao) e montada de novo. Quem estava a bordo volta para a
//!     fila, e a linha nova comeca com os trens num lugar so;
//!   - trem tirado de uma linha que fica: desembarca todo mundo na proxima
//!     estacao antes de ir para a outra.
//!
//! O custo vem em passageiro-segundo (quanta espera a mais a mexida gera) e
//! entra no fitness dividido pelo horizonte, na mesma unidade do custo de
//! viagem (passageiros em transito, em media). Sem isso o AG trocava a rede
//! inteira por 1% de ganho a cada rodada. As regras de casamento aqui e no
//! Applier tem que ser as mesmas.
//!
//! Linha desmontada tem ainda o transitorio (`transient`), na moeda do game
//! over: o cronometro de lotacao que as estacoes dela gastam ate a linha nova
//! ter trem. So o passageiro-segundo nao bastava: desmontar custava ~8 no
//! fitness, contra redes de 300 a 12.000, e no fim de jogo o AG redesenhava 2
//! a 3 linhas por rodada ate uma estacao estourar no meio do buraco
//! (autopsia do self-test, 2026-09-27).

use crate::ctx::Ctx;
use crate::genome::Route;
use crate::problem::CurrentRoute;

/// Linha desmontada e montada de novo: os trens recomecam de um ponto so e as
/// estacoes da ponta esperam ate um ciclo a mais.
pub const LINE_REBUILD: f64 = 300.0;
/// Cada passageiro desembarcado espera de novo (meio headway + reembarque).
pub const PER_DUMPED: f64 = 25.0;
/// Trem tirado de uma linha que fica (fora os passageiros dele).
pub const TRAIN_MOVED: f64 = 60.0;
/// Estacao encaixada numa linha existente (o trecho muda com os trens rodando).
pub const PER_INSERT: f64 = 20.0;
/// Trem de loop que muda de sentido.
pub const TRAIN_REVERSED: f64 = 10.0;
/// Segundos de jogo ate o trem de uma linha desmontada terminar o trecho,
/// voltar ao estoque e ser posto na linha nova (o Applier registra 2,5 a 5 s
/// reais, em velocidade 2x).
pub const TRAIN_RETURN_S: f64 = 8.0;
/// Excesso liquido que a estacao aguenta sem trem parado nela
/// (StationTimer: 45 s + 2 s de carencia).
pub const TIMER_S: f64 = 47.0;
/// Gastar o cronometro inteiro de uma estacao folgada vale isto vezes o peso
/// de estacao lotada (station_load_weight), antes do agravante de estar perto
/// do fim.
pub const TRANSIENT_K: f64 = 2.0;

#[derive(Clone, Copy, Debug, Default)]
pub struct ChangeCost {
    /// passageiro-segundos
    pub pax_s: f64,
    pub rebuilt: u32,
    pub edited: u32,
    pub inserted: u32,
    pub moved_trains: u32,
    /// transitorio das linhas desmontadas, ja na unidade do fitness
    pub transient: f64,
}

/// Buffers de `change_cost`, reaproveitados entre avaliacoes.
#[derive(Default)]
pub struct ChangeScratch {
    matched: Vec<Option<(usize, bool)>>,
    taken: Vec<bool>,
    /// linhas atuais em cada estacao / quantas delas sao desmontadas
    served: Vec<u8>,
    removed: Vec<u8>,
    /// segundos ate o primeiro trem de linha nova passar (inf = nenhuma)
    gap: Vec<f32>,
    /// chance de um trem desmontado desembarcar ali, e quantos desembarca
    hit_p: Vec<f32>,
    hit_load: Vec<f32>,
}

/// Como a rota `g` sai da rota atual `c` sem desmontar: `Some((inseridas,
/// mesmo_sentido))` se `c` e subsequencia de `g` (linha aberta: na ordem ou ao
/// contrario; loop: ciclica, nos dois sentidos) e as duas sao do mesmo tipo.
/// `None` = so desmontando.
pub fn relation(c: &[u16], c_loop: bool, g: &[u16], g_loop: bool) -> Option<(usize, bool)> {
    if c.len() < 2 || g.len() < c.len() || c_loop != g_loop {
        return None;
    }
    let ins = g.len() - c.len();
    if !c_loop {
        if is_subseq(c, g.iter().copied()) {
            return Some((ins, true));
        }
        if is_subseq(c, g.iter().rev().copied()) {
            return Some((ins, false));
        }
        return None;
    }
    // loop: comeca onde a primeira parada da atual esta na nova e da uma volta
    let start = g.iter().position(|&s| s == c[0])?;
    let m = g.len();
    let fwd = (0..m).map(|k| g[(start + k) % m]);
    if is_subseq(c, fwd) {
        return Some((ins, true));
    }
    let bwd = (0..m).map(|k| g[(start + m - k) % m]);
    if is_subseq(c, bwd) {
        return Some((ins, false));
    }
    None
}

fn is_subseq(c: &[u16], g: impl Iterator<Item = u16>) -> bool {
    let mut i = 0;
    for s in g {
        if i < c.len() && c[i] == s {
            i += 1;
        }
    }
    i == c.len()
}

/// Casamento guloso atual -> genoma, igual ao do Applier: as linhas atuais,
/// da maior para a menor, pegam a rota do genoma ainda livre que as contem com
/// menos estacoes inseridas (igual primeiro). Devolve, por linha atual, o
/// indice da rota casada e o sentido.
pub fn match_routes(current: &[CurrentRoute], routes: &[Route], out: &mut Vec<Option<(usize, bool)>>) {
    out.clear();
    out.resize(current.len(), None);
    let mut order: Vec<usize> = (0..current.len()).collect();
    order.sort_by(|&a, &b| current[b].stops.len().cmp(&current[a].stops.len()).then(a.cmp(&b)));
    let mut taken = vec![false; routes.len()];
    for ci in order {
        let c = &current[ci];
        let mut best: Option<(usize, usize, bool)> = None;
        for (gi, g) in routes.iter().enumerate() {
            if taken[gi] || g.locos == 0 {
                continue;
            }
            if let Some((ins, same)) = relation(&c.stops, c.looped && c.stops.len() >= 3, &g.stops, g.looped && g.stops.len() >= 3) {
                if best.map_or(true, |b| ins < b.1) {
                    best = Some((gi, ins, same));
                }
            }
        }
        if let Some((gi, _, same)) = best {
            taken[gi] = true;
            out[ci] = Some((gi, same));
        }
    }
}

pub fn change_cost(ctx: &Ctx, routes: &[Route], s: &mut ChangeScratch) -> ChangeCost {
    let cur = &ctx.p.current;
    let mut cc = ChangeCost::default();
    if cur.is_empty() {
        return cc;
    }
    match_routes(cur, routes, &mut s.matched);
    // Travessias livres quando o Applier comeca a editar: ele desmonta antes,
    // e Line.Mothball devolve a travessia na hora (Link.State = MOTHBALLED);
    // as das linhas que ficam continuam em uso.
    let mut free = ctx.p.budget.crossings as i32;
    for (ci, c) in cur.iter().enumerate() {
        if s.matched[ci].is_some() {
            free -= water_links(ctx, &c.stops, is_loop(c)) as i32;
        }
    }
    for (ci, c) in cur.iter().enumerate() {
        let onboard = c.onboard as f64;
        if let Some((gi, same)) = s.matched[ci] {
            let g = &routes[gi];
            if g.stops.len() > c.stops.len() {
                let (need, freed) = temp_crossings(ctx, &c.stops, is_loop(c), &g.stops, same);
                if need as i32 > free {
                    // o jogo recusa o gesto e o Applier redesenha
                    s.matched[ci] = None;
                    free += water_links(ctx, &c.stops, is_loop(c)) as i32;
                } else {
                    free += freed as i32 - need as i32;
                }
            }
        }
        let Some((gi, same)) = s.matched[ci] else {
            cc.rebuilt += 1;
            cc.pax_s += LINE_REBUILD + PER_DUMPED * onboard;
            continue;
        };
        let g = &routes[gi];
        let ins = g.stops.len() - c.stops.len();
        if ins > 0 {
            cc.edited += 1;
            cc.inserted += ins as u32;
            cc.pax_s += PER_INSERT * ins as f64;
        }
        // frota: trem que sai desembarca a parte dele de quem esta a bordo
        let locos = c.locos.max(1) as f64;
        let out = c.locos.saturating_sub(g.locos) as f64;
        if out > 0.0 {
            cc.moved_trains += out as u32;
            cc.pax_s += out * (TRAIN_MOVED + PER_DUMPED * onboard / locos);
        }
        if c.looped && g.looped {
            // trens no sentido da rota atual, antes e depois
            let fwd_now = c.locos.saturating_sub(c.rev) as i32;
            let g_fwd = g.locos.saturating_sub(g.rev.min(g.locos)) as i32;
            let fwd_new = if same { g_fwd } else { g.locos as i32 - g_fwd };
            let kept = c.locos.min(g.locos) as i32;
            let flips = (fwd_now.min(kept) - fwd_new).abs().min(kept);
            cc.pax_s += TRAIN_REVERSED * flips as f64;
        }
    }
    let w = ctx.cfg.transient_weight as f64;
    if cc.rebuilt > 0 && w > 0.0 {
        cc.transient = w * transient(ctx, routes, s);
    }
    cc
}

/// Cronometro de lotacao que as linhas desmontadas gastam. Enquanto a frota
/// volta do deposito e os trens novos chegam (meio headway: o jogo poe cada
/// trem num trecho sorteado), as estacoes da linha desmontada ficam sem o
/// servico dela. Cada trem dela desembarca todo mundo na proxima estacao, e
/// quem nasce precisando dela espera. Acima da capacidade e sem trem, o
/// StationTimer do jogo corre (vault/Dossie, 4.2). O custo e a fracao do
/// cronometro gasta, mais cara quanto mais perto do fim a estacao ja esta.
/// Estacao que a rede nova nao atende fica de fora: isso o regime cobra.
fn transient(ctx: &Ctx, routes: &[Route], s: &mut ChangeScratch) -> f64 {
    let n = ctx.n();
    let na = ctx.na();
    let cur = &ctx.p.current;
    s.served.clear();
    s.served.resize(n, 0);
    s.removed.clear();
    s.removed.resize(n, 0);
    s.gap.clear();
    s.gap.resize(n, f32::INFINITY);
    s.hit_p.clear();
    s.hit_p.resize(n, 0.0);
    s.hit_load.clear();
    s.hit_load.resize(n, 0.0);
    s.taken.clear();
    s.taken.resize(routes.len(), false);
    for &(gi, _) in s.matched.iter().flatten() {
        s.taken[gi] = true;
    }
    for (ci, c) in cur.iter().enumerate() {
        let gone = s.matched[ci].is_none();
        let m = c.stops.len().max(1) as f32;
        let locos = c.locos.max(1) as f32;
        for &x in &c.stops {
            let x = x as usize;
            s.served[x] = s.served[x].saturating_add(1);
            if gone {
                s.removed[x] = s.removed[x].saturating_add(1);
                s.hit_p[x] = (s.hit_p[x] + locos / m).min(1.0);
                s.hit_load[x] = s.hit_load[x].max(c.onboard as f32 / locos);
            }
        }
    }
    for (gi, g) in routes.iter().enumerate() {
        if s.taken[gi] || g.locos == 0 || g.stops.len() < 2 {
            continue;
        }
        let wait = (TRAIN_RETURN_S + 0.5 * headway(ctx, g)) as f32;
        for &x in &g.stops {
            let x = x as usize;
            if wait < s.gap[x] {
                s.gap[x] = wait;
            }
        }
    }

    let s_count = ctx.shapes();
    let rate0 = &ctx.scenarios[0].rate;
    let mut spent = 0f64;
    for x in 0..na {
        if s.removed[x] == 0 || !s.gap[x].is_finite() {
            continue;
        }
        let st = &ctx.p.stations[x];
        let cap = st.capacity.max(1) as f64;
        let queue: f64 = st.waiting.iter().map(|&(_, c)| c as f64).sum();
        // so quem precisa da linha desmontada fica sem trem
        let share = s.removed[x] as f64 / s.served[x].max(1) as f64;
        let spawn: f64 = rate0[x * s_count..(x + 1) * s_count].iter().map(|&r| r as f64).sum();
        let rate = share * spawn;
        let gap = s.gap[x] as f64;
        let above = |q0: f64| -> f64 {
            // acima da capacidade = mais que cap
            let t_cross = if q0 > cap {
                0.0
            } else if rate > 0.0 {
                (cap + 1.0 - q0) / rate
            } else {
                f64::INFINITY
            };
            (gap - t_cross).max(0.0)
        };
        let p = s.hit_p[x] as f64;
        let t = p * above(queue + s.hit_load[x] as f64) + (1.0 - p) * above(queue);
        if t <= 0.0 {
            continue;
        }
        let dtau = t / TIMER_S;
        let tau = (st.timer as f64).clamp(0.0, 1.0) + dtau;
        spent += dtau / (1.0 - tau).max(0.05);
    }
    spent * TRANSIENT_K * ctx.cfg.station_load_weight as f64
}

fn is_loop(c: &CurrentRoute) -> bool {
    c.looped && c.stops.len() >= 3
}

/// Trechos da rota que precisam de travessia.
fn water_links(ctx: &Ctx, stops: &[u16], looped: bool) -> u32 {
    let m = stops.len();
    if m < 2 {
        return 0;
    }
    let links = if looped { m } else { m - 1 };
    (0..links).filter(|&k| ctx.d.w(stops[k] as usize, stops[(k + 1) % m] as usize)).count() as u32
}

/// Travessias que as edicoes por gesto de `c` para `g` precisam livres na
/// hora, e quantas devolvem. Encaixar estacao num trecho que cruza agua, com
/// um trecho novo tambem cruzando, foi recusado com 0 livres (Londres,
/// 2026-09-25), embora o link antigo devolva a travessia logo no comeco do
/// arrasto (LineBuilder.HandleLinkTouchBegan: IsPendingMothball = true). O
/// que falta deve ser a travessia do trecho novo enquanto o dedo anda; a
/// regra aqui e a observada: cada trecho novo que cruza precisa de uma livre
/// antes do gesto, e o trecho antigo devolve a dele depois. Esticar a ponta
/// nao entra: nao ha link antigo, e o total da rede nova ja cabe no estoque.
/// `same` e o sentido de `relation`. Devolve (precisa, devolve).
fn temp_crossings(ctx: &Ctx, c: &[u16], c_loop: bool, g: &[u16], same: bool) -> (u32, u32) {
    let m = g.len();
    if c.len() < 2 || m <= c.len() {
        return (0, 0);
    }
    // g percorrida na orientacao de c (loop: a partir de c[0])
    let start = if c_loop { g.iter().position(|&x| x == c[0]).unwrap_or(0) } else { 0 };
    let at = |k: usize| -> u16 {
        let i = match (c_loop, same) {
            (false, true) => k,
            (false, false) => m - 1 - k,
            (true, true) => (start + k) % m,
            (true, false) => (start + m - k) % m,
        };
        g[i]
    };
    let w = |a: u16, b: u16| ctx.d.w(a as usize, b as usize);
    let mut need = 0u32;
    let mut freed = 0u32;
    let mut next = 0usize;
    let mut last_k = 0usize;
    let mut chain = 0u32;
    for k in 0..m {
        let x = at(k);
        if k > 0 && w(at(k - 1), x) {
            chain += 1;
        }
        if next < c.len() && x == c[next] {
            if next > 0 && k - last_k > 1 && w(c[next - 1], c[next]) {
                need += chain;
                freed += 1;
            }
            chain = 0;
            last_k = k;
            next += 1;
        }
    }
    if c_loop && next == c.len() && last_k < m - 1 {
        // trecho que fecha o loop: da ultima parada de c de volta a c[0]
        if w(at(m - 1), at(0)) {
            chain += 1;
        }
        if w(c[c.len() - 1], c[0]) {
            need += chain;
            freed += 1;
        }
    }
    (need, freed)
}

/// Headway de uma rota pela conta grossa do avaliador (trecho, frenagem e
/// um pulso por parada; o primeiro passe de `update_timing`).
fn headway(ctx: &Ctx, g: &Route) -> f64 {
    let m = g.stops.len();
    let looped = g.looped && m >= 3;
    let links = if looped { m } else { m - 1 };
    let mut run = 0f64;
    for k in 0..links {
        run += ctx.d.d(g.stops[k] as usize, g.stops[(k + 1) % m] as usize) as f64;
    }
    run /= ctx.speed.max(1.0) as f64;
    let stop = (ctx.d.stop_loss + ctx.p.params.pulse.max(0.05)) as f64;
    let cycle = if looped { run } else { 2.0 * run } + m as f64 * stop;
    cycle / g.locos.max(1) as f64
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn open_line_extension_and_insertion() {
        let c = [1u16, 2, 3];
        assert_eq!(relation(&c, false, &[1, 2, 3], false), Some((0, true)));
        assert_eq!(relation(&c, false, &[3, 2, 1], false), Some((0, false)));
        assert_eq!(relation(&c, false, &[0, 1, 5, 2, 3, 4], false), Some((3, true)));
        assert_eq!(relation(&c, false, &[4, 3, 2, 1], false), Some((1, false)));
        // ordem trocada: so desmontando
        assert_eq!(relation(&c, false, &[1, 3, 2], false), None);
        // estacao tirada: so desmontando
        assert_eq!(relation(&c, false, &[1, 3], false), None);
        // virar loop: desmonta
        assert_eq!(relation(&c, false, &[1, 2, 3], true), None);
    }

    #[test]
    fn temp_crossing_only_for_wet_segment_insertions() {
        use crate::config::Config;
        use crate::geom::{Seg, V2};
        use crate::problem::{Problem, Station};
        // rio vertical em x = 100
        let pos = [(0.0, 0.0), (200.0, 0.0), (40.0, 50.0), (170.0, 50.0), (300.0, 0.0)];
        let mut p = Problem::default();
        for &(x, y) in &pos {
            p.stations.push(Station { pos: V2::new(x, y), capacity: 6, ..Default::default() });
        }
        p.hull = vec![Seg::new(V2::new(100.0, -500.0), V2::new(100.0, 500.0))];
        p.na = pos.len();
        let ctx = Ctx::new(p, Config::default());
        assert!(ctx.d.w(0, 1) && ctx.d.w(2, 3) && ctx.d.w(0, 3) && ctx.d.w(4, 0) && ctx.d.w(4, 2));
        assert!(!ctx.d.w(3, 1) && !ctx.d.w(0, 2) && !ctx.d.w(1, 4));
        // 0-1 (molhado) vira 0-3-1: o trecho novo 0-3 cruza
        assert_eq!(temp_crossings(&ctx, &[0, 1], false, &[0, 3, 1], true), (1, 1));
        // ao contrario, mesma conta
        assert_eq!(temp_crossings(&ctx, &[0, 1], false, &[1, 3, 0], false), (1, 1));
        // 0-1 vira 0-2-3-1: so 2-3 cruza
        assert_eq!(temp_crossings(&ctx, &[0, 1], false, &[0, 2, 3, 1], true), (1, 1));
        // esticar a ponta (1-4, seco, e 4 no fim) nao precisa de nada
        assert_eq!(temp_crossings(&ctx, &[0, 1], false, &[0, 1, 4], true), (0, 0));
        // trecho seco 1-4 ganhando uma estacao: nada
        assert_eq!(temp_crossings(&ctx, &[1, 4], false, &[1, 3, 4], true), (0, 0));
        // loop 0-1-4 (0-1 e 4-0 molhados): encaixar 3 em 0-1 e 2 no trecho que fecha
        assert_eq!(temp_crossings(&ctx, &[0, 1, 4], true, &[1, 4, 0, 3], true), (1, 1));
        assert_eq!(temp_crossings(&ctx, &[0, 1, 4], true, &[0, 1, 4, 2], true), (1, 1));
        assert_eq!(temp_crossings(&ctx, &[0, 1, 4], true, &[2, 4, 1, 0], false), (1, 1));
    }

    #[test]
    fn loop_rotation_and_direction() {
        let c = [1u16, 2, 3, 4];
        assert_eq!(relation(&c, true, &[3, 4, 1, 2], true), Some((0, true)));
        assert_eq!(relation(&c, true, &[4, 3, 2, 1], true), Some((0, false)));
        assert_eq!(relation(&c, true, &[2, 9, 3, 4, 1], true), Some((1, true)));
        assert_eq!(relation(&c, true, &[1, 3, 2, 4], true), None);
    }
}
