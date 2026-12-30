using TECS;
using TECS.Query;
using TECS.Scheduler.Labels;

namespace AllocDebug;

public struct Position
{
    public float X;
    public float Y;
}

[Query]
public ref struct Query1
{
    public ref Position p;
}

public static class DebugSystems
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
}

public static class Program
{
    public static void Main()
    {
        var app = new App();
        app.AddSystem<Update>(DebugSystems.ProcessOneComponent);

        // Optional: seed entities into app's internal ECS here (e.g. via your Startup stage
        // or app's ECS/World property) so ProcessOneComponent iterates real data.

        MeasureSingleRun("Run #1 (cold / first-time init)", app);
        MeasureSingleRun("Run #2 (steady-state single run)", app);
    }

    private static void MeasureSingleRun(string label, App app)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long threadBefore = GC.GetAllocatedBytesForCurrentThread();
        long totalBefore = GC.GetTotalAllocatedBytes(precise: true);

        // Runs all systems exactly once (RunnerOnce)
        app.Run();

        long threadAlloc = GC.GetAllocatedBytesForCurrentThread() - threadBefore;
        long totalAlloc = GC.GetTotalAllocatedBytes(precise: true) - totalBefore;

        Console.WriteLine(label);
        Console.WriteLine($"  Current thread: {threadAlloc:N0} B");
        Console.WriteLine($"  Total process:  {totalAlloc:N0} B (workers: {totalAlloc - threadAlloc:N0} B)");
    }
}
