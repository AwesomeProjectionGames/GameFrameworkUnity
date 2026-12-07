#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Maps deprecated or moved prefab <see cref="GameFramework.IActor.ResourcePath"/> values to their
    /// current paths so older savegames can still re-instantiate dynamic actors after asset refactoring.
    /// </summary>
    [CreateAssetMenu(fileName = "ResourcePathRedirectMap", menuName = "GameFramework/Persistence/ResourcePath Redirect Map")]
    public class ResourcePathRedirectMap : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string OldPath;
            public string NewPath;
        }

        [SerializeField] private List<Entry> redirects = new List<Entry>();

        private Dictionary<string, string>? _lookup;

        public string Resolve(string resourcePath)
        {
            if (string.IsNullOrEmpty(resourcePath)) return resourcePath;

            if (_lookup == null)
            {
                _lookup = new Dictionary<string, string>(redirects.Count, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < redirects.Count; i++)
                {
                    if (!string.IsNullOrEmpty(redirects[i].OldPath) && !string.IsNullOrEmpty(redirects[i].NewPath))
                    {
                        _lookup[redirects[i].OldPath] = redirects[i].NewPath;
                    }
                }
            }

            // Follow chained redirects with cycle guard
            string current = resourcePath;
            for (int hops = 0; hops < 8; hops++)
            {
                if (_lookup.TryGetValue(current, out string next))
                {
                    current = next;
                }
                else
                {
                    break;
                }
            }

            return current;
        }

        private void OnValidate()
        {
            _lookup = null;
        }
    }
}
