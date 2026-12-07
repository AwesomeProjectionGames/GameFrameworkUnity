#nullable enable

using System;
using System.Collections.Generic;
using System.Reflection;
using GameFramework.Dependencies;
using GameFramework.Identification;
using GameFramework.Persistence;
using MemoryPack;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Cached reflection-based serializer that automatically discovers <see cref="IPersistentField"/> members
    /// on every component in an <see cref="IComponentsContainer"/> and serializes them into a flat
    /// <see cref="EntityStateSnapshot"/>. Eliminates boilerplate SaveData DTOs and manual serialization wiring.
    /// </summary>
    public static class EntityStateSerializer
    {
        private sealed class ComponentPlan
        {
            public readonly string TypeId;
            public readonly FieldInfo[] Fields;
            public readonly FieldInfo[] LinkerFields;
            public readonly bool HasLifecycle;

            public ComponentPlan(string typeId, FieldInfo[] fields, FieldInfo[] linkerFields, bool hasLifecycle)
            {
                TypeId = typeId;
                Fields = fields;
                LinkerFields = linkerFields;
                HasLifecycle = hasLifecycle;
            }
        }

        // Reflection plans are computed once per concrete component Type (null cached for non-persistent components).
        private static readonly Dictionary<Type, ComponentPlan?> PlanCache = new();

        // Clear static cache on Play Mode entry so Enter Play Mode Options (Domain Reload disabled) never reuse stale plans.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => PlanCache.Clear();

        /// <summary>
        /// Captures every <see cref="IPersistentField"/> on <paramref name="container"/> (and optional <paramref name="rootComponent"/>)
        /// into a MemoryPack-serialized <see cref="EntityStateSnapshot"/>. Returns an empty array if nothing was captured.
        /// </summary>
        public static byte[] Capture(IComponentsContainer container, object? rootComponent = null)
        {
            var snapshot = new EntityStateSnapshot();

            foreach (object comp in EnumerateUniqueComponents(container, rootComponent))
            {
                ComponentPlan? plan = GetOrBuildPlan(comp.GetType());
                if (plan == null) continue;

                Dictionary<string, byte[]>? fieldMap = null;
                var seenKeys = new HashSet<string>(StringComparer.Ordinal);

                for (int i = 0; i < plan.Fields.Length; i++)
                {
                    if (plan.Fields[i].GetValue(comp) is not IPersistentField field) continue;

                    if (!seenKeys.Add(field.SaveKey))
                    {
                        Debug.LogError($"[EntityStateSerializer] Duplicate SaveKey '{field.SaveKey}' on {comp.GetType().Name}.");
                        continue;
                    }

                    byte[] payload = field.CaptureBytes();
                    if (payload.Length == 0) continue;

                    fieldMap ??= new Dictionary<string, byte[]>(StringComparer.Ordinal);
                    fieldMap[field.SaveKey] = payload;
                }

                if (fieldMap != null)
                {
                    snapshot.Components[plan.TypeId] = fieldMap;
                }
            }

            return snapshot.Components.Count > 0
                ? MemoryPackSerializer.Serialize(snapshot)
                : Array.Empty<byte>();
        }

        /// <summary>
        /// Executes Pass 1 restoration on every persistent component in <paramref name="container"/>.
        /// Fields are restored in ascending <see cref="IPersistentField.RestoreOrder"/>; keys missing from the snapshot
        /// receive <see cref="Array.Empty{T}"/> so scene-placed actors reset any stale runtime state.
        /// </summary>
        public static void Restore(IComponentsContainer container, byte[]? data, object? rootComponent = null)
        {
            EntityStateSnapshot? snapshot = null;
            if (data is { Length: > 0 })
            {
                try
                {
                    snapshot = MemoryPackSerializer.Deserialize<EntityStateSnapshot>(data);
                }
                catch (MemoryPackSerializationException ex)
                {
                    Debug.LogError($"[EntityStateSerializer] Failed to deserialize EntityStateSnapshot: {ex.Message}");
                }
            }

            var orderedBuffer = new List<IPersistentField>(8);

            foreach (object comp in EnumerateUniqueComponents(container, rootComponent))
            {
                ComponentPlan? plan = GetOrBuildPlan(comp.GetType());
                if (plan == null) continue;

                Dictionary<string, byte[]>? fieldMap = null;
                snapshot?.Components.TryGetValue(plan.TypeId, out fieldMap);

                var lifecycle = plan.HasLifecycle ? comp as IPersistentLifecycle : null;
                lifecycle?.OnBeforeRestore();

                orderedBuffer.Clear();
                for (int i = 0; i < plan.Fields.Length; i++)
                {
                    if (plan.Fields[i].GetValue(comp) is IPersistentField field)
                    {
                        orderedBuffer.Add(field);
                    }
                }

                orderedBuffer.Sort((a, b) => a.RestoreOrder.CompareTo(b.RestoreOrder));

                for (int i = 0; i < orderedBuffer.Count; i++)
                {
                    IPersistentField field = orderedBuffer[i];
                    byte[] payload = fieldMap != null && fieldMap.TryGetValue(field.SaveKey, out byte[] bytes)
                        ? bytes
                        : Array.Empty<byte>();

                    // Isolate per-field schema mismatches so one refactored field never aborts loading the entire savegame.
                    try
                    {
                        field.RestoreBytes(payload);
                    }
                    catch (MemoryPackSerializationException ex)
                    {
                        Debug.LogError($"[EntityStateSerializer] Failed to restore '{plan.TypeId}.{field.SaveKey}': {ex.Message}");
                    }
                }

                lifecycle?.OnAfterRestore();
            }
        }

        /// <summary>
        /// Executes Pass 2 reference resolution (<see cref="IPersistentFieldLinker.ResolveReferences"/>) on every
        /// linker field discovered in <paramref name="container"/> once all actors and UUIDs are present in <paramref name="registry"/>.
        /// </summary>
        public static void Link(IComponentsContainer container, IIDRegistry registry, object? rootComponent = null)
        {
            foreach (object comp in EnumerateUniqueComponents(container, rootComponent))
            {
                ComponentPlan? plan = GetOrBuildPlan(comp.GetType());
                if (plan == null || plan.LinkerFields.Length == 0) continue;

                for (int i = 0; i < plan.LinkerFields.Length; i++)
                {
                    if (plan.LinkerFields[i].GetValue(comp) is IPersistentFieldLinker linker)
                    {
                        try
                        {
                            linker.ResolveReferences(registry);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogError($"[EntityStateSerializer] Failed to link '{plan.TypeId}' on {comp.GetType().Name}: {ex}");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Walks the full inheritance chain of <paramref name="type"/> up to <see cref="MonoBehaviour"/> / <see cref="object"/>
        /// and returns every instance field assignable to <see cref="IPersistentField"/>.
        /// </summary>
        public static FieldInfo[] GetPersistentFields(Type type)
        {
            // Walk the full inheritance chain with DeclaredOnly because Type.GetFields() omits private fields declared on base classes.
            var fields = new List<FieldInfo>();
            Type? cursor = type;
            while (cursor != null && cursor != typeof(MonoBehaviour) && cursor != typeof(object))
            {
                FieldInfo[] declared = cursor.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

                for (int i = 0; i < declared.Length; i++)
                {
                    if (typeof(IPersistentField).IsAssignableFrom(declared[i].FieldType))
                    {
                        fields.Add(declared[i]);
                    }
                }
                cursor = cursor.BaseType;
            }

            return fields.Count > 0 ? fields.ToArray() : Array.Empty<FieldInfo>();
        }

        private static ComponentPlan? GetOrBuildPlan(Type type)
        {
            if (PlanCache.TryGetValue(type, out ComponentPlan? cached))
                return cached;

            FieldInfo[] fields = GetPersistentFields(type);
            if (fields.Length == 0)
            {
                PlanCache[type] = null;
                return null;
            }

            string? typeId = ResolveSerializedTypeId(type);
            if (string.IsNullOrWhiteSpace(typeId))
            {
                Debug.LogError(
                    $"[EntityStateSerializer] '{type.Name}' declares {fields.Length} IPersistentField(s) " +
                    $"but is missing [SerializedTypeId(\"...\")]. Persistence skipped for this component.");
                PlanCache[type] = null;
                return null;
            }

            var linkers = new List<FieldInfo>();
            for (int i = 0; i < fields.Length; i++)
            {
                if (typeof(IPersistentFieldLinker).IsAssignableFrom(fields[i].FieldType))
                {
                    linkers.Add(fields[i]);
                }
            }

            var plan = new ComponentPlan(
                typeId!,
                fields,
                linkers.Count > 0 ? linkers.ToArray() : Array.Empty<FieldInfo>(),
                typeof(IPersistentLifecycle).IsAssignableFrom(type));

            PlanCache[type] = plan;
            return plan;
        }

        /// <summary>
        /// Resolves the most-derived <see cref="SerializedTypeIdAttribute"/> on <paramref name="type"/>
        /// or its base classes up to <see cref="MonoBehaviour"/> / <see cref="object"/>.
        /// </summary>
        /// <remarks>
        /// <see cref="SerializedTypeIdAttribute"/> intentionally sets <c>Inherited = false</c> so Editor validation
        /// (<c>TypeCache.GetTypesWithAttribute</c>) does not flag sibling concrete subclasses of an abstract persistent base
        /// (e.g. <c>GlobalMissionManager</c>) as duplicate IDs. Walking <see cref="Type.BaseType"/> here lets concrete
        /// subclasses inherit their base ID while still allowing a subclass to override it explicitly.
        /// </remarks>
        public static string? ResolveSerializedTypeId(Type type)
        {
            Type? cursor = type;
            while (cursor != null && cursor != typeof(MonoBehaviour) && cursor != typeof(object))
            {
                var attr = cursor.GetCustomAttribute<SerializedTypeIdAttribute>(inherit: false);
                if (attr != null && !string.IsNullOrWhiteSpace(attr.Id))
                {
                    return attr.Id;
                }
                cursor = cursor.BaseType;
            }
            return null;
        }

        private static IEnumerable<object> EnumerateUniqueComponents(IComponentsContainer container, object? rootComponent)
        {
            // Deduplicate because rootComponent (actor or GameMode) may also be registered inside its own ComponentsContainer.
            var yielded = new HashSet<object>();
            if (rootComponent != null && yielded.Add(rootComponent))
                yield return rootComponent;

            foreach (object comp in container.GetAllComponents())
            {
                if (comp != null && yielded.Add(comp))
                    yield return comp;
            }
        }
    }
}
