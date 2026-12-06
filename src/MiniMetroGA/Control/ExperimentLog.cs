namespace MiniMetroGA.Control
{
    using System;
    using System.IO;
    using System.Text;
    using MiniMetroGA.Optimizer.Algorithms;
    using MiniMetroGA.Optimizer.IO;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Registro dos experimentos em MiniMetroGA/experiments/: o snapshot de cada
    /// execucao (para repetir no Bench) e uma linha por execucao em runs.csv.
    /// </summary>
    public static class ExperimentLog
    {
        public static string Folder
        {
            get
            {
                string bin = Path.GetDirectoryName(typeof(ExperimentLog).Assembly.Location);
                return Path.Combine(Path.GetDirectoryName(bin), "experiments");
            }
        }

        /// <summary>Grava o problema e devolve o caminho (null se falhou).</summary>
        public static string SaveProblem(Problem p, DateTime when)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, Stamp(when) + "_" + p.Name + ".txt");
                using (var w = new StreamWriter(path, false)) w.Write(ProblemFile.Write(p));
                return path;
            }
            catch (Exception e)
            {
                Log.Warn("Nao gravei o snapshot: " + e.Message);
                return null;
            }
        }

        /// <summary>Grava em experiments/snapshots/&lt;nome&gt;.txt (captura automatica).</summary>
        public static string SaveSnapshot(Problem p, string name)
        {
            try
            {
                string dir = Path.Combine(Folder, "snapshots");
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, name + ".txt");
                using (var w = new StreamWriter(path, false)) w.Write(ProblemFile.Write(p));
                return path;
            }
            catch (Exception e)
            {
                Log.Warn("Nao gravei o snapshot: " + e.Message);
                return null;
            }
        }

        public static void AppendRun(OptimizerSession s, bool interrupted)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "runs.csv");
                bool header = !File.Exists(path);
                var p = s.Scenario.Problem;
                var prm = s.Ga.Parameters;
                var ga = s.BestEval;
                var gr = s.GreedyEval;
                var sb = new StringBuilder();
                if (header)
                    sb.Append("data,cidade,semana,snapshot,estacoes,pares,linhas,travessias_max,semente,populacao,geracoes,mutacao,")
                      .Append("geracoes_feitas,avaliacoes,tempo_s,ag_inicial,ag_final,ag_custo_medio,ag_pares_sem_caminho,")
                      .Append("ag_demanda_sem_caminho,ag_comprimento,ag_travessias,ag_linhas,guloso_final,guloso_custo_medio,")
                      .Append("guloso_pares_sem_caminho,guloso_comprimento,guloso_travessias,interrompido,rede_ag,restricao,elitismo,torneio,crossover\n");
                sb.Append(Stamp(s.Scenario.CapturedAt)).Append(',').Append(p.Name).Append(',').Append(s.Scenario.Week).Append(',')
                  .Append(s.ProblemPath != null ? Path.GetFileName(s.ProblemPath) : "").Append(',')
                  .Append(p.N).Append(',').Append(p.Demands.Length).Append(',').Append(p.MaxLines).Append(',').Append(p.CrossingBudget).Append(',')
                  .Append(prm.Seed).Append(',').Append(prm.PopulationSize).Append(',').Append(prm.Generations).Append(',').Append(N(prm.MutationRate)).Append(',')
                  .Append(s.Ga.Generation).Append(',').Append(s.Ga.Evaluations).Append(',').Append(N(s.ComputeSeconds)).Append(',')
                  .Append(N(s.Ga.InitialFitness)).Append(',');
                if (ga != null)
                    sb.Append(N(ga.Fitness)).Append(',').Append(N(ga.MeanCost)).Append(',').Append(ga.UnservedPairs).Append(',')
                      .Append(N(ga.UnservedShare)).Append(',').Append(N(ga.TotalLength)).Append(',').Append(ga.CrossingsUsed).Append(',')
                      .Append(ga.LinesUsed).Append(',');
                else sb.Append(",,,,,,,");
                sb.Append(N(gr.Fitness)).Append(',').Append(N(gr.MeanCost)).Append(',').Append(gr.UnservedPairs).Append(',')
                  .Append(N(gr.TotalLength)).Append(',').Append(gr.CrossingsUsed).Append(',')
                  .Append(interrupted ? 1 : 0).Append(",\"").Append(s.Ga.Best != null ? s.Ga.Best.Describe() : "").Append("\",")
                  .Append(prm.Constraint == ConstraintHandling.Repair ? "reparo" : "penalidade").Append(',')
                  .Append(prm.Elitism).Append(',').Append(prm.TournamentSize).Append(',').Append(N(prm.CrossoverRate)).Append('\n');
                using (var w = new StreamWriter(path, true)) w.Write(sb.ToString());
            }
            catch (Exception e)
            {
                Log.Warn("Nao gravei runs.csv: " + e.Message);
            }
        }

        private static string N(double v) { return ProblemFile.Num(v, 4); }

        private static string Stamp(DateTime t) { return t.ToString("yyyyMMdd_HHmmss"); }
    }
}
