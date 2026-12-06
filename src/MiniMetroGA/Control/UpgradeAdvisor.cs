namespace MiniMetroGA.Control
{
    using System;
    using MiniMetroGA.Integration;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.Model;
    using UnityEngine;

    /// <summary>
    /// Upgrades das semanas que a agenda antecipada (F7 / Forcar +5) pulou.
    /// O jogo so premia a segunda-feira quando o relogio chega nela; como as
    /// estacoes antecipadas ja sao as daquela semana, o mod da o premio na hora:
    /// a locomotiva e a escolha que o <see cref="UpgradeStudy"/> recomendar
    /// (o mesmo estudo do painel, com uma versao curta do AG) sobre o mapa com as
    /// estacoes novas. Varias semanas se encadeiam: a escolha de uma entra no
    /// estoque da seguinte.
    ///
    /// Roda fatiado no Update (poucos ms por frame), sem threads.
    /// </summary>
    public sealed class UpgradeAdvisor
    {
        private const float FrameBudget = 0.006f;   // s de AG por frame
        private const int SeedsPerOption = 2;

        private Game _game;
        private int _pending, _week;
        private float _readyAt;
        private Problem _problem;
        private UpgradeStudy _study;

        public bool Busy { get { return _pending > 0; } }
        public int PendingWeeks { get { return _pending; } }
        public float Progress { get { return _study != null ? _study.Progress : 0f; } }

        /// <summary>Chamado ao antecipar estacoes: semanas premiadas a partir de <paramref name="firstWeek"/>.</summary>
        public void Enqueue(Game game, int weeks, int firstWeek)
        {
            if (weeks <= 0) return;
            if (_game != game) Reset();
            if (_pending == 0) { _week = firstWeek; _problem = null; _study = null; }
            _game = game;
            _pending += weeks;
            _readyAt = Time.realtimeSinceStartup + 0.8f; // as estacoes abrem no proximo Station.Update
        }

        public void Reset()
        {
            _game = null; _pending = 0; _problem = null; _study = null;
        }

        /// <param name="prm">parametros do painel: elitismo, torneio, restricao etc. (tamanho e encurtado)</param>
        /// <param name="say">mensagem para o jogador</param>
        public void Tick(Game current, GaParameters prm, Action<string, Color> say)
        {
            if (_pending == 0) return;
            if (current == null || current != _game || current.City == null) { Reset(); return; }
            float now = Time.realtimeSinceStartup;

            // com o jogo pausado as estacoes antecipadas ainda nao abriram: espera voltar
            bool paused = false;
            try { paused = current.IsPaused; } catch (Exception) { }
            if (paused && _study == null) { _readyAt = now + 0.8f; return; }
            if (now < _readyAt) return;

            try
            {
                if (_study == null)
                {
                    if (_problem == null)
                    {
                        _problem = SnapshotReader.Capture(current).Problem;
                        string invalid = _problem.Validate();
                        if (invalid != null)
                        {
                            Log.Warn("Upgrade antecipado sem AG (" + invalid + "): linha, senao tunel/ponte.");
                            Grant(current, Fallback(current), null, say);
                            Next(null);
                            return;
                        }
                    }
                    var p = prm.Clone();
                    p.PopulationSize = Math.Min(p.PopulationSize, 60);
                    p.Generations = Math.Min(p.Generations, 150);
                    p.Elitism = Math.Min(p.Elitism, p.PopulationSize / 4);
                    p.Seed = 1;
                    _study = new UpgradeStudy(_problem, p, null, UpgradeStudy.All, SeedsPerOption);
                }

                float until = now + FrameBudget;
                while (!_study.Done && Time.realtimeSinceStartup < until) _study.Step();
                if (!_study.Done) return;

                int rec = _study.Recommended();
                var choice = _study.Options[rec];
                Grant(current, choice, _study, say);
                Next(choice);
            }
            catch (Exception e)
            {
                Log.Error("UpgradeAdvisor: " + e);
                try { Grant(current, Fallback(current), null, say); } catch (Exception) { }
                Next(null);
            }
        }

        /// <summary>Semana seguinte: o estoque passa a incluir a escolha desta.</summary>
        private void Next(Upgrade? choice)
        {
            _pending--;
            _week++;
            _study = null;
            if (_pending > 0 && _problem != null && choice.HasValue) _problem = UpgradeStudy.With(_problem, choice.Value);
            else _problem = null; // sem AG: recaptura o estoque real
        }

        private static Upgrade Fallback(Game game)
        {
            return game.AssetDatabase.GetTotalAssets(AssetType.Line) < game.City.MaxLineCount ? Upgrade.Line : Upgrade.Crossing;
        }

        private void Grant(Game game, Upgrade choice, UpgradeStudy study, Action<string, Color> say)
        {
            var city = game.City;
            var db = game.AssetDatabase;
            city.UnlockUpgrade(0, NetworkApplier.PreferredLocomotive(game));

            AssetType item;
            switch (choice)
            {
                case Upgrade.Line:
                    item = db.GetTotalAssets(AssetType.Line) < city.MaxLineCount ? AssetType.Line : AssetType.Crossing;
                    break;
                case Upgrade.Crossing: item = AssetType.Crossing; break;
                default: item = AssetType.Carriage; break; // vagao: no modelo estatico vale o mesmo que baldeacao
            }
            city.UnlockUpgrade(0, item);

            string detail = "";
            if (study != null)
            {
                var sb = new System.Text.StringBuilder(" (AG:");
                for (int i = 0; i < study.Options.Length; i++)
                    sb.Append(' ').Append(UpgradeStudy.Name(study.Options[i])).Append(' ').Append(study.FitnessOf(i).ToString("N4"));
                detail = sb.Append(')').ToString();
            }
            string msg = string.Format("Semana {0} antecipada: +locomotiva e +{1}{2}", _week, ItemName(item), detail);
            Log.Info(msg);
            if (say != null) say(msg, MiniMetroGA.UI.Theme.Accent);
        }

        private static string ItemName(AssetType t)
        {
            switch (t)
            {
                case AssetType.Line: return "linha";
                case AssetType.Crossing: return "tunel/ponte";
                case AssetType.Carriage: return "vagao";
                default: return t.ToString();
            }
        }
    }
}
