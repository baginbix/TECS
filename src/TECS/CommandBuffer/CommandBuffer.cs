using System.Diagnostics;
using System.Runtime.InteropServices;
using TECS.Components;
using TECS.Entities;

namespace TECS.Commands;

public class CommandBuffer
{

    private int spawnCount;
    private readonly List<Entity> destroys = new();
    private readonly List<Entity> mapped = new();

    private ICommandQueue?[] queues = new ICommandQueue?[16];
    private readonly List<ICommandQueue> activeCommands = new();

    private bool dirty;

    public bool IsEmpty => !dirty;

    public void DestroyEntity(Entity entity){
        dirty = true;
        destroys.Add(entity);
    }

    public EntityBuilder SpawnEntity()
    {
        dirty = true;
        spawnCount++;
        return new EntityBuilder(this, new Entity(-spawnCount, 0));
    }

    public void InsertComponent<T>(Entity entity,T component)
    where T : struct
    {
        dirty = true;
        var queue = GetQueue<T>();
        queue.Insert(component, entity);
    }

    public void RemoveComponent<T>(Entity entity)
    where T : struct
    {
        dirty = true;
        GetQueue<T>().Remove(entity);
    }

    public void Flush(ECS ecs){

        if (!dirty)
        {
            return;
        }
        
        for(int i = 0; i < spawnCount; i++)
        {
            mapped.Add(ecs.CreateEntity());
        }

        var map = CollectionsMarshal.AsSpan(mapped);

        for (int i = 0; i < activeCommands.Count; i++)
        {
            activeCommands[i].Flush(ecs, map);
        }

        foreach(var entity in destroys)
        {
            ecs.DestroyEntity(Resolve(entity, map));
        }

        Clear();
    }

    public void Clear()
    {
        spawnCount = 0;
        mapped.Clear();
        destroys.Clear();
        for(int i = 0; i < activeCommands.Count; i++)
        {
            activeCommands[i].Clear();
        }

        dirty = false;
    }
    internal static Entity Resolve(Entity entity, ReadOnlySpan<Entity> map)
    {
        if(entity.Id >= 0)
        {
            return entity;    
        }

        int index = -entity.Id -1;
        Debug.Assert(index < map.Length, "Fake entity does not belong to this CommandBuffer.");
        return map[index];
    }

    private ComponentQueue<T> GetQueue<T>()
        where T: struct
    {
        int id = ComponentID<T>.Value;
        if(id < queues.Length && queues[id] is {} existing)
        {
            return (ComponentQueue<T>) existing;
        }
        return CreateQueue<T>(id);
    }

    private ComponentQueue<T> CreateQueue<T>(int id)
        where T: struct
    {
        if(id >= queues.Length)
        {
            Array.Resize(ref queues, Math.Max(id + 1, queues.Length * 2));
        }

        var queue = new ComponentQueue<T>();
        queues[id] = queue;
        activeCommands.Add(queue);
        return queue;
    }
}
