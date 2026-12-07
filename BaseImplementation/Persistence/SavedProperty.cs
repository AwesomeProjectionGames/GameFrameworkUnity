#nullable enable

using System;
using GameFramework.Persistence;
using MemoryPack;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Lightweight <see cref="IPersistentField"/> adapter for persisting a plain <c>[SerializeField]</c>
    /// or derived runtime state without altering Unity Inspector serialization or requiring <c>NetworkBehaviour</c>.
    /// Instantiate as a field initializer and wire its delegates via <see cref="Bind"/> in <c>Awake()</c>.
    /// </summary>
    public sealed class SavedProperty<T> : IPersistentField
    {
        public string SaveKey { get; }
        public int RestoreOrder { get; }

        private Func<T>? _getter;
        private Action<T>? _setter;
        private readonly T _defaultValue;

        public SavedProperty(string saveKey, T defaultValue = default!, int restoreOrder = 0)
        {
            SaveKey = saveKey;
            RestoreOrder = restoreOrder;
            _defaultValue = defaultValue;
        }

        /// <summary>
        /// Binds the read/write delegates used during capture and restore.
        /// Must be called in <c>Awake()</c> before persistence runs so side-effects (e.g. applying visuals) stay centralized in the component.
        /// </summary>
        public void Bind(Func<T> getter, Action<T> setter)
        {
            _getter = getter;
            _setter = setter;
        }

        public byte[] CaptureBytes()
        {
            if (_getter == null)
            {
                Debug.LogError($"[SavedProperty] Field '{SaveKey}' was never bound in Awake().");
                return Array.Empty<byte>();
            }
            return MemoryPackSerializer.Serialize(_getter());
        }

        public void RestoreBytes(byte[] data)
        {
            if (_setter == null)
            {
                Debug.LogError($"[SavedProperty] Field '{SaveKey}' was never bound in Awake().");
                return;
            }

            // Missing key in snapshot falls back to _defaultValue so scene actors clear residual state.
            T value = data is { Length: > 0 }
                ? MemoryPackSerializer.Deserialize<T>(data)!
                : _defaultValue;

            _setter(value);
        }
    }
}
