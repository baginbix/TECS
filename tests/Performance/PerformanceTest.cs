using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using BenchmarkDotNet.Attributes;
using TECS;
using TECS.Commands;
using TECS.Query; // Ensure your Query namespace is included
using TECS.Scheduler.Labels;

namespace PerformanceTests;

public struct Position
{
    public float X;
    public float Y;
}

public struct Velocity
{
    public float Dx;
    public float Dy;
}

public record struct Component3(float Value1, float Value2, float Value3);

// --- Tag Components for Filtering ---
public struct IsPlayer { }

public struct IsFrozen { }

// --- Source-Generated Queries ---
[Query]
public ref struct Query1
{
    public ref Position p;
}

[Query]
public ref struct Query2
{
    public ref Position p;
    public ref readonly Velocity v;
}

[Query]
public ref struct Query3
{
    public ref Position p;
    public ref readonly Velocity v;
    public ref readonly Component3 c;
}

[Query]
[With<IsPlayer>]
public ref struct QueryWith
{
    public ref Position p;
}

[Query]
[Without<IsFrozen>]
public ref struct QueryWithout
{
    public ref Position p;
}

[Query]
[With<IsPlayer>]
[Without<IsFrozen>]
public ref struct QueryWithAndWithout
{
    public ref Position p;
}

// --- Benchmark System ---
public static class BenchmarkSystems
{
    [System]
    public static void ProcessOneComponent(Query<Query1> query)
    {
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
    }

    [System]
    public static void Setup(CommandBuffer cmd)
    {
        for (int i = 0; i < 100_000; i++)
        {
            var e = cmd.SpawnEntity()
                .With(new Position { X = 0, Y = 0 })
                .With(new Velocity { Dx = 1f, Dy = 1f })
                .With(
                    new Component3
                    {
                        Value1 = 1f,
                        Value2 = 1f,
                        Value3 = 1f,
                    }
                );

            if (i % 2 == 0) // 50% of entities
            {
                cmd.InsertComponent(e, new IsPlayer());
            }

            if (i % 4 == 0) // 25% of entities
            {
                cmd.InsertComponent(e, new IsFrozen());
            }
        }
    }
}

/// <summary>
/// Guest 3762 - 
/// Goblin 1739 - 
/// Grinner 5592 -
/// Spindle 6413 -
/// LUmbar 1347
/// Puddle 3973
/// 
/// 9218
/// </summary>

// This attribute tells BDN to track every single byte allocated
[MemoryDiagnoser]
[DisassemblyDiagnoser(printSource: true, maxDepth: 2)]
public class EcsBenchmarks
{
    private App app;
    private ECS ecs;
    private CommandBuffer cmd;

    // Isolated world + buffer for warm insert/destroy benchmarks so query benchmarks stay untouched
    private ECS _warmEcs;
    private CommandBuffer _warmCmd;
    private Entity[] _warmEntities;

    [Params(100_000)]
    public int EntityCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        // Initialize the App, and grab its internal ECS for the other benchmarks
        app = new App();
        ecs = new ECS();
        cmd = new CommandBuffer();

        for (int i = 0; i < EntityCount; i++)
        {
            var e = cmd.SpawnEntity()
                .With(new Position { X = 0, Y = 0 })
                .With(new Velocity { Dx = 1f, Dy = 1f })
                .With(
                    new Component3
                    {
                        Value1 = 1f,
                        Value2 = 1f,
                        Value3 = 1f,
                    }
                );

            if (i % 2 == 0) // 50% of entities
            {
                cmd.InsertComponent(e, new IsPlayer());
            }

            if (i % 4 == 0) // 25% of entities
            {
                cmd.InsertComponent(e, new IsFrozen());
            }
        }

        cmd.Flush(ecs);

        // Register the benchmark system
        app.AddSystem<Startup>(BenchmarkSystems.Setup);
        app.AddSystem<Update>(BenchmarkSystems.ProcessOneComponent);

        // Pre-warm dedicated ECS + CommandBuffer pools to EntityCount capacity
        _warmEcs = new ECS();
        _warmCmd = new CommandBuffer();
        _warmEntities = new Entity[EntityCount];

        for (int i = 0; i < EntityCount; i++)
        {
            var e = _warmEcs.CreateEntity();
            _warmEntities[i] = e;
            _warmCmd.InsertComponent(e, new Position { X = i, Y = i });
            _warmCmd.InsertComponent(e, new Velocity { Dx = 1f, Dy = 1f });
        }
        _warmCmd.Flush(_warmEcs);

