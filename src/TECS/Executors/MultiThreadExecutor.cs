using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Dynamic;
using System.Runtime.ExceptionServices;
using System.Threading;
using TECS.Commands;

namespace TECS.Executors
{
    public class MultiThreadExecutor : IExecutor, IDisposable
    {
        private readonly Thread[] _workers;
        private readonly BlockingCollection<SystemNode> _ready = new(new ConcurrentQueue<SystemNode>());

        private readonly CountdownEvent _barrier = new(0);
        private volatile ECS? _engine;
        private int _aborted;

        private Exception? _firstFailure;

        public int WorkerCount => _workers.Length;

        private int _disposed = 0;

        public MultiThreadExecutor(int workerCount)
        {
            if(workerCount <= 0)
            {
                throw new ArgumentOutOfRangeException("workerCount",$"MultiThreadExecutor::ctor - WorkerCount provided is {workerCount}. WorkerCount must be at least 1.");
            }
            _workers = new Thread[workerCount];
            for (int i = 0; i < workerCount; i++)
            {
                _workers[i] = new Thread(WorkerLoop) { 
                    IsBackground = true, // app shutdown must not hang on workers
                    Name = $"TECS Worker {i + 1}"
                };
                _workers[i].Start();
            }
        }

        public void Execute(List<SystemNode> systems, ECS ecs)
        {
            if(systems.Count == 0)
            {
                return;
            }
            _engine = ecs;
            _aborted = 0;
            _firstFailure = null;

            _barrier.Reset(systems.Count);
            foreach (var system in systems)
            {
                system.CurrentDependencyCount = system.InitialDependencyCount;
            }

            foreach (var system in systems)
            {
                if (system.InitialDependencyCount == 0)
                {
                    _ready.Add(system);
                }
            }

            _barrier.Wait();

            if (_firstFailure is not null)
            {
                for(int i = 0; i < systems.Count; i++)
                {
                    systems[i].CommandBuffer.Clear();
                }
                ExceptionDispatchInfo.Capture(_firstFailure).Throw();
            }

            for(int i = 0; i < systems.Count; i++)
            {
                systems[i].CommandBuffer.Flush(ecs);
            }
        }

        private void WorkerLoop()
        {
            foreach(var node in _ready.GetConsumingEnumerable())
            {
                try
                {
                    RunSystem(node);

                    foreach(var dependent in node.Dependents)
                    {
                        if (Interlocked.Decrement(ref dependent.CurrentDependencyCount) == 0)
                        {
                            _ready.Add(dependent);
                        }
                    }
                    
                }
                finally
                {
                    _barrier.Signal();
                }

            }
        }

        private void RunSystem(SystemNode node)
        {
            if(Volatile.Read(ref _aborted) == 1)
            {
                return;
            }  

            try
            {
                node.System.System.Run(_engine!, node.CommandBuffer, node.System.LastRunTick);
                node.System.LastRunTick = _engine!.GlobalTick;
            }
            catch (Exception e)
            {
                Interlocked.CompareExchange(ref _firstFailure, e, null);
                Volatile.Write(ref _aborted, 1);
            }
        }

        public void Dispose()
        {
            if(Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }
            _ready.CompleteAdding();
            foreach (var worker in _workers)
            {
                worker.Join();
            }
            _barrier.Dispose();
            _ready.Dispose();
        }
    }
}
