#nullable enable

using System;
using System.Collections.Generic;
using AwesomeProjectionCoreUtils.Extensions;
using GameFramework.Dependencies;
using GameFramework.Identification;
using MemoryPack;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Shared O(1) aggregation helper used by both <see cref="UnityGameFrameworkImplementations.Core.AbstractActor"/>
    /// and GameModes to serialize, deserialize, and link all sibling <see cref="ISerializedObject"/> components
    /// registered in an <see cref="IComponentsContainer"/>.
    ///
    /// <para><b>Key Format:</b> 32-bit composite key = <c>(TypeHash &lt;&lt; 4) | (InstanceIndex &amp; 0x0F)</c>.
    /// TypeHash uses <see cref="SerializedTypeIdAttribute"/> if present, falling back to
    /// <see cref="TypeExtensions.GetDeterministicTypeHash"/>. Supports up to 16 sibling components of the same type.</para>
    /// </summary>
    public static class EntityStateSerializer
    {
        private static readonly Dictionary<Type, uint> KeyCache = new Dictionary<Type, uint>();

        /// <summary>
        /// Returns a deterministic 32-bit persistence key for <paramref name="type"/>, honoring
        /// <see cref="SerializedTypeIdAttribute"/> when present.
        /// </summary>
        public static uint GetTypeKey(Type type)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));

            if (KeyCache.TryGetValue(type, out uint cached))
            {
                return cached;
            }

            var attr = (SerializedTypeIdAttribute?)Attribute.GetCustomAttribute(type, typeof(SerializedTypeIdAttribute), inherit: false);
            uint key = attr != null ? attr.Id.GetDeterministicHashCode() : type.GetDeterministicTypeHash();
            KeyCache[type] = key;
            return key;
        }

        /// <summary>
        /// Captures every <see cref="ISerializedObject"/> in <paramref name="container"/> (excluding <paramref name="exclude"/>)
        /// into a MemoryPack-serialized <see cref="EntityStateBlob"/>.
        /// </summary>
        public static byte[] Serialize(IComponentsContainer container, object? exclude = null)
        {
            var components = container.GetComponents<ISerializedObject>();
            var typeCounts = new Dictionary<uint, uint>();
            var blob = new EntityStateBlob
            {
                Components = new Dictionary<uint, ComponentBlob>(components.Count)
            };

            for (int i = 0; i < components.Count; i++)
            {
                ISerializedObject comp = components[i];
                if (ReferenceEquals(comp, exclude)) continue;

                uint compositeKey = ComputeCompositeKey(comp.GetType(), typeCounts);
                byte[] payload = comp.Serialize();
                blob.Components[compositeKey] = new ComponentBlob
                {
                    Version = comp.SerializationVersion,
                    Data = payload ?? Array.Empty<byte>()
                };
            }

            return MemoryPackSerializer.Serialize(blob);
        }

        /// <summary>
        /// Restores every matching <see cref="ISerializedObject"/> in <paramref name="container"/>
        /// (excluding <paramref name="exclude"/>) from a MemoryPack-serialized <see cref="EntityStateBlob"/>.
        /// Unknown keys in the blob are silently ignored (removed components); missing keys keep defaults (new components).
        /// </summary>
        public static void Deserialize(IComponentsContainer container, byte[]? serializedData, object? exclude = null)
        {
            if (serializedData == null || serializedData.Length == 0) return;

            EntityStateBlob? blob = MemoryPackSerializer.Deserialize<EntityStateBlob>(serializedData);
            if (blob?.Components == null || blob.Components.Count == 0) return;

            var components = container.GetComponents<ISerializedObject>();
            var typeCounts = new Dictionary<uint, uint>();

            for (int i = 0; i < components.Count; i++)
            {
                ISerializedObject comp = components[i];
                if (ReferenceEquals(comp, exclude)) continue;

                uint compositeKey = ComputeCompositeKey(comp.GetType(), typeCounts);
                if (blob.Components.TryGetValue(compositeKey, out ComponentBlob? compBlob) && compBlob != null)
                {
                    try
                    {
                        comp.Deserialize(compBlob.Data, compBlob.Version);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError($"[{nameof(EntityStateSerializer)}] Failed to deserialize component '{comp.GetType().FullName}' (v{compBlob.Version}): {ex}");
                    }
                }
            }
        }

        /// <summary>
        /// Executes Pass 2 (<see cref="ISerializedObjectLinker.ResolveReferences"/>) on every linker component
        /// in <paramref name="container"/> (excluding <paramref name="exclude"/>).
        /// </summary>
        public static void Link(IComponentsContainer container, IIDRegistry registry, object? exclude = null)
        {
            var linkers = container.GetComponents<ISerializedObjectLinker>();
            for (int i = 0; i < linkers.Count; i++)
            {
                ISerializedObjectLinker linker = linkers[i];
                if (ReferenceEquals(linker, exclude)) continue;

                try
                {
                    linker.ResolveReferences(registry);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[{nameof(EntityStateSerializer)}] Failed to link component '{linker.GetType().FullName}': {ex}");
                }
            }
        }

        private static uint ComputeCompositeKey(Type type, Dictionary<uint, uint> typeCounts)
        {
            uint typeHash = GetTypeKey(type);
            uint instanceIndex = 0;
            if (typeCounts.TryGetValue(typeHash, out uint count))
            {
                instanceIndex = count;
                typeCounts[typeHash] = count + 1;
            }
            else
            {
                typeCounts[typeHash] = 1;
            }

            if (instanceIndex >= 16)
            {
                Debug.LogWarning($"[{nameof(EntityStateSerializer)}] More than 16 sibling components of type '{type.FullName}' on one entity; key collision will occur.");
            }

            return (typeHash << 4) | (instanceIndex & 0x0F);
        }
    }
}
