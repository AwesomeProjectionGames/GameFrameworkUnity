#nullable enable

using System.Collections.Generic;
using MemoryPack;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Flat, schema-free persistence envelope for a single entity (actor, controller, pawn, or GameMode).
    /// Replaces per-component SaveData DTOs with a two-level map:
    /// <c>SerializedTypeId -&gt; (SaveKey -&gt; MemoryPack payload bytes)</c>.
    /// </summary>
    [MemoryPackable(GenerateType.VersionTolerant)]
    public partial class EntityStateSnapshot
    {
        /// <summary>
        /// Maps each component's stable <see cref="GameFramework.Dependencies.SerializedTypeIdAttribute.Id"/>
        /// to its persisted field payloads keyed by <see cref="GameFramework.Persistence.IPersistentField.SaveKey"/>.
        /// </summary>
        [MemoryPackOrder(0)]
        public Dictionary<string, Dictionary<string, byte[]>> Components = new();
    }
}
