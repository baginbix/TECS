

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TECS.Commands
{
    public class ComponentQueue<T> : ICommandQueue
    where T : struct
    {
       private struct Command
        {
            public T Component;
            public Entity Entity;
            public bool isInsert;
        }

        private readonly List<Command> commands = new();

        public void Insert(in T component, Entity entity)
        {
            commands.Add(new Command { Component = component, Entity = entity, isInsert = true });
        }

        public void Remove(Entity entity)
        {
            commands.Add(new Command { Component = default(T), Entity = entity, isInsert = false });
        }

        public void Flush(ECS ecs, ReadOnlySpan<Entity > mappedIDs)
        {
            foreach(ref readonly var command in CollectionsMarshal.AsSpan(commands) )
            {
                var entity = CommandBuffer.Resolve(command.Entity, mappedIDs);
                if(command.isInsert)
                {
                    ecs.InsertComponent(entity, command.Component);
                }
                else
                {
                    ecs.RemoveComponent<T>(entity);
                }
            }
        }

        public void Clear() => commands.Clear();

    }
}