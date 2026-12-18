using System.Runtime.InteropServices;
using TECS.Commands;
using TECS.Components;
using TECS.Event;
using TECS.Event;
using TECS.Queries;
using TECS.Resources;
using TECS.Result;
using TECS.Systems;

namespace TECS
{
    public enum ResourceStatus
    {
        Success,
        None,
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public class ECSSystemAttribute : Attribute { }

    public interface IEngine
    {
        EventWriter<TEvent> GetEventWriter<TEvent>()
            where TEvent : struct;
        EventReader<TEvent> GetEventReader<TEvent>()
            where TEvent : struct;
        OptionMut<T> QueryComponent<T>(Entity entity)
            where T : struct;
        Option<T> QueryReadonlyComponent<T>(Entity entity)
            where T : struct;
        ref T GetResource<T>()
            where T : IResource;
        T GetTResourceMut<T>()
            where T : IResource;
    }

    public class ECS
    {
        public Tick GlobalTick { get; private set; } = 1;
        EntityManager entityManager;
        ISparseSet[] components;
        List<ISparseSet> activePools;

        Dictionary<Type, IResourceStorage> resources;

        Dictionary<Type, IEventWriter> cachedWriters;
        Dictionary<(Type systemType, Type eventType), IEventReader> cachedReaders;
        EventManager eventManager = new();

        List<CommandBuffer> _buffers = new();

        [ThreadStatic]
        private static Type activeSystem;

        [ThreadStatic]
        private static ulong currentSystemLastTick = 0;

        bool stop = false;

        public ECS()
        {
            int maxEntityCount = 1000;
            components = new ISparseSet[100];
            activePools = new List<ISparseSet>(16);
            entityManager = new();
            resources = new();
            cachedWriters = new Dictionary<Type, IEventWriter>();
            cachedReaders = new Dictionary<(Type systemType, Type eventType), IEventReader>();
        }

        public void NextTick()
        {
            GlobalTick++;
        }

        public void SetActiveSystem(Type system) => activeSystem = system;

        public void SetLastSystemTick(Tick tick) => currentSystemLastTick = tick;

        public Entity CreateEntity()
        {
            Entity entity = entityManager.GetId();

            return entity;
        }

        public bool IsEntityAlive(Entity entity)
        {
            return entityManager.IsAlive(entity);
        }

        public void InsertResource<T>(T newResource)
            where T : IResource
        {
            resources.Add(typeof(T), new ResourceStorage<T>(newResource));
        }
        public void InsertResource<T>()
            where T : IResource, new()
        {
            resources.Add(typeof(T), new ResourceStorage<T>(new T()));
        }

        public ResourceStorage<T> GetResource<T>()
            where T : IResource
        {
            return (ResourceStorage<T>)resources[typeof(T)];
        }

        public Option<T> TryGetResource<T>()
        {
            if (resources.TryGetValue(typeof(T), out var value))
            {
                var storage = (ResourceStorage<T>)value;
                ref var result = ref storage.GetResource();
                return new Option<T>(ref result);
            }

            return Option<T>.None();
        }

        public ResourceStorage<T> GetResourceMut<T>()
            where T : IResource
        {
            var value = (ResourceStorage<T>)resources[typeof(T)];
            value.UpdateLastTick(GlobalTick);
            return value;
        }

        public OptionMut<T> TryGetResourceMut<T>()
        {
            if (resources.TryGetValue(typeof(T), out var value))
            {
                var storage = value as ResourceStorage<T>;
                storage.UpdateLastTick(GlobalTick);
                return new OptionMut<T>(ref storage.GetResource());
            }
            return OptionMut<T>.None();
        }

        /*
          public StateManager<T> GetState<T>()
              where T : IResource
          {
              return (StateManager<T>)resources[typeof(StateManager<T>)].GetResource();
          }*/

        public void InsertComponent<T>(Entity entityId, T component)
            where T : struct
        {
            SparseSet<T> set = GetOrCreateSet<T>();

            set.Add(entityId, component, GlobalTick);
        }

