using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TECS.Commands;
using TECS.States;

namespace TECS.Scheduler
{
    public class StateUpdateSchedule(StateRegistry registry) : IScheduler
    {
        private readonly CommandBuffer _cmd = new();
        public void Run(ECS ecs)
        {
            foreach(var state in registry.Managers)
            {
                state.RunActiveState(ecs, _cmd);
            }
            _cmd.Flush(ecs);
        }

        
    }
}