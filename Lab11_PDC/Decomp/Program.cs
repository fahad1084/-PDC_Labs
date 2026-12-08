// Lab 11 - Task 1: Data-Parallel vs Task-Parallel Decomposition

using System;
using System.Diagnostics;
using System.Threading.Tasks;

class Program
{
    const int N = 20_000_000;
    const int Repeats = 3;
    const int MixRounds = 16;

    static int[] data = Array.Empty<int>();

    // The per-element work of statistic C.
    static long Mix(int value)
    {
        long h = value;
        for (int k = 0; k < MixRounds; k++)
            h = (h * 31 + (h >> 7)) & 0xFFFFFFFF;
        return h;
    }

    struct Stats
    {
        public long Sum;
        public int Min;
        public int Max;
        public long Check;

        public static Stats Empty => new Stats { Sum = 0, Min = int.MaxValue, Max = int.MinValue, Check = 0 };
        public bool SameAs(Stats o) => Sum == o.Sum && Min == o.Min && Max == o.Max && Check == o.Check;
    }

    // ---------- sequential reference: one pass computes all three statistics ----------
    static Stats Serial()
    {
        Stats s = Stats.Empty;
        for (int i = 0; i < N; i++)
        {
            int v = data[i];
            s.Sum += v;
            if (v < s.Min) s.Min = v;
            if (v > s.Max) s.Max = v;
            s.Check += Mix(v);
        }
        return s;
    }

    // ---------- data-parallel decomposition: divide the array ----------
    static Stats DataParallel(int threads)
    {
        Stats total = Stats.Empty;
        object gate = new object();
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads };
        int chunk = (N + threads - 1) / threads;

        Parallel.For(0, threads, options,
            () => Stats.Empty,                                   // each worker starts with its own empty result
            (part, state, local) =>
            {
                int start = part * chunk;                        // this worker's block of the array
                int end = Math.Min(start + chunk, N);
                for (int i = start; i < end; i++)
                {
                    int v = data[i];
                    local.Sum += v;
                    if (v < local.Min) local.Min = v;
                    if (v > local.Max) local.Max = v;
                    local.Check += Mix(v);
                }
                return local;
            },
            local =>                                             // combine once per worker
            {
                lock (gate)
                {
                    total.Sum += local.Sum;
                    if (local.Min < total.Min) total.Min = local.Min;
                    if (local.Max > total.Max) total.Max = local.Max;
                    total.Check += local.Check;
                }
            });
        return total;
    }

    // ---------- task-parallel decomposition: divide the work into three actions ----------
    static double lastA, lastB, lastC;                           // duration of each action in the last run (ms)

    static Stats TaskParallel(int threads)
    {
        long sum = 0, check = 0;
        int min = int.MaxValue, max = int.MinValue;
        var options = new ParallelOptions { MaxDegreeOfParallelism = threads };

        Parallel.Invoke(options,
            () =>                                                // action A: sum
            {
                Stopwatch sw = Stopwatch.StartNew();
                long s = 0;
                for (int i = 0; i < N; i++) s += data[i];
                sum = s;
                lastA = sw.Elapsed.TotalMilliseconds;
            },
            () =>                                                // action B: minimum and maximum
            {
                Stopwatch sw = Stopwatch.StartNew();
                int lo = int.MaxValue, hi = int.MinValue;
                for (int i = 0; i < N; i++)
                {
                    int v = data[i];
                    if (v < lo) lo = v;
                    if (v > hi) hi = v;
                }
                min = lo;
                max = hi;
                lastB = sw.Elapsed.TotalMilliseconds;
            },
            () =>                                                // action C: costly checksum
            {
                Stopwatch sw = Stopwatch.StartNew();
                long c = 0;
                for (int i = 0; i < N; i++) c += Mix(data[i]);
                check = c;
                lastC = sw.Elapsed.TotalMilliseconds;
            });

        return new Stats { Sum = sum, Min = min, Max = max, Check = check };
    }

    static (double avg, bool ok) Measure(Func<Stats> version, Stats reference)
    {
        version();                                               // warm-up (JIT), not timed
        double total = 0;
        bool ok = true;
        for (int r = 0; r < Repeats; r++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            Stats s = version();
            total += sw.Elapsed.TotalMilliseconds;
            if (!s.SameAs(reference)) ok = false;
        }
        return (total / Repeats, ok);
    }

    static void Main(string[] args)
    {
        int threads = args.Length > 0 ? int.Parse(args[0]) : 4;

        Random rng = new Random(11);                             // same data in every run
        data = new int[N];
        for (int i = 0; i < N; i++) data[i] = rng.Next(0, 1_000_000);

        Serial();                                                // warm-up
        double serialTotal = 0;
        Stats reference = Stats.Empty;
        for (int r = 0; r < Repeats; r++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            reference = Serial();
            serialTotal += sw.Elapsed.TotalMilliseconds;
        }
        double serial = serialTotal / Repeats;

        var (dataMs, dataOk) = Measure(() => DataParallel(threads), reference);
        var (taskMs, taskOk) = Measure(() => TaskParallel(threads), reference);

        Console.WriteLine($"Threads: {threads}  Elements: {N}  ProcessorCount: {Environment.ProcessorCount}  (average of {Repeats} runs)");
        Console.WriteLine($"serial         time={serial,9:F2} ms");
        Console.WriteLine($"data-parallel  time={dataMs,9:F2} ms  speedup={serial / dataMs,5:F2}  correct={(dataOk ? "YES" : "NO")}");
        Console.WriteLine($"task-parallel  time={taskMs,9:F2} ms  speedup={serial / taskMs,5:F2}  correct={(taskOk ? "YES" : "NO")}");
        Console.WriteLine($"  task durations (last run): A sum={lastA:F2} ms  B min/max={lastB:F2} ms  C checksum={lastC:F2} ms");
    }
}