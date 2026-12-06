using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using MiniMetroGA.Optimizer.Algorithms;
using MiniMetroGA.Optimizer.IO;
using MiniMetroGA.Optimizer.Model;

namespace MiniMetroGA.Bench
{
    /// <summary>
    /// Experimentos fora do jogo: AG com varias sementes x referencia gulosa,
    /// no mesmo snapshot, com os mesmos recursos e o mesmo fitness.
    ///
    ///   mmga-bench problema.txt [--seeds 1-10] [--pop 80] [--gens 300] [--mut 0.3] [--csv saida.csv]
    ///                           [--history convergencia.csv] [--constraint repair|penalty] [--upgrades N]
    ///
    /// --upgrades N: em vez da comparacao com o guloso, roda o estudo do upgrade
    /// da semana (locomotiva + vagao/baldeacao, linha ou tunel/ponte) com N
    /// sementes por opcao.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--grid") >= 0) return Grid.Run(args);
            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
            {
                Console.WriteLine("uso: mmga-bench <problema.txt> [--seeds 1-10] [--pop 80] [--gens 300] [--mut 0.3] [--csv saida.csv] [--history conv.csv] [--constraint repair|penalty] [--upgrades N] [--elite 2] [--tour 3] [--cx 0.8] [--threads 0=todas]\n       mmga-bench --grid --problem a.txt[,b.txt] --pop 80,200 --gens 300 --elite 2,5% ... --csv saida.csv (ver Grid.cs)");
                return 1;
            }

            var problem = ProblemFile.Read(File.ReadAllText(args[0]));
            string invalid = problem.Validate();
            if (invalid != null) { Console.Error.WriteLine("problema rejeitado: " + invalid); return 2; }

            var param = new GaParameters();
            int seedFrom = 1, seedTo = 10;
            string csv = null, history = null;
            int upgradeSeeds = 0;
            for (int i = 1; i + 1 < args.Length; i += 2)
            {
                string v = args[i + 1];
                switch (args[i])
                {
                    case "--seeds": ParseRange(v, out seedFrom, out seedTo); break;
                    case "--pop": param.PopulationSize = int.Parse(v); break;
                    case "--gens": param.Generations = int.Parse(v); break;
                    case "--mut": param.MutationRate = double.Parse(v, CultureInfo.InvariantCulture); break;
                    case "--cx": param.CrossoverRate = double.Parse(v, CultureInfo.InvariantCulture); break;
                    case "--elite": param.Elitism = int.Parse(v); break;
                    case "--tour": param.TournamentSize = int.Parse(v); break;
                    case "--threads": param.Threads = int.Parse(v); break;
                    case "--csv": csv = v; break;
                    case "--history": history = v; break;
                    case "--constraint":
                        if (v == "penalty") param.Constraint = ConstraintHandling.Penalty;
                        else if (v == "repair") param.Constraint = ConstraintHandling.Repair;
                        else { Console.Error.WriteLine("--constraint penalty|repair"); return 1; }
                        break;
                    case "--upgrades": upgradeSeeds = int.Parse(v); break;
                    default: Console.Error.WriteLine("opcao desconhecida: " + args[i]); return 1;
                }
            }

            problem.Prepare();
            Console.WriteLine("problema {0}: {1} estacoes, {2} formas, {3} pares, {4} linhas, {5} travessias, {6} trechos de costa",
                problem.Name, problem.N, problem.ShapeNames.Length, problem.Demands.Length,
                problem.MaxLines, problem.CrossingBudget, problem.Water.Length);
            Console.WriteLine("AG: populacao {0}, geracoes {1}, mutacao {2}, elitismo {3}, torneio {4}, crossover {5}, restricao {6}, threads {7}",
                param.PopulationSize, param.Generations, F(param.MutationRate), param.Elitism, param.TournamentSize,
                F(param.CrossoverRate), param.Constraint == ConstraintHandling.Repair ? "reparo" : "penalidade", ParallelEval.Resolve(param.Threads));
            Console.WriteLine();

            if (upgradeSeeds > 0) return RunUpgradeStudy(problem, param, seedFrom, upgradeSeeds);

            var rows = new List<string> { "metodo,semente,fitness_inicial,fitness_final,custo_medio,pares_sem_caminho,demanda_sem_caminho,comprimento,travessias,linhas,estacoes_fora,valida,tempo_ms,rede" };

            var sw = Stopwatch.StartNew();
            var greedy = GreedyBuilder.Build(problem);
            double greedyMs = sw.Elapsed.TotalMilliseconds;
            var ge = new Evaluator(problem, null).Evaluate(greedy);
            Print("guloso", "-", double.NaN, ge, greedyMs, greedy);
            rows.Add(Row("guloso", "", double.NaN, ge, greedyMs, greedy));

