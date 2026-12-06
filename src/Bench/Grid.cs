using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MiniMetroGA.Optimizer.Algorithms;
using MiniMetroGA.Optimizer.IO;
using MiniMetroGA.Optimizer.Model;

namespace MiniMetroGA.Bench
{
    /// <summary>
    /// Varredura de parametros em paralelo:
    ///
    ///   mmga-bench --grid --problem a.txt[,b.txt] --pop 50,200 --gens 300,1000 --elite 2,5% --tour 3
    ///              --cx 0.8 --mut 0.3 --seeds 1-30 [--constraint repair] [--random] [--threads 24]
    ///              [--tag nome] --csv saida.csv [--checkpoints 100,300,1000]
    ///
    /// Cada combinacao (problema x parametros x semente) e uma tarefa independente:
    /// AG, avaliador, roteador e gerador sao por tarefa e o Problem e so lido
    /// depois de Prepare(), entao as tarefas rodam em qualquer ordem e em
    /// qualquer thread com o mesmo resultado da execucao serial (mesma semente,
    /// mesma rede). Elitismo com '%' e fracao da populacao.
    ///
    /// --random acrescenta, por semente, uma busca aleatoria com o mesmo numero
    /// de avaliacoes do AG (redes de RandomNetwork, reparadas como no AG).
    /// --checkpoints grava o melhor fitness nessas geracoes (curva por orcamento).
    /// </summary>
    public static class Grid
    {
        private sealed class Job
        {
            public string Problem; public Problem P;
            public GaParameters Prm; public string Elite;
            public bool Random;
            public double Cost;
            public string Row;
        }

        public static int Run(string[] args)
        {
            var opt = new Dictionary<string, string>();
            bool random = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--grid") continue;
                if (args[i] == "--random") { random = true; continue; }
                if (i + 1 >= args.Length) { Console.Error.WriteLine("falta valor para " + args[i]); return 1; }
                opt[args[i]] = args[++i];
            }
            string Get(string k, string d) => opt.TryGetValue(k, out var v) ? v : d;

            var problems = Get("--problem", null);
            if (problems == null) { Console.Error.WriteLine("--problem obrigatorio"); return 1; }
            string csv = Get("--csv", null);
            string tag = Get("--tag", "");
            int threads = int.Parse(Get("--threads", Environment.ProcessorCount.ToString()));
            // paralelismo dentro de cada AG (avaliacao do fitness). Na grade o padrao e 1:
            // as tarefas ja ocupam todas as threads e nao pagam sincronizacao por geracao.
            int inner = int.Parse(Get("--inner-threads", "1"));
            var pops = Ints(Get("--pop", "80"));
            var gens = Ints(Get("--gens", "300"));
            var elites = Get("--elite", "2").Split(',');
            var tours = Ints(Get("--tour", "3"));
            var cxs = Doubles(Get("--cx", "0.8"));
            var muts = Doubles(Get("--mut", "0.3"));
            var cons = Get("--constraint", "repair").Split(',');
            var checkpoints = Ints(Get("--checkpoints", ""));
            int sFrom, sTo; Program.ParseRange(Get("--seeds", "1-10"), out sFrom, out sTo);

            var loaded = new Dictionary<string, Problem>();
            foreach (var path in problems.Split(','))
            {
                var p = ProblemFile.Read(File.ReadAllText(path));
                string invalid = p.Validate();
                if (invalid != null) { Console.Error.WriteLine(path + ": " + invalid); return 2; }
                p.Prepare(); // daqui em diante o Problem e so leitura (seguro entre threads)
                loaded[path] = p;
            }

            var jobs = new List<Job>();
            foreach (var kv in loaded)
            foreach (int pop in pops)
            foreach (int gen in gens)
            foreach (var el in elites)
            foreach (int tour in tours)
            foreach (double cx in cxs)
            foreach (double mut in muts)
            foreach (var c in cons)
            for (int seed = sFrom; seed <= sTo; seed++)
            {
                var prm = new GaParameters
                {
                    PopulationSize = pop, Generations = gen, TournamentSize = tour, CrossoverRate = cx, MutationRate = mut,
                    Seed = seed, Elitism = ParseElite(el, pop), Threads = inner,
                    Constraint = c == "penalty" ? ConstraintHandling.Penalty : ConstraintHandling.Repair,
                };
                double cost = (double)pop * gen * (kv.Value.N * kv.Value.N);
                jobs.Add(new Job { Problem = kv.Key, P = kv.Value, Prm = prm, Elite = el, Cost = cost });
                if (random) jobs.Add(new Job { Problem = kv.Key, P = kv.Value, Prm = prm, Elite = el, Cost = cost, Random = true });
            }

