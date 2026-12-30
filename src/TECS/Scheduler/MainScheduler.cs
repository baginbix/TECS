using TECS.Resources;

namespace TECS.Scheduler
{
    public class MainScheduler : IResource, IScheduler
    {
        private bool _initialized;
        private int _cachedVersion = 0;
        private int _cachedRegistryVesion = 0;
        private IScheduler[] _startupPhases = [];
        private IScheduler[] _framePhases = [];

        public void Run(ECS ecs)
        {
            var order = ecs.GetResource<MainScheduleOrder>().GetResource();
            var registry = ecs.GetResource<Schedulers>().GetResource();
            if (_cachedVersion != order.Version || registry.Version != _cachedRegistryVesion)
            {
                RebuildCache(registry, order);
            }

            if (!_initialized)
            {
                for (int i = 0; i < _startupPhases.Length; i++)
                {
                    _startupPhases[i].Run(ecs);
                }

                _initialized = true;
            }

            for (int i = 0; i < _framePhases.Length; i++)
            {
                _framePhases[i].Run(ecs);
            }
        }

        private void RebuildCache(Schedulers registry, MainScheduleOrder order)
        {
            _startupPhases = Resolve(order.StartupOrder, registry.schedulers);
            _framePhases = Resolve(order.FrameOrder, registry.schedulers);
            _cachedVersion = order.Version;
            _cachedRegistryVesion = registry.Version;
        }

        private static IScheduler[] Resolve(IReadOnlyList<Type> labels, Dictionary<Type, IScheduler> registry)
        {
            var result = new IScheduler[labels.Count];
            for (int i = 0; i < labels.Count; i++)
            {
                result[i] = registry[labels[i]];
            }
            return result;
        }

    }
}
