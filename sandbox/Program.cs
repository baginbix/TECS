// ============================================================================
// PerfStat harness for TECS queries — one variant per process.
//
// Why this exists: BenchmarkDotNet measures TIME. This harness exists to be
// run under `perf stat`, so hardware counters (cache misses, branch misses,
// dTLB) are attributable to exactly one query variant per process. BDN spawns
// a child process per benchmark case, which makes wrapping the whole run in
// perf useless — you'd profile the tooling and every case mixed together.
//
// Put this in its own console project that references TECS (not in the BDN
// project — a project can only have one entry point).
//
// Usage (one measurement per command, one variant per run):
//
//   dotnet run -c Release -- 1        # variants: 1, 2, 3, with, without, both, avx
//   perf stat -e cycles,instructions,cache-misses,dTLB-load-misses,branch-misses \
//       dotnet run -c Release -- 2
//
// Optional, kills core-migration noise:
//   taskset -c 2 dotnet run -c Release -- 2
//
// (DOTNET_PerfMapEnabled=1 is only needed for `perf record`, not `perf stat`.)
//
// Design notes:
// - Query enumerators are constructed FRESH PER RUN, matching a real frame
//   (new enumerator every frame). The first entities of each run are
//   page-cache misses by design. Do NOT hoist the enumerator out of the loop
//   unless you deliberately want the best-case number.
// - Every variant's result flows into `checksum`, printed at process exit.
//   That observable use is what stops the JIT from eliminating the loops.
// - The `sum += item.p.X` read adds one (cache-hot) load per entity, same for
//   every variant, so cross-variant comparisons stay fair. BDN doesn't have
//   it; expect BDN's Mean to be a hair faster than this harness's number.
// - Every variant asserts its expected entity count (filter sizes are exact:
//   50% With, 75% Without, 25% both). A wrong count is a real query bug
//   (off-by-one, stale refs after array growth), not a bench problem.
// - gen0 collection count during the timed section is printed and MUST be 0;
//   per-run allocation would make cache-miss counts meaningless.
// - Warmup (200 runs) gets methods to tier-1 and lets PGO settle before the
//   counters start. Setup + warmup are a small fraction of process runtime,
//   so their counter pollution is negligible.
// - Entity layout mirrors EcsBenchmarks.Setup exactly (same component insert
//   order, same tag densities), so ns/run here should match BDN's Mean
//   within noise.
// ============================================================================

using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using TECS;
using TECS.Commands;
using TECS.Query;

namespace PerfStatHarness;

public struct Position { public float X; public float Y; }
public struct Velocity { public float Dx; public float Dy; }
public record struct Component3(float Value1, float Value2, float Value3);
public struct IsPlayer { }
public struct IsFrozen { }

[Query]
public ref struct Query1 { public ref Position p; }

[Query]
public ref struct Query2 { public ref Position p; public ref readonly Velocity v; }

[Query]
public ref struct Query3 { public ref Position p; public ref readonly Velocity v; public ref readonly Component3 c; }

[Query]
[With<IsPlayer>]
public ref struct QueryWith { public ref Position p; }

[Query]
[Without<IsFrozen>]
public ref struct QueryWithout { public ref Position p; }

[Query]
[With<IsPlayer>]
[Without<IsFrozen>]
public ref struct QueryWithAndWithout { public ref Position p; }

public static class Program
{
    private const int EntityCount = 100_000;
    private const int ExpectedAll = EntityCount;
    private const int ExpectedWith = EntityCount / 2;         // i % 2 == 0
    private const int ExpectedWithout = 3 * EntityCount / 4;  // i % 4 != 0
    private const int ExpectedBoth = EntityCount / 4;         // i % 2 == 0 && i % 4 != 0

    private const int WarmupRuns = 200;
    private const int TimedRuns = 1_000;

    private static double checksum; // observable sink; printed at process exit

