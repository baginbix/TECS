using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using TECS.Resources;
using TECS.Scheduler.Labels;

namespace TECS.Scheduler
{
    public sealed class MainScheduleOrder : IResource
    {
        private readonly List<Type> _startupOrder = [typeof(Startup)];
        public readonly List<Type> _frameOrder = [
            typeof(PreUpdate),
            typeof(StateTransition),
            typeof(PreUpdate),
            typeof(Update),
            typeof(StateUpdate),
            typeof(PostUpdate),
        ];

        public int Version {get; private set;} = 1;

        public IReadOnlyList<Type> StartupOrder => _startupOrder;

        public IReadOnlyList<Type> FrameOrder => _frameOrder;

        public void InsertBefore<TTarget, TNew>() => InsertRelative(_frameOrder, typeof(TTarget), typeof(TNew), offset: 0);
        public void InsertAfter<TTarget, TNew>() => InsertRelative(_frameOrder, typeof(TTarget), typeof(TNew), offset: 1);
        public void InsertStartupAfter<TTarget, TNew>() => InsertRelative(_startupOrder, typeof(TTarget), typeof(TNew), offset: 0);
    
        private void InsertRelative(List<Type> list, Type target, Type newPhase, int offset)
        {
            int index = list.IndexOf(target);
            if(index < 0)
            {
                throw new InvalidOperationException($"Schedule '{target.Name}' is not in the execution order.");
            }
            list.Insert(index+offset, newPhase);
            Version++;
        }
    }
}