            // as mais caras primeiro: o fim da fila fica com as curtas e as threads terminam juntas
            var order = jobs.OrderByDescending(j => j.Cost).ToList();
            Console.WriteLine("{0} tarefas em {1} threads ({2} problema(s), sementes {3}-{4}){5}", jobs.Count, threads, loaded.Count, sFrom, sTo,
                random ? ", com busca aleatoria de mesmo orcamento" : "");
            var wall = Stopwatch.StartNew();
            int done = 0;
            Parallel.ForEach(order, new ParallelOptions { MaxDegreeOfParallelism = threads }, job =>
            {
                job.Row = job.Random ? RunRandom(job, tag) : RunGa(job, tag, checkpoints);
                int d = Interlocked.Increment(ref done);
                if (d % Math.Max(1, jobs.Count / 20) == 0 || d == jobs.Count)
                    Console.WriteLine("  {0}/{1} ({2:0}s)", d, jobs.Count, wall.Elapsed.TotalSeconds);
            });
            Console.WriteLine("pronto em {0:0.0} s", wall.Elapsed.TotalSeconds);

            string header = "tag,problema,metodo,populacao,geracoes,elitismo,elitismo_n,torneio,crossover,mutacao,restricao,semente,"
                          + "fitness_inicial,fitness_final,custo_medio,demanda_sem_caminho,comprimento,travessias,linhas,avaliacoes,ger_melhor,tempo_ms"
                          + string.Concat(checkpoints.Select(g => ",f_g" + g)) + ",rede";
            var lines = new List<string> { header };
            lines.AddRange(jobs.Select(j => j.Row)); // ordem estavel: a da grade, nao a de termino
            if (csv != null)
            {
                bool append = File.Exists(csv) && Get("--append", "0") == "1";
                if (append) File.AppendAllText(csv, string.Join("\n", lines.Skip(1)) + "\n", Encoding.UTF8);
                else File.WriteAllText(csv, string.Join("\n", lines) + "\n", Encoding.UTF8);
                Console.WriteLine("CSV: " + Path.GetFullPath(csv));
            }
            Summary(jobs);
            return 0;
        }

        private static string RunGa(Job j, string tag, List<int> checkpoints)
        {
            var sw = Stopwatch.StartNew();
            var ga = new GeneticAlgorithm(j.P, j.Prm);
            var best = ga.Run();
            double ms = sw.Elapsed.TotalMilliseconds;
            var e = best != null ? ga.Evaluator.Evaluate(best) : null;
            // primeira geracao em que o melhor final apareceu (estagnacao)
            int genBest = ga.BestHistory.Count - 1;
            while (genBest > 0 && ga.BestHistory[genBest - 1] <= ga.BestHistory[ga.BestHistory.Count - 1] + 1e-12) genBest--;
            var cp = new StringBuilder();
            foreach (int g in checkpoints)
                cp.Append(',').Append(g < ga.BestHistory.Count ? F(ga.BestHistory[g]) : "");
            return Row(tag, j, "AG", ga.InitialFitness, e, ga.Evaluations, genBest, ms, cp.ToString(), best);
        }

        private static string RunRandom(Job j, string tag)
        {
            // mesmo orcamento do AG desta semente: roda o AG so para contar as avaliacoes
            var probeParams = j.Prm.Clone();
            probeParams.Threads = 1;
            var probe = new GeneticAlgorithm(j.P, probeParams);
            probe.Run();
            long budget = probe.Evaluations;

            var sw = Stopwatch.StartNew();
            var rng = new Rng(j.Prm.Seed);
            var ops = new Operators(j.P, rng, j.Prm.MaxStationsPerLine);
            var ev = new Evaluator(j.P, null);
            Network best = null;
            double first = double.NaN;
            for (long k = 0; k < budget; k++)
            {
                var net = ops.RandomNetwork();
                if (j.Prm.Constraint == ConstraintHandling.Repair) ops.RepairCrossings(net);
                ev.Score(net);
                if (net.Fitness < ev.Weights.InfeasibleBase && (best == null || net.Fitness < best.Fitness)) best = net;
                if (k == j.Prm.PopulationSize - 1) first = best != null ? best.Fitness : double.NaN;
            }
            double ms = sw.Elapsed.TotalMilliseconds;
            var e = best != null ? ev.Evaluate(best) : null;
            return Row(tag, j, "aleatoria", first, e, budget, -1, ms, "", best);
        }

