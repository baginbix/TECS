using TECS.Resources;
using TECS.Scheduler.Labels;
using TECS.States;

namespace TECS.Scheduler
{
    public class Schedulers : IResource
    {
        public readonly Dictionary<Type, IScheduler> schedulers = new();
        public int Version{get; private set;} = 1;

        public Schedulers(StateRegistry stateRegistry)
        {
            schedulers[typeof(Startup)] = new StandardScheduler();
            schedulers[typeof(StateTransition)] = new StateTransitionSchedule(stateRegistry);
            schedulers[typeof(PreUpdate)] = new StandardScheduler();
            schedulers[typeof(Update)] = new StandardScheduler();
            schedulers[typeof(StateUpdate)] = new  StateUpdateSchedule(stateRegistry);
            schedulers[typeof(PostUpdate)] = new StandardScheduler();
        }

        public void SetScheduler<TSchedule>(IScheduler scheduler)
        {
            schedulers[typeof(TSchedule)] = scheduler;
            Version++;
        }
    }
}
