namespace MiniMetroGA.Optimizer.Algorithms
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using MiniMetroGA.Optimizer.Model;

    /// <summary>
    /// Avaliacao do fitness em paralelo. O AG continua gerando os filhos em
    /// sequencia (o gerador pseudoaleatorio precisa da mesma ordem para a mesma
    /// semente dar a mesma rede); so a avaliacao, que e pura e domina o tempo
    /// (um Dijkstra por origem), e repartida entre threads. Cada thread usa o
    /// seu proprio <see cref="Evaluator"/> (roteador e buffers proprios) sobre o
    /// mesmo <see cref="Problem"/>, que e so lido depois de Prepare(). O
    /// resultado e identico ao da avaliacao serial.
    ///
    /// Usa Thread e Monitor puros: o mscorlib stripado do jogo nao tem
    /// System.Threading.Tasks.Parallel. As threads de trabalho sao globais e de
    /// fundo (nao seguram o processo) e ficam paradas em Monitor.Wait entre
    /// geracoes; a thread que chama tambem trabalha.
    /// </summary>
    public static class ParallelEval
    {
        private sealed class Batch
        {
            public IList<Network> Nets;
            public Evaluator[] Evals;   // [0] = thread que chama, [1..] = trabalhadoras
            public int Next = -1;       // ultimo indice reservado
            public int Remaining;
        }

        private static readonly object _gate = new object();     // estado das trabalhadoras
        private static readonly object _submit = new object();   // um lote por vez
        private static Thread[] _workers = new Thread[0];
        private static Batch _batch;
        private static int _batchId;

        /// <summary>Threads logicas da maquina.</summary>
        public static int MachineThreads { get { return Math.Max(1, Environment.ProcessorCount); } }

        /// <summary>Quantas threads um AG com <paramref name="requested"/> usa (0 = todas).</summary>
        public static int Resolve(int requested)
        {
            return requested <= 0 ? MachineThreads : Math.Min(requested, 64);
        }

        /// <summary>
        /// Avalia as redes <paramref name="nets"/> (gravando o fitness em cada uma)
        /// com ate evals.Length threads. Volta quando todas estao avaliadas.
        /// </summary>
        public static void ScoreAll(IList<Network> nets, Evaluator[] evals)
        {
            int n = nets.Count;
            if (n == 0) return;
            int threads = Math.Min(evals.Length, n);
            if (threads <= 1)
            {
                for (int i = 0; i < n; i++) evals[0].Score(nets[i]);
                return;
            }

            lock (_submit)
            {
                EnsureWorkers(threads - 1);
                var b = new Batch { Nets = nets, Evals = evals, Remaining = n };
                lock (_gate)
                {
                    _batch = b;
                    _batchId++;
                    Monitor.PulseAll(_gate);
                }
                Work(b, 0);
                lock (_gate)
                {
                    while (b.Remaining > 0) Monitor.Wait(_gate);
                    if (_batch == b) _batch = null;
                }
            }
        }

        private static void Work(Batch b, int slot)
        {
            if (slot >= b.Evals.Length) return; // lote com menos threads que a piscina
            var ev = b.Evals[slot];
            int done = 0;
            while (true)
            {
                int i = Interlocked.Increment(ref b.Next);
                if (i >= b.Nets.Count) break;
                // excecao aqui travaria o lote (Remaining nunca zera): a rede fica com o pior fitness
                try { ev.Score(b.Nets[i]); }
                catch (Exception) { b.Nets[i].Fitness = double.MaxValue; }
                done++;
            }
            if (done > 0 && Interlocked.Add(ref b.Remaining, -done) == 0)
                lock (_gate) Monitor.PulseAll(_gate);
        }

        private static void EnsureWorkers(int count)
        {
            if (_workers.Length >= count) return;
            var grown = new Thread[count];
            Array.Copy(_workers, grown, _workers.Length);
            for (int i = _workers.Length; i < count; i++)
            {
                int slot = i + 1;
                var t = new Thread(() => Loop(slot));
                t.IsBackground = true;
                t.Name = "MiniMetroGA-eval-" + slot;
                t.Start();
                grown[i] = t;
            }
            _workers = grown;
        }

        private static void Loop(int slot)
        {
            int seen = 0;
            while (true)
            {
                Batch b;
                lock (_gate)
                {
                    // _batch == null: o lote anunciado ja terminou antes de esta thread acordar
                    while (_batch == null || _batchId == seen) Monitor.Wait(_gate);
                    seen = _batchId;
                    b = _batch;
                }
                Work(b, slot);
            }
        }
    }
}
