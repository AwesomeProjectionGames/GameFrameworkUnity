#nullable enable

using System;
using System.Collections.Generic;
using GameFramework;
using GameFramework.Dependencies;
using GameFramework.Events;
using GameFramework.Identification;

namespace UnityGameFrameworkImplementations.Core
{
    /// <summary>
    /// Push-based base implementation of <see cref="IGameState"/>.
    /// Collections (<see cref="Actors"/>, <see cref="Controllers"/>, <see cref="ActorsById"/>) are updated synchronously
    /// via <see cref="RegisterActor"/>, <see cref="UnregisterActor"/>, and <see cref="UpdateActorUuid"/>, while
    /// change notifications are batched and flushed in <see cref="LateUpdate"/>.
    /// </summary>
    public abstract class BaseGameState : NetBehaviour, IGameState, IEntityComponent
    {
        public IEntity Entity { get; set; } = null!;

        public IEnumerable<IController> Controllers => _controllers;
        public IEnumerable<IActor> Actors => _actors;
        public IReadOnlyDictionary<string, IActor> ActorsById => _actorsById;

        public event Action? OnControllersChanged;
        public event Action? OnActorsChanged;

        private readonly HashSet<IActor> _actors = new HashSet<IActor>();
        private readonly HashSet<IController> _controllers = new HashSet<IController>();
        private readonly Dictionary<string, IActor> _actorsById = new Dictionary<string, IActor>(StringComparer.Ordinal);
        private readonly Dictionary<IActor, string> _uuidByActor = new Dictionary<IActor, string>();

        private bool _actorsNotificationDirty;
        private bool _controllersNotificationDirty;

        public void RegisterActor(IActor actor)
        {
            if (actor == null) return;
            if (_actors.Add(actor))
            {
                _actorsNotificationDirty = true;
                if (actor is IController ctrl && _controllers.Add(ctrl))
                {
                    _controllersNotificationDirty = true;
                }
            }
            UpdateActorUuid(actor, actor.UUID);
        }

        public void UnregisterActor(IActor actor)
        {
            if (actor == null) return;
            if (_uuidByActor.Remove(actor, out string oldUuid))
            {
                if (_actorsById.TryGetValue(oldUuid, out var current) && ReferenceEquals(current, actor))
                {
                    _actorsById.Remove(oldUuid);
                }
            }

            if (_actors.Remove(actor))
            {
                _actorsNotificationDirty = true;
                if (actor is IController ctrl && _controllers.Remove(ctrl))
                {
                    _controllersNotificationDirty = true;
                }
            }
        }

        public void UpdateActorUuid(IActor actor, string newUuid)
        {
            if (actor == null) return;
            if (_uuidByActor.TryGetValue(actor, out string oldUuid) && !string.Equals(oldUuid, newUuid, StringComparison.Ordinal))
            {
                if (_actorsById.TryGetValue(oldUuid, out var current) && ReferenceEquals(current, actor))
                {
                    _actorsById.Remove(oldUuid);
                }
            }

            if (!string.IsNullOrEmpty(newUuid))
            {
                _uuidByActor[actor] = newUuid;
                _actorsById[newUuid] = actor;
            }
            else
            {
                _uuidByActor.Remove(actor);
            }
        }

        protected virtual void LateUpdate()
        {
            FlushNotifications();
        }

        public void FlushNotifications()
        {
            if (_actorsNotificationDirty)
            {
                _actorsNotificationDirty = false;
                OnActorsChanged?.Invoke();
                Entity?.GlobalEventDispatcher()?.Publish(new OnActorsListChanges());
            }

            if (_controllersNotificationDirty)
            {
                _controllersNotificationDirty = false;
                OnControllersChanged?.Invoke();
                Entity?.GlobalEventDispatcher()?.Publish(new OnControllersListChanges());
            }
        }

        public T GetByID<T>(string id) where T : IHaveUUID
        {
            if (!string.IsNullOrEmpty(id) && _actorsById.TryGetValue(id, out var actor) && actor is T typed)
            {
                return typed;
            }
            return default!;
        }
    }
}
