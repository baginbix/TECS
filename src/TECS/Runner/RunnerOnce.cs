using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TECS.Commands;
using TECS.Scheduler;
using TECS.Systems;

namespace TECS.Runner
{
    /// <summary>
    /// Runs the program once, then it's done.
    /// </summary>
    public class RunnerOnce : IRunner
    {
        private IScheduler _scheduler;
        bool initialized = false;
        private ECS ecs;

        public void Run(App app)
        {
            if (!initialized)
            {
                ecs = app.ecs;
                ecs.InsertResource<Time.Time>();
                initialized = true;
                _scheduler = ecs.GetResource<MainScheduler>().GetResource();
            }
            _scheduler.Run(ecs);
            ecs.Flush();
            ecs.NextTick();
        }
    }
}
