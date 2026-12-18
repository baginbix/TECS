using TECS.Executors;
using TECS.Systems;

namespace TECS.Scheduler
{
    /// <summary>
    /// IScheduler decides how systems are grouped in a phase.
    /// If you want multi-threading you might need to check read/writes of systems
    /// </summary>
    public interface IScheduler
    {
        void Run(ECS ecs);
    }

    public interface ISystemScheduler : IScheduler
    {
        void AddSystem(SystemBinding system);
        void SetExecutor(IExecutor executor);
    }
}
