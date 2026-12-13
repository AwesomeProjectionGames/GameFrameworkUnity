using System;
using System.Collections.Generic;
using GameFramework;
using GameFramework.Bus;
using UnityEngine;

namespace UnityGameFrameworkImplementations.Communications
{
    /// <summary>
    /// A deferred implementation of IEventBus, slightly
    /// Events published here are QUEUED and only executed when Update() is called (safely with try/catch for each event).
    /// Optimized to avoid boxing struct events.
    /// </summary>
    public class DeferredEventBus : IEventBus, ITickable
    {
        // ---------------------------------------------------------
        // Inner Logic: Type-Agnostic Queue Interface
        // ---------------------------------------------------------
        private interface IDeferredEventQueue
        {
            bool IsDirty { get; set; }

            /// <summary>
            /// Flushes the queue and invokes the delegates found in the subscription map.
            /// </summary>
            void Dispatch(Dictionary<Type, Delegate> subscriptions);
            
            /// <summary>
            /// Clears any pending events without invoking them.
            /// </summary>
            void Clear();
        }

        // ---------------------------------------------------------
        // Inner Logic: Type-Specific Queue Implementation
        // ---------------------------------------------------------
        private class DeferredEventQueue<T> : IDeferredEventQueue
        {
            private readonly Queue<T> _queue = new Queue<T>();
            public bool IsDirty { get; set; }

            public void Enqueue(T item)
            {
                _queue.Enqueue(item);
            }

            public void Dispatch(Dictionary<Type, Delegate> subscriptions)
            {
                // If the queue is empty, do nothing
                if (_queue.Count == 0) return;

                // 1. Check if anyone is actually listening
                Delegate baseDelegate = null;
                Action<T> typedDelegate = null;

                if (subscriptions.TryGetValue(typeof(T), out baseDelegate))
                {
                    typedDelegate = (Action<T>)baseDelegate;
                }

                // 2. Process the queue
                // Note: We use a while loop to handle the current batch.
                // If a handler publishes a new event of Type T immediately, 
                // it will be added to the queue and processed in THIS frame 
                // (Breadth-first recursion).
                while (_queue.Count > 0)
                {
                    T eventItem = _queue.Dequeue();

                    // If no one is listening, we just dequeued and discarded. That's fine.
                    if (typedDelegate == null) continue;

                    try
                    {
                        // Invoke the multicast delegate
                        typedDelegate(eventItem);
                    }
                    catch (Exception e)
                    {
                        // Log the error so you can fix the bug, but don't crash the game
                        UnityEngine.Debug.LogError($"Error processing event {typeof(T).Name}: {e}");
                        UnityEngine.Debug.LogException(e);
                    }
                }
            }

            public void Clear()
            {
                _queue.Clear();
            }
        }

        // ---------------------------------------------------------
        // Main Bus Logic
        // ---------------------------------------------------------

        private readonly Dictionary<Type, Delegate> _subscriptions;
        
        // Map Type -> Queue for fast lookup during Publish
        private readonly Dictionary<Type, IDeferredEventQueue> _queuesMap;
        
        // List of Queues that actually received events since the last Tick
        private readonly List<IDeferredEventQueue> _dirtyQueues;
        private bool _isScheduled;

        public DeferredEventBus(int initialCapacity = 16)
        {
            _subscriptions = new Dictionary<Type, Delegate>(initialCapacity);
            _queuesMap = new Dictionary<Type, IDeferredEventQueue>(initialCapacity);
            _dirtyQueues = new List<IDeferredEventQueue>(4);
        }

        public void Subscribe<T>(Action<T> handler)
        {
            var type = typeof(T);

            if (_subscriptions.TryGetValue(type, out var existingDelegate))
            {
                _subscriptions[type] = Delegate.Combine(existingDelegate, handler);
            }
            else
            {
                _subscriptions[type] = handler;
            }
        }

        public void Unsubscribe<T>(Action<T> handler)
        {
            var type = typeof(T);
            if (_subscriptions.TryGetValue(type, out var existingDelegate))
            {
                var newDelegate = Delegate.Remove(existingDelegate, handler);
                if (newDelegate == null)
                {
                    _subscriptions.Remove(type);
                }
                else
                {
                    _subscriptions[type] = newDelegate;
                }
            }
        }

        private static readonly List<DeferredEventBus> DirtyBuses = new List<DeferredEventBus>(32);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => DirtyBuses.Clear();

        public static void TickAll(float deltaTime)
        {
            if (DirtyBuses.Count == 0) return;

            for (int i = 0; i < DirtyBuses.Count; i++)
            {
                DirtyBuses[i].Tick(deltaTime);
            }

            DirtyBuses.Clear();
        }

        public void Publish<T>(T eventItem)
        {
            var type = typeof(T);

            if (!_queuesMap.TryGetValue(type, out var buffer))
            {
                buffer = new DeferredEventQueue<T>();
                _queuesMap[type] = buffer;
            }

            ((DeferredEventQueue<T>)buffer).Enqueue(eventItem);

            if (!buffer.IsDirty)
            {
                buffer.IsDirty = true;
                _dirtyQueues.Add(buffer);
            }

            if (!_isScheduled)
            {
                _isScheduled = true;
                DirtyBuses.Add(this);
            }
        }

        public void Clear()
        {
            _subscriptions.Clear();

            foreach (var queue in _queuesMap.Values)
            {
                queue.IsDirty = false;
                queue.Clear();
            }

            _queuesMap.Clear();
            _dirtyQueues.Clear();
            _isScheduled = false;
        }

        public void Tick(float deltaTime)
        {
            _isScheduled = false;
            if (_dirtyQueues.Count == 0) return;

            for (int i = 0; i < _dirtyQueues.Count; i++)
            {
                var queue = _dirtyQueues[i];
                queue.IsDirty = false;
                queue.Dispatch(_subscriptions);
            }

            _dirtyQueues.Clear();
        }
    }
}