        public SparseSet<T> GetOrCreateSet<T>()
            where T : struct
        {
            int typeID = ComponentID<T>.Value;

            if (typeID >= components.Length)
            {
                int newSize = Math.Max(typeID + 1, components.Length * 2);
                Array.Resize(ref components, newSize);
            }

            ISparseSet pool = components[typeID];
            if (pool is null)
            {
                var newSet = new SparseSet<T>(1000);
                components[typeID] = newSet;
                activePools.Add(newSet);
                return newSet;
            }

            return (SparseSet<T>)pool;
        }

        public List<T> QueryComponent<T>()
            where T : struct
        {
            return GetOrCreateSet<T>().GetDense();
        }

        public EntityQueryData<T, E, K> QueryEntity<T, E, K>(Entity entity)
            where T : struct
            where E : struct
            where K : struct
        {
            var optT = GetOrCreateSet<T>().GetValue(entity, GlobalTick);
            var optE = GetOrCreateSet<E>().GetValue(entity, GlobalTick);
            var optK = GetOrCreateSet<K>().GetValue(entity, GlobalTick);

            if (optT.IsNone || optE.IsNone || optK.IsNone)
            {
                return EntityQueryData<T, E, K>.None;
            }
            EntityQueryData<T, E, K> data = new(
                ref optT.Unwrap(),
                ref optE.Unwrap(),
                ref optK.Unwrap()
            );
            return data;
        }

        public void DestroyEntity(Entity entity)
        {

            // If the entity is already dead make sure no structuralhanges are made
            if(!entityManager.IsAlive(entity)) return;
            var marshaled = CollectionsMarshal.AsSpan(activePools);
            foreach(var pool in marshaled)
            {
                pool.Remove(entity);
            }

            //Release ID back to EntityManager
            entityManager.Free(entity);
        }

        public void RemoveComponent<T>(Entity entityId)
            where T : struct
        {
            SparseSet<T> set = GetOrCreateSet<T>();
            set.Remove(entityId);
        }

        public OptionMut<T> QueryComponent<T>(Entity entity)
            where T : struct
        {
            var set = GetOrCreateSet<T>();
            return set.GetValue(entity, GlobalTick);
        }

        public Option<T> QueryReadonlyComponent<T>(Entity entity)
            where T : struct
        {
            return GetOrCreateSet<T>().GetReadonlyValue(entity);
        }

        public SparseSet<T> GetSparseSet<T>()
            where T : struct => GetOrCreateSet<T>();

        public List<T> GetComponentList<T>()
            where T : struct
        {
            return GetOrCreateSet<T>().GetDense();
        }

        [Obsolete("This method had been depracated. Use ECS.GetEventWriter()")]
        internal void SendEvent<TEvent>(in TEvent @event)
            where TEvent : struct
        {
            eventManager.SendEvent<TEvent>(in @event);
        }

        public EventWriter<TEvent> GetEventWriter<TEvent>()
            where TEvent : struct
        {
            if (!cachedWriters.TryGetValue(typeof(TEvent), out var writer))
            {
                writer = new EventWriter<TEvent>(eventManager);
                cachedWriters.Add(typeof(TEvent), writer);
            }
            return (EventWriter<TEvent>)writer;
        }

        public EventReader<TEvent> GetEventReader<TEvent>()
            where TEvent : struct
        {
            if (!cachedReaders.TryGetValue((activeSystem, typeof(TEvent)), out var reader))
            {
                reader = new EventReader<TEvent>(eventManager);
                cachedReaders.Add((activeSystem, typeof(TEvent)), reader);
            }

            return (EventReader<TEvent>)reader;
        }

        public void Flush()
        {
            foreach (var cmd in _buffers)
            {
                cmd.Flush(this);
            }
            _buffers.Clear();
            eventManager.Flush();
        }

        public void AddBuffer(CommandBuffer cmd)
        {
            lock (_buffers)
            {
                _buffers.Add(cmd);
            }
        }
    }
}
