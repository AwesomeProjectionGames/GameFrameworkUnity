#nullable enable

using System;
using System.Collections.Generic;
using AwesomeProjectionCoreUtils.Extensions;
using GameFramework;
using GameFramework.Dependencies;
using GameFramework.Events;
using GameFramework.Identification;
using GameFramework.Persistence;
using MemoryPack;
using UnityEngine;
using UnityGameFrameworkImplementations.BaseImplementation.Persistence;

namespace UnityGameFrameworkImplementations.Core
{
    /// <summary>
    /// Base Actor class handling common setup:
    /// - Registers components in a container
    /// - Provides event bus and transform access
    /// - Handles owner changes and ownership events (providing abstract method to implement networking where needed)
    /// - Handles full state snapshot capture and restoration via ISerializedObject and MemoryPack
    /// 
    /// No networking logic; just shared Actor functionality.
    /// </summary>
    public abstract class AbstractActor : NetEntity, IPersistentActor
    {
        [HideInInspector]
        [SerializeField] private string resourcePath = "";

        [Tooltip("If false, this actor is excluded from world savegame snapshots (e.g., transient VFX or helper actors).")]
        [SerializeField] private bool persistent = true;

        /// <summary>
        /// Whether this actor should be captured and restored by world persistence.
        /// </summary>
        public bool IsPersistent => persistent;

        /// <summary>
        /// The path to load this actor's prefab from a Resources folder (without extension),
        /// allowing it to be instantiated at runtime via Resources.Load.
        /// Automatically populated by <see cref="ActorPostprocessor"/> when the prefab is in a Resources folder.
        /// </summary>
        public string ResourcePath
        {
            get => resourcePath;
            set => resourcePath = value;
        }

        public IActor? Owner => _owner;
        
        public abstract string UUID { get; }
        public event Action? OnAnyOwnerChanged;
        public event Action? OnOwnerChanged;
        
        protected IActor? _owner;

        /// <summary>
        /// When false (local/non-networked actors), <see cref="AbstractActor"/> registers and unregisters itself
        /// with <see cref="IGameState"/> in <see cref="OnEnable"/> / <see cref="OnDisable"/> / <see cref="OnDestroy"/>.
        /// Networked subclasses override this to return true and drive registration from network spawn/despawn.
        /// </summary>
        protected virtual bool UsesNetworkLifecycle => false;

        protected virtual void OnEnable()
        {
            if (!UsesNetworkLifecycle)
            {
                this.GameMode()?.CurrentGameState?.RegisterActor(this);
            }
        }

        protected virtual void OnDisable()
        {
            if (!UsesNetworkLifecycle)
            {
                this.GameMode()?.CurrentGameState?.UnregisterActor(this);
            }
        }

        public override void OnDestroy()
        {
            if (!UsesNetworkLifecycle)
            {
                this.GameMode()?.CurrentGameState?.UnregisterActor(this);
            }
            base.OnDestroy();
        }
        
        /// <summary>
        /// Try to add a new actor as a parent owner.
        /// Can fail if not permitted (like, not the network owner of this object)
        /// </summary>
        public abstract void SetOwner(IActor newOwner);
        
        /// <summary>
        /// Try to remove the direct owner of this pawn.
        /// Can fail if not permitted (like, not the network owner of this object)
        /// </summary>
        public abstract void RemoveOwner();
        
        /// <summary>
        /// Call this to change UUID if permitted.
        /// Should be done close to spawning / actor instantiation.
        /// Can fail if not permitted (like, not the network owner of this object)
        /// </summary>
        /// <param name="newUUID">The new UUID to apply</param>
        /// <returns>True if the changed has been applyed or scheduled, false if any error prevented this to happen</returns>
        public abstract bool TryToChangeUUID(string newUUID);
        
        /// <summary>
        /// Call when direct owner changed. It will rewire events and fire OnOwnerChanged.
        /// </summary>
        /// <param name="lastOwner">The last owner. Can be null</param>
        /// <param name="newOwner">The new owner. Can be null</param>
        protected virtual void OnOwnerDidChange(IActor? lastOwner, IActor? newOwner)
        {
            OnOwnerChanged?.Invoke();
            if (lastOwner.IsAlive())
            {
                lastOwner.OnAnyOwnerChanged -= HandleAnyOwnerChange;
            }

            if (newOwner.IsAlive())
            {
                newOwner.OnAnyOwnerChanged += HandleAnyOwnerChange;
            }
            
            OnAnyOwnerChanged?.Invoke();
            if(_owner.IsAlive())
            {
                OnOwned(_owner!);
            }
            else
            {
                OnUnowned();
            }
            
            HandleAnyOwnerChange();
        }
        
        /// <summary>
        /// Called for everybody, when this actor gets owned by a new owner.
        /// </summary>
        /// <param name="newOwner">The new owner actor.</param>
        protected virtual void OnOwned(IActor newOwner)
        {
            EventDispatcher.Publish(new OnActorOwnedEvent(this));
        }
        
        /// <summary>
        /// Called for everybody, when this actor loses its owner actor.
        /// </summary>
        protected virtual void OnUnowned()
        {
            EventDispatcher.Publish(new OnActorUnownedEvent(this));
        }

        /// <summary>
        /// For 'nested' ownership scenarios, signal that you want to give back ownership to the previous owner in the chain.
        /// For example, exiting a vehicle could give back ownership to the player that owned the vehicle.
        /// </summary>
        public void GiveBackOwnership()
        {
            EventDispatcher.Publish(new OnActorWantsToGiveBackOwnershipEvent(this));
        }

        /// <summary>
        /// Called when any owner in parenting hierarchy changed.
        /// Should be used to update network ownership-dependent logic (with (this as IActor).Controller?.Machine),
        /// because the only one controller can own a chain of actors.
        /// </summary>
        protected virtual void HandleAnyOwnerChange()
        {
            
        }
        
        /// <summary>
        /// Compare two IHaveUUID, only by UUID string
        /// </summary>
        /// <param name="other">The other to compare with</param>
        /// <returns>True if same</returns>
        public virtual bool Equals(IHaveUUID? other)
        {
            if (other == null) return false;
            return UUID == other.UUID;
        }

        #region State Persistence (ISerializedObject via MemoryPack)
        /// <summary>
        /// Serializes the state of all sibling components implementing <see cref="ISerializedObject"/>
        /// into a version-tolerant MemoryPack <see cref="EntityStateBlob"/> payload via <see cref="EntityStateSerializer"/>.
        /// Excludes <c>this</c> to avoid recursion.
        /// </summary>
        public virtual byte[] Serialize()
        {
            return EntityStateSerializer.Serialize(ComponentsContainer, this);
        }

        /// <summary>
        /// Deserializes and restores state to matching sibling <see cref="ISerializedObject"/> components
        /// from a MemoryPack <see cref="EntityStateBlob"/> payload via <see cref="EntityStateSerializer"/>.
        /// </summary>
        public virtual void Deserialize(byte[] serializedData)
        {
            EntityStateSerializer.Deserialize(ComponentsContainer, serializedData, this);
        }

        /// <summary>
        /// Executes Pass 2 reference linking (<see cref="ISerializedObjectLinker"/>) on all sibling components.
        /// </summary>
        public virtual void LinkSerializedReferences(IIDRegistry registry)
        {
            EntityStateSerializer.Link(ComponentsContainer, registry, this);
        }

        /// <inheritdoc />
        public virtual void ResolveReferences(IIDRegistry registry)
        {
            LinkSerializedReferences(registry);
        }
        #endregion
    }
}
