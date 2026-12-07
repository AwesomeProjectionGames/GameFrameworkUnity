#nullable enable

using System;
using System.Collections.Generic;
using MemoryPack;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Root MemoryPack payload for a full host-authoritative world savegame.
    /// </summary>
    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class WorldSnapshot
    {
        [MemoryPackOrder(0)]
        public SnapshotHeader Header = new SnapshotHeader();

        /// <summary>
        /// Serialized <see cref="EntityStateBlob"/> of the active GameMode entity (e.g., GlobalMissionManager).
        /// </summary>
        [MemoryPackOrder(1)]
        public byte[] GameModeState = Array.Empty<byte>();

        /// <summary>
        /// Persistent world actors (both scene-placed and dynamically spawned), excluding player controllers and player bodies.
        /// </summary>
        [MemoryPackOrder(2)]
        public List<ActorSnapshot> Actors = new List<ActorSnapshot>();

        /// <summary>
        /// Tombstones of scene-placed actors (by deterministic UUID) that existed in the initial scene
        /// but were destroyed before capture.
        /// </summary>
        [MemoryPackOrder(3)]
        public List<string> DestroyedSceneActors = new List<string>();

        /// <summary>
        /// Saved state for connected players and any pending offline players preserved from previous loads.
        /// </summary>
        [MemoryPackOrder(4)]
        public List<PlayerSnapshot> Players = new List<PlayerSnapshot>();
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class SnapshotHeader
    {
        [MemoryPackOrder(0)]
        public string GameVersion = string.Empty;

        [MemoryPackOrder(1)]
        public string SceneName = string.Empty;

        [MemoryPackOrder(2)]
        public long SavedAtUtcTicks;

        [MemoryPackOrder(3)]
        public double PlayTimeSeconds;
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class ActorSnapshot
    {
        [MemoryPackOrder(0)]
        public string Uuid = string.Empty;

        [MemoryPackOrder(1)]
        public string ResourcePath = string.Empty;

        [MemoryPackOrder(2)]
        public bool IsSceneObject;

        [MemoryPackOrder(3)]
        public Vector3 Position;

        [MemoryPackOrder(4)]
        public Quaternion Rotation = Quaternion.identity;

        /// <summary>
        /// Serialized <see cref="EntityStateBlob"/> produced by <see cref="EntityStateSerializer"/>.
        /// </summary>
        [MemoryPackOrder(5)]
        public byte[] State = Array.Empty<byte>();
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class PlayerSnapshot
    {
        [MemoryPackOrder(0)]
        public string PlayerKey = string.Empty;

        [MemoryPackOrder(1)]
        public ActorSnapshot Controller = new ActorSnapshot();

        [MemoryPackOrder(2)]
        public ActorSnapshot? Body;
    }

    /// <summary>
    /// Version-tolerant container holding every sibling <see cref="GameFramework.Dependencies.ISerializedObject"/>
    /// payload for a single entity, keyed by composite (TypeHash &lt;&lt; 4 | InstanceIndex).
    /// </summary>
    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class EntityStateBlob
    {
        [MemoryPackOrder(0)]
        public Dictionary<uint, ComponentBlob> Components = new Dictionary<uint, ComponentBlob>();
    }

    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class ComponentBlob
    {
        [MemoryPackOrder(0)]
        public ushort Version;

        [MemoryPackOrder(1)]
        public byte[] Data = Array.Empty<byte>();
    }
}
