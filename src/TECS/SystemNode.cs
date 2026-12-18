using TECS.Commands;
using TECS.Systems;

namespace TECS
{
    public class SystemNode
    {
        public SystemItem System;
        public readonly List<SystemNode> Dependents = new();
        public readonly CommandBuffer CommandBuffer = new();
        public int InitialDependencyCount = 0;
        public int CurrentDependencyCount = 0;

        public SystemNode(SystemItem system)
        {
            System = system;
            InitialDependencyCount = 0;
        }
    }
}