            var finals = new List<double>();
            var hist = new List<string> { "semente,geracao,melhor,media" };
            for (int seed = seedFrom; seed <= seedTo; seed++)
            {
                var p = param.Clone();
                p.Seed = seed;
                sw.Restart();
                var ga = new GeneticAlgorithm(problem, p);
                var best = ga.Run();
                double ms = sw.Elapsed.TotalMilliseconds;
                if (best == null) { Console.WriteLine("AG semente {0}: nenhuma rede valida", seed); continue; }
                var e = ga.Evaluator.Evaluate(best);
                finals.Add(e.Fitness);
                Print("AG", seed.ToString(), ga.InitialFitness, e, ms, best);
                rows.Add(Row("AG", seed.ToString(), ga.InitialFitness, e, ms, best));
                for (int g = 0; g < ga.BestHistory.Count; g++)
                    hist.Add(seed + "," + g + "," + F(ga.BestHistory[g]) + "," + F(ga.MeanHistory[g]));
            }

            if (finals.Count > 0)
            {
                double mean = 0, min = double.MaxValue, max = double.MinValue;
                foreach (var f in finals) { mean += f; min = Math.Min(min, f); max = Math.Max(max, f); }
                mean /= finals.Count;
                double var = 0;
                foreach (var f in finals) var += (f - mean) * (f - mean);
                double sd = finals.Count > 1 ? Math.Sqrt(var / (finals.Count - 1)) : 0;
                int beat = 0;
                foreach (var f in finals) if (f < ge.Fitness) beat++;
                Console.WriteLine();
                Console.WriteLine("AG em {0} sementes: media {1}, desvio {2}, min {3}, max {4} | guloso {5} | AG melhor que o guloso em {6}/{0}",
                    finals.Count, F(mean), F(sd), F(min), F(max), F(ge.Fitness), beat);
            }

            if (csv != null)
            {
                File.WriteAllText(csv, string.Join("\n", rows) + "\n", Encoding.UTF8);
                Console.WriteLine("CSV: " + Path.GetFullPath(csv));
            }
            if (history != null)
            {
                File.WriteAllText(history, string.Join("\n", hist) + "\n", Encoding.UTF8);
                Console.WriteLine("convergencia: " + Path.GetFullPath(history));
            }
            return 0;
        }

        /// <summary>Qual upgrade rende mais: um AG por opcao, com as mesmas sementes.</summary>
        private static int RunUpgradeStudy(Problem problem, GaParameters param, int seedFrom, int seeds)
        {
            var p = param.Clone();
            p.Seed = seedFrom;
            var sw = Stopwatch.StartNew();
            var study = new UpgradeStudy(problem, p, null, UpgradeStudy.All, seeds);
            study.Run();
            Console.WriteLine("estudo de upgrade: {0} semente(s) por opcao a partir de {1}, {2} ms", seeds, seedFrom,
                sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture));
            for (int i = 0; i < study.Options.Length; i++)
            {
                var best = study.BestOf(i);
                Console.WriteLine("  {0,-16} melhor F {1}   {2}", UpgradeStudy.Name(study.Options[i]),
                    F(study.FitnessOf(i)), best != null ? best.Describe() : "(sem rede valida)");
            }
            int rec = study.Recommended();
            Console.WriteLine("recomendacao: " + UpgradeStudy.Name(study.Options[rec])
                + (study.Options[rec] == Upgrade.CarriageOrInterchange ? " (linha e tunel nao melhoram a rede deste snapshot)" : ""));
            return 0;
        }

        private static void Print(string method, string seed, double initial, Evaluation e, double ms, Network net)
        {
            Console.WriteLine("{0,-6} semente {1,-3} F {2} (inicial {3})  custo medio {4}  sem caminho {5} pares ({6})  trilho {7}  travessias {8}  linhas {9}  {10} ms{11}",
                method, seed, F(e.Fitness), double.IsNaN(initial) ? "-" : F(initial), F(e.MeanCost), e.UnservedPairs,
                (e.UnservedShare * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%", F(e.TotalLength),
                e.CrossingsUsed, e.LinesUsed, ms.ToString("0", CultureInfo.InvariantCulture), e.Feasible ? "" : "  INVALIDA");
            Console.WriteLine("       " + net.Describe());
        }

        private static string Row(string method, string seed, double initial, Evaluation e, double ms, Network net)
        {
            return string.Join(",", method, seed, double.IsNaN(initial) ? "" : F(initial), F(e.Fitness), F(e.MeanCost),
                e.UnservedPairs.ToString(), F(e.UnservedShare), F(e.TotalLength), e.CrossingsUsed.ToString(),
                e.LinesUsed.ToString(), e.StationsOutside.ToString(), e.Feasible ? "1" : "0",
                ms.ToString("0.0", CultureInfo.InvariantCulture), "\"" + net.Describe() + "\"");
        }

        private static string F(double v) { return v.ToString("0.0000", CultureInfo.InvariantCulture); }

        internal static void ParseRange(string s, out int from, out int to)
        {
            int dash = s.IndexOf('-');
            if (dash < 0) { from = to = int.Parse(s); return; }
            from = int.Parse(s.Substring(0, dash));
            to = int.Parse(s.Substring(dash + 1));
        }
    }
}