    public static void Main(string[] args)
    {
        string variant = args.Length > 0 ? args[0] : "2";

        // ---- setup (untimed) ----
        var ecs = new ECS();
        var cmd = new CommandBuffer();
        for (int i = 0; i < EntityCount; i++)
        {
            var e = cmd.SpawnEntity()
                .With(new Position { X = 0, Y = 0 })
                .With(new Velocity { Dx = 1f, Dy = 1f })
                .With(new Component3 { Value1 = 1f, Value2 = 1f, Value3 = 1f });
            if (i % 2 == 0) cmd.InsertComponent(e, new IsPlayer());
            if (i % 4 == 0) cmd.InsertComponent(e, new IsFrozen());
        }
        cmd.Flush(ecs);

        // ---- warmup (untimed): tiered compilation, PGO, branch predictors ----
        for (int i = 0; i < WarmupRuns; i++)
            checksum += RunVariant(variant, ecs);

        // ---- timed ----
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        int gen0Before = GC.CollectionCount(0);
        long start = Stopwatch.GetTimestamp();

        for (int i = 0; i < TimedRuns; i++)
            checksum += RunVariant(variant, ecs);

        long elapsed = Stopwatch.GetTimestamp() - start;
        int gen0Delta = GC.CollectionCount(0) - gen0Before;

        double nsPerRun = elapsed * 1_000_000_000.0 / Stopwatch.Frequency / TimedRuns;
        Console.WriteLine($"variant: {variant}");
        Console.WriteLine($"per-run: {nsPerRun:F0} ns ({nsPerRun / 1000.0:F2} us) over {TimedRuns} runs");
        Console.WriteLine($"gen0 collections during timing: {gen0Delta}  (must be 0)");
        Console.WriteLine($"checksum: {checksum}");
    }

    private static double RunVariant(string variant, ECS ecs) => variant switch
    {
        "1" => RunQuery1(ecs),
        "2" => RunQuery2(ecs),
        "3" => RunQuery3(ecs),
        "with" => RunQueryWith(ecs),
        "without" => RunQueryWithout(ecs),
        "both" => RunQueryBoth(ecs),
        "avx" => RunAvx(ecs),
        _ => throw new ArgumentException($"unknown variant '{variant}'"),
    };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQuery1(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<Query1>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedAll);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQuery2(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<Query2>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += item.v.Dx;
            item.p.Y += item.v.Dy;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedAll);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQuery3(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<Query3>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += item.v.Dx * item.c.Value1;
            item.p.Y += item.v.Dy * item.c.Value2;
            item.p.X += item.v.Dx * item.c.Value3;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedAll);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQueryWith(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<QueryWith>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedWith);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQueryWithout(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<QueryWithout>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedWithout);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunQueryBoth(ECS ecs)
    {
        double sum = 0;
        int count = 0;
        var query = new Query<QueryWithAndWithout>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
            sum += item.p.X;
            count++;
        }
        Ensure(count, ExpectedBoth);
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RunAvx(ECS ecs)
    {
        var positionSet = CollectionsMarshal.AsSpan(ecs.GetSparseSet<Position>().GetDense());
        var velocitySet = CollectionsMarshal.AsSpan(ecs.GetSparseSet<Velocity>().GetDense());

        var posSpan = MemoryMarshal.Cast<Position, float>(positionSet);
        var velSpan = MemoryMarshal.Cast<Velocity, float>(velocitySet);

        int i = 0;
        for (; i <= posSpan.Length - 8; i += 8)
        {
            var pVec = Vector256.LoadUnsafe(ref posSpan[i]);
            var vVec = Vector256.LoadUnsafe(ref velSpan[i]);
            Vector256.Add(pVec, vVec).StoreUnsafe(ref posSpan[i]);
        }

        // Scalar tail without the pairing assumption — safe for any Length
        // (the BDN version indexes i+1 and breaks on odd lengths).
        for (; i < posSpan.Length; i++)
            posSpan[i] += velSpan[i];

        double sum = 0;
        for (int j = 0; j < posSpan.Length; j += 2)
            sum += posSpan[j];
        return sum;
    }

    private static void Ensure(int count, int expected)
    {
        if (count != expected)
            throw new InvalidOperationException(
                $"query saw {count} entities, expected {expected} — this is a query bug, not a bench problem");
    }
}