// Lab 11 - Tasks 2, 3 and 4: Static vs Dynamic Load Balancing of an Irregular Workload

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;

class Program
{
    const int Width = 1200;
    const int Height = 900;
    const int MaxIter = 2000;
    const int Runs = 3;
    static int Chunk = 4;                                   // rows per work unit of the dynamic queue

    static int numThreads = 4;
    static int[] image = new int[Width * Height];           // iteration count of every pixel
    static int nextRow;                                     // the shared work queue: next unclaimed row

    // per-worker measurements of one run
    static double[] finishMs = Array.Empty<double>();
    static int[] unitsDone = Array.Empty<int>();
    static int[] rowsDone = Array.Empty<int>();
    static Stopwatch clock = new Stopwatch();

    static void ComputeRow(int y)
    {
        double ci = -1.0 + 2.3 * y / (Height - 1);           // imaginary axis -1.0 .. 1.3 (the set is off-centre)
        for (int x = 0; x < Width; x++)
        {
            double cr = -2.0 + 3.0 * x / (Width - 1);
            double zr = 0, zi = 0;
            int it = 0;
            while (it < MaxIter && zr * zr + zi * zi <= 4.0)
            {
                double t = zr * zr - zi * zi + cr;
                zi = 2 * zr * zi + ci;
                zr = t;
                it++;
            }
            image[y * Width + x] = it;
        }
    }

    // ---------- Task 2: static block decomposition ----------
    static void StaticWorker(int id)
    {
        int rowsPerWorker = (Height + numThreads - 1) / numThreads;
        int start = id * rowsPerWorker;                     // this worker's contiguous block of rows
        int end = Math.Min(start + rowsPerWorker, Height);

        for (int y = start; y < end; y++) ComputeRow(y);

        unitsDone[id] = 1;                                  // one block
        rowsDone[id] = Math.Max(0, end - start);
        finishMs[id] = clock.Elapsed.TotalMilliseconds;
    }

    // ---------- Task 3: dynamic work queue (self-scheduling) ----------
    static void DynamicWorker(int id)
    {
        int units = 0, rows = 0;
        while (true)
        {
            // atomically claim the next unit: rows [start, start + Chunk)
            int start = Interlocked.Add(ref nextRow, Chunk) - Chunk;
            if (start >= Height) break;                     // the queue is empty
            int end = Math.Min(start + Chunk, Height);

            for (int y = start; y < end; y++) ComputeRow(y);
            units++;
            rows += end - start;
        }
        unitsDone[id] = units;
        rowsDone[id] = rows;
        finishMs[id] = clock.Elapsed.TotalMilliseconds;
    }

    static (double wall, double[] finish, int[] units, int[] rows, long checksum) RunOnce(Action<int> worker)
    {
        Array.Clear(image);
        nextRow = 0;
        finishMs = new double[numThreads];
        unitsDone = new int[numThreads];
        rowsDone = new int[numThreads];

        Thread[] threads = new Thread[numThreads];
        for (int t = 0; t < numThreads; t++)
        {
            int id = t;                                     // private copy for the lambda
            threads[t] = new Thread(() => worker(id));
        }

        clock.Restart();
        foreach (Thread th in threads) th.Start();
        foreach (Thread th in threads) th.Join();
        double wall = clock.Elapsed.TotalMilliseconds;

        return (wall, finishMs, unitsDone, rowsDone, Checksum());
    }

    static long Checksum()
    {
        long sum = 0;
        for (int i = 0; i < image.Length; i++) sum += (long)image[i] * (i % 9973 + 1);
        return sum;
    }

    static void Report(string name, Action<int> worker, double serialMs, long reference)
    {
        var best = RunOnce(worker);
        bool correct = best.checksum == reference;
        for (int r = 1; r < Runs; r++)
        {
            var run = RunOnce(worker);
            if (run.checksum != reference) correct = false;
            if (run.wall < best.wall) best = run;
        }

        for (int w = 0; w < numThreads; w++)
            Console.WriteLine($"[{name}] worker {w}: units={best.units[w],4} rows={best.rows[w],4}  finish={best.finish[w],9:F2} ms");

        double slowest = best.finish.Max(), fastest = best.finish.Min();
        double wasted = best.finish.Sum(f => slowest - f);
        double efficiency = 100.0 * serialMs / (numThreads * best.wall);
        Console.WriteLine($"{name,-8} wall={best.wall,9:F2} ms  imbalance={slowest / fastest,6:F2}  " +
                          $"wasted={wasted,9:F2} ms  efficiency={efficiency,6:F1} %  correct={(correct ? "YES" : "NO")}");
        Console.WriteLine();
    }

    static void Main(string[] args)
    {
        if (args.Length > 0) numThreads = int.Parse(args[0]);
        if (args.Length > 1) Chunk = int.Parse(args[1]);

        // sequential reference (run once untimed so the JIT has optimized ComputeRow)
        for (int y = 0; y < Height; y++) ComputeRow(y);
        Stopwatch sw = Stopwatch.StartNew();
        for (int y = 0; y < Height; y++) ComputeRow(y);
        double serialMs = sw.Elapsed.TotalMilliseconds;
        long reference = Checksum();

        // cost profile: time of the top, middle and bottom row
        double RowCost(int y) { var s = Stopwatch.StartNew(); ComputeRow(y); return s.Elapsed.TotalMilliseconds; }
        Console.WriteLine($"Mandelbrot {Width}x{Height}  max_iter={MaxIter}  threads={numThreads}  chunk={Chunk} rows  " +
                          $"ProcessorCount={Environment.ProcessorCount}  (best of {Runs} runs)");
        Console.WriteLine($"serial time={serialMs:F2} ms  row cost: top={RowCost(0):F3} ms  middle={RowCost(Height / 2):F3} ms  bottom={RowCost(Height - 1):F3} ms");
        Console.WriteLine();

        Report("static", StaticWorker, serialMs, reference);
        Report("dynamic", DynamicWorker, serialMs, reference);
    }
}