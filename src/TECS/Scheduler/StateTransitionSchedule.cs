using TECS.Commands;
using TECS.States;

namespace TECS.Scheduler;

public class StateTransitionSchedule(StateRegistry registry) : IScheduler
{
    private readonly CommandBuffer _cmd = new();
    public void Run(ECS ecs)
    {
        foreach(var state in registry.Managers)
        {
            state.ProcessTransitions(ecs, _cmd);
        }

        _cmd.Flush(ecs);
    }
}
