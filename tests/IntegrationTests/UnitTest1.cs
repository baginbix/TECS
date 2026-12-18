using System.Diagnostics;
using TECS;
using TECS.Commands;
using TECS.Query;
using TECS.Resources;
using TECS.Runner;
using TECS.Scheduler.Labels;
using TECS.Systems;

namespace IntegrationTests;
    public enum MockStates
    {
        Start,
        Enter,
        Exit,
    }

    public class Tracker
{
    public int x;
}

    public struct MockComponent
    {
        public Tracker t;
    }
    [Query]
    public ref struct MockQuery
    {
        public ref MockComponent comp;   
    }

public class UnitTest1
{
    static Tracker tracker = new Tracker{x = 0};
    [System]
    public static void TestSystem_IncreaseByOne(Query<MockQuery> mocks)
    {
        Debug.Print(".... Running Update ....");
        foreach (var c in mocks)
        {
            c.comp.t.x++;
        }
    }

    [System]
    public static void TestSystem_Initialize(CommandBuffer cmd)
    {
        Debug.Print("Running Init....");
        cmd.SpawnEntity().With(new MockComponent { t = tracker });
    }

    [Fact]
    public void StateTransitionEnter_SystemShouldRun_FirstFrame()
    {
        var app = new App();
        app.AddState(MockStates.Enter);
        app.AddSystem<Startup>(TestSystem_Initialize);
        app.AddSystemOnEnter(MockStates.Enter,TestSystem_IncreaseByOne);
        app.SetRunner(new RunnerOnce());
        app.Run();
        int expectedValue = 1;
        Assert.Equal(expectedValue, tracker.x);
    }
}