        for (int i = 0; i < EntityCount; i++)
        {
            _warmCmd.DestroyEntity(_warmEntities[i]);
        }
        _warmCmd.Flush(_warmEcs);
        // Run setup
        app.Run();
    }

    // --- Entity Insertion & Allocation Benchmarks ---

    [Benchmark]
    public ECS DirectInsert_Cold()
    {
        var world = new ECS();
        for (int i = 0; i < EntityCount; i++)
        {
            var e = world.CreateEntity();
            world.InsertComponent(e, new Position { X = i, Y = i });
            world.InsertComponent(e, new Velocity { Dx = 1f, Dy = 1f });
        }
        return world;
    }

    [Benchmark]
    public ECS CommandBufferSpawn_Cold()
    {
        var world = new ECS();
        var buffer = new CommandBuffer();
        for (int i = 0; i < EntityCount; i++)
        {
            buffer.SpawnEntity()
                .With(new Position { X = i, Y = i })
                .With(new Velocity { Dx = 1f, Dy = 1f });
        }
        buffer.Flush(world);
        return world;
    }

    [Benchmark]
    public void DirectInsertAndDestroy_Warm()
    {
        for (int i = 0; i < EntityCount; i++)
        {
            var e = _warmEcs.CreateEntity();
            _warmEntities[i] = e;
            _warmEcs.InsertComponent(e, new Position { X = i, Y = i });
            _warmEcs.InsertComponent(e, new Velocity { Dx = 1f, Dy = 1f });
        }

        for (int i = 0; i < EntityCount; i++)
        {
            _warmEcs.DestroyEntity(_warmEntities[i]);
        }
    }

    [Benchmark]
    public void CommandBufferInsertAndDestroy_Warm()
    {
        for (int i = 0; i < EntityCount; i++)
        {
            var e = _warmEcs.CreateEntity();
            _warmEntities[i] = e;
            _warmCmd.InsertComponent(e, new Position { X = i, Y = i });
            _warmCmd.InsertComponent(e, new Velocity { Dx = 1f, Dy = 1f });
        }
        _warmCmd.Flush(_warmEcs);

        for (int i = 0; i < EntityCount; i++)
        {
            _warmCmd.DestroyEntity(_warmEntities[i]);
        }
        _warmCmd.Flush(_warmEcs);
    }

    // --- Query Iteration Benchmarks ---

    [Benchmark]
    public void IterateSystemOneComponent()
    {
        // Benchmarks the entire App system runner pipeline!
        app.Run();
        /*
        var query = new Query<Query1>(ecs, 0);
        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
        */
    }


    [Benchmark]
    public void IterateOneComponent()
    {
        var query = new Query<Query1>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
    }

    [Benchmark]
    public void IterateTwoComponents()
    {
        var query = new Query<Query2>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += item.v.Dx;
            item.p.Y += item.v.Dy;
        }
    }

    [Benchmark]
    public void IterateThreeComponents()
    {
        var query = new Query<Query3>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += item.v.Dx * item.c.Value1;
            item.p.Y += item.v.Dy * item.c.Value2;
            item.p.X += item.v.Dx * item.c.Value3;
        }
    }

    [Benchmark]
    public void IterateWithFilter()
    {
        var query = new Query<QueryWith>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
    }

    [Benchmark]
    public void IterateWithoutFilter()
    {
        var query = new Query<QueryWithout>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
    }

    [Benchmark]
    public void IterateWithAndWithoutFilter()
    {
        var query = new Query<QueryWithAndWithout>(ecs, 0);

        foreach (var item in query)
        {
            item.p.X += 1;
            item.p.Y += 1;
        }
    }

    [Benchmark]
    public void IterateSparseSetAVX()
    {
        var positionSet = CollectionsMarshal.AsSpan(ecs.GetSparseSet<Position>().GetDense());
        var velocitySet = CollectionsMarshal.AsSpan(ecs.GetSparseSet<Velocity>().GetDense());

        var posSpan = MemoryMarshal.Cast<Position, float>(positionSet);
        var velSpan = MemoryMarshal.Cast<Velocity, float>(velocitySet);

        int i = 0;
        for (; i <= posSpan.Length - 8; i += 8)
        {
            Vector256<float> pVec = Vector256.LoadUnsafe(ref posSpan[i]);
            Vector256<float> vVec = Vector256.LoadUnsafe(ref velSpan[i]);

            Vector256<float> result = Vector256.Add(pVec, vVec);

            result.StoreUnsafe(ref posSpan[i]);
        }

        for (; i < posSpan.Length; i += 2)
        {
            posSpan[i] += velSpan[i];
            posSpan[i + 1] += velSpan[i + 1];
        }
    }
}