        private static string Row(string tag, Job j, string method, double initial, Evaluation e, long evals, int genBest, double ms, string cp, Network net)
        {
            var p = j.Prm;
            return string.Join(",", tag, Path.GetFileNameWithoutExtension(j.Problem), method, p.PopulationSize, p.Generations, j.Elite, p.Elitism,
                p.TournamentSize, F(p.CrossoverRate), F(p.MutationRate), p.Constraint == ConstraintHandling.Repair ? "reparo" : "penalidade", p.Seed,
                double.IsNaN(initial) ? "" : F(initial),
                e != null ? F(e.Fitness) : "", e != null ? F(e.MeanCost) : "", e != null ? F(e.UnservedShare) : "",
                e != null ? F(e.TotalLength) : "", e != null ? e.CrossingsUsed.ToString() : "", e != null ? e.LinesUsed.ToString() : "",
                evals, genBest, ms.ToString("0.0", CultureInfo.InvariantCulture))
                + cp + ",\"" + (net != null ? net.Describe() : "") + "\"";
        }

        /// <summary>Media, desvio, mediana e minimo por configuracao (sem a semente).</summary>
        private static void Summary(List<Job> jobs)
        {
            Console.WriteLine();
            Console.WriteLine("{0,-22} {1,-9} {2,5} {3,5} {4,5} {5,3} {6,5} {7,5} | {8,8} {9,8} {10,8} {11,8} {12,8}",
                "problema", "metodo", "pop", "gens", "elite", "k", "cx", "mut", "media", "dp", "mediana", "min", "tempo_s");
            var groups = jobs.GroupBy(j => string.Join("|", j.Problem, j.Random, j.Prm.PopulationSize, j.Prm.Generations, j.Prm.Elitism,
                j.Prm.TournamentSize, j.Prm.CrossoverRate, j.Prm.MutationRate, j.Prm.Constraint));
            foreach (var g in groups)
            {
                var f = g.Select(j => FitnessOf(j.Row)).Where(v => !double.IsNaN(v)).OrderBy(v => v).ToList();
                if (f.Count == 0) continue;
                double mean = f.Average();
                double sd = f.Count > 1 ? Math.Sqrt(f.Sum(v => (v - mean) * (v - mean)) / (f.Count - 1)) : 0;
                double med = f.Count % 2 == 1 ? f[f.Count / 2] : 0.5 * (f[f.Count / 2 - 1] + f[f.Count / 2]);
                double t = g.Average(j => TimeOf(j.Row)) / 1000.0;
                var a = g.First();
                Console.WriteLine("{0,-22} {1,-9} {2,5} {3,5} {4,5} {5,3} {6,5} {7,5} | {8} {9} {10} {11} {12,8:0.00}",
                    Path.GetFileNameWithoutExtension(a.Problem), a.Random ? "aleatoria" : "AG", a.Prm.PopulationSize, a.Prm.Generations,
                    a.Prm.Elitism, a.Prm.TournamentSize, F2(a.Prm.CrossoverRate), F2(a.Prm.MutationRate), F(mean), F(sd), F(med), F(f[0]), t);
            }
        }

        // colunas fixas do Row: fitness_final e a 14a (indice 13), tempo_ms a 22a (indice 21)
        private static double FitnessOf(string row) { var c = row.Split(','); return c[13] == "" ? double.NaN : double.Parse(c[13], CultureInfo.InvariantCulture); }
        private static double TimeOf(string row) { var c = row.Split(','); return double.Parse(c[21], CultureInfo.InvariantCulture); }

        private static int ParseElite(string s, int pop)
        {
            s = s.Trim();
            if (s.EndsWith("%")) return (int)Math.Round(pop * double.Parse(s.TrimEnd('%'), CultureInfo.InvariantCulture) / 100.0);
            return int.Parse(s);
        }

        private static List<int> Ints(string s) =>
            string.IsNullOrWhiteSpace(s) ? new List<int>() : s.Split(',').Select(v => int.Parse(v.Trim())).ToList();

        private static List<double> Doubles(string s) =>
            s.Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToList();

        private static string F(double v) => v.ToString("0.0000", CultureInfo.InvariantCulture);
        private static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
