using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TECS;
using TECS.Commands;

namespace TECS.Executors;

public class SingleThreadExecutor : IExecutor
{
    public void Execute(List<SystemNode> systems, ECS ecs)
    {
        try
        {
            foreach (var system in systems)
            {
                system.System.System.Run(ecs, system.CommandBuffer, system.System.LastRunTick);
                system.System.LastRunTick = ecs.GlobalTick;
            }
        }
        catch
        {
            foreach (var system in systems)
            {
                system.CommandBuffer.Clear();
            }
            throw;
        }

        foreach(var system in systems)
        {
            system.CommandBuffer.Flush(ecs);
        }
        
        
    }
}
