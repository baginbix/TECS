using System.Data.Common;
using System.Diagnostics;
using TECS.Commands;
using TECS.Executors;
using TECS.Plugins;
using TECS.Query;
using TECS.Resources;
using TECS.Runner;
using TECS.Scheduler;
using TECS.Scheduler.Labels;
using TECS.States;
using TECS.Systems;

namespace TECS;

public delegate void SystemDelegate<T>(Query<T> query)
    where T : allows ref struct;

public abstract class SystemBinding
{
    public Type[] Reads { get; protected set; } = Array.Empty<Type>();
    public Type[] Writes { get; protected set; } = Array.Empty<Type>();
    public abstract void Run(ECS ecs, CommandBuffer cmd, uint lastRunTick);
}

public partial class App
{
    internal ECS ecs;

    //private SystemManager systemManager;

    private bool run = true;

    private bool Initialized = false;

    private IRunner _runner;
    private IScheduler _scheduler;
    public IScheduler Scheduler => _scheduler;
    private readonly StateRegistry _stateRegistry = new();
    private readonly Schedulers _schedulers;
    private readonly MainScheduleOrder _scheduleOrder = new();

    public App()
    {
        ecs = new ECS();
        _runner = new RunnerOnce();

        var rootScheduler = new MainScheduler();
        _scheduler = rootScheduler;
        AddResource(rootScheduler);

        _schedulers = new Schedulers(_stateRegistry);
        AddResource(_schedulers);
        AddResource(_scheduleOrder);
        AddResource(_stateRegistry);
    }

    public App SetRunner(IRunner runner)
    {
        _runner = runner;
        return this;
    }

    public App SetRunner(Action<App> runner)
    {
        _runner = new LambdaRunner(runner);
        return this;
    }

    public App AddState<TState>(TState startState)
        where TState : struct, Enum
    {
        var stateManager = new StateManager<TState>(startState);
        //systemManager.AddStateManager(stateManager)
        ecs.InsertResource(stateManager);
        _stateRegistry.AddManager(stateManager);
        return this;
    }

    public App AddPlugin<TPlugin>()
        where TPlugin : IPlugin, new()
    {
        IPlugin plugin = new TPlugin();
        plugin.Build(this);
        return this;
    }

    public App AddPlugin(IPlugin plugin)
    {
        plugin.Build(this);
        return this;
    }

    public App AddSystemBinding<TSchedule>(SystemBinding systemBinding)
    {
        if(ecs.GetResource<Schedulers>().GetResource().schedulers[typeof(TSchedule)] is ISystemScheduler scheduler)
        {
            Debug.Print($"Adding {systemBinding.GetType().Name}..");
            scheduler.AddSystem(systemBinding);
        }
        else
        {
            //TODO: Change this to a Result<T, Error> because fuck exceptions
            throw new KeyNotFoundException();
        }
        return this;
    }

    public App AddSystemOnEnter<TState>(TState state, SystemBinding binding)
        where TState : struct, Enum
    {
        var stateManager = ecs.GetResource<StateManager<TState>>().GetResource();
        /*
        (
            (StateSchedule)
                ecs.GetResource<Schedulers>().GetResource().schedulers[typeof(StateTransition)]
        ).AddManager(stateManager);
        */
        stateManager.AddEnterSystem(state, binding);
        return this;
    }

    public App AddSystemOnUpdate<TState>(TState state, SystemBinding binding)
        where TState : struct, Enum
    {
        var stateManager = ecs.GetResource<StateManager<TState>>().GetResource();

        var schedulers = ecs.GetResource<Schedulers>().GetResource();
        //((StateSchedule)schedulers.schedulers[typeof(StateTransition)]).AddManager(stateManager);
        stateManager.AddUpdateSystem(state, binding);
        return this;
    }

    public App AddSystemOnExit<TState>(TState state, SystemBinding binding)
        where TState : struct, Enum
    {
        var stateManager = ecs.GetResource<StateManager<TState>>().GetResource();
        /*
        (
            (StateSchedule)
                ecs.GetResource<Schedulers>().GetResource().schedulers[typeof(StateTransition)]
        ).AddManager(stateManager);
        */
        stateManager.AddExitSystem(state, binding);
        return this;
    }

    public App AddResource<TResource>(TResource resource)
        where TResource : IResource
    {
        ecs.InsertResource(resource);
        return this;
    }

    public App AddResource(IResource resource)
    {
        ecs.InsertResource(resource);
        return this;
    }

    public IScheduler GetScheduler<TSchedule>()
    {
        Schedulers schedulers = ecs.GetResource<Schedulers>();
        return schedulers.schedulers[typeof(TSchedule)];
    }

    public App SetExecutorForScheduler<TSchedule>(IExecutor executor)
    {
        
        if(ecs.GetResource<Schedulers>().GetResource().schedulers[typeof(TSchedule)] is ISystemScheduler scheduler)
        {
            scheduler.SetExecutor(executor);
        }
        else
        {
            Debug.Print($"TECS::App.SetExcecutorForScheduler<{typeof(TSchedule)}> is not a scheduler that has an executor");
        }

        return this;
    }


    public App SetScheduler<TSchedule>(IScheduler scheduler)
    {   
        Schedulers schedulers = ecs.GetResource<Schedulers>();
        schedulers.SetScheduler<TSchedule>(scheduler);
        return this; 
    }

    public void RunLoop()
    {
        if (Initialized)
        {
            throw new Exception("App is already running!");
        }
        Time.Time timeResource = new Time.Time();
        ecs.InsertResource(timeResource);

        //systemManager.OnStart();
        Initialized = true;
        Stopwatch stopwatch = Stopwatch.StartNew();
        long lastTick = stopwatch.ElapsedTicks;
        while (run)
        {
            long currentTick = stopwatch.ElapsedTicks;
            timeResource.DeltaTime = (float)(currentTick - lastTick) / Stopwatch.Frequency;
            timeResource.TotalTime = (float)stopwatch.Elapsed.TotalSeconds;
            lastTick = currentTick;

            Run();
        }
    }

    public void Run()
    {
        _runner.Run(this);
    }
}
