using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RiverMarch.Mobile
{
    /// <summary>
    /// Lightweight Resources cache with UniTask async prewarming.
    /// Caches both hits and misses so repeated wave/reinforcement spawns never re-scan Resources.
    /// </summary>
    public static class ResourceCache
    {
        private readonly struct CacheKey : IEquatable<CacheKey>
        {
            public readonly string Path;
            public readonly Type AssetType;

            public CacheKey(string path, Type assetType)
            {
                Path = path;
                AssetType = assetType;
            }

            public bool Equals(CacheKey other) => AssetType == other.AssetType && string.Equals(Path, other.Path, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is CacheKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(Path, AssetType);
        }

        private static readonly Dictionary<CacheKey, UnityEngine.Object> Cache = new(64);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOnDomainReloadDisabled()
        {
            Cache.Clear();
        }

        public static T Load<T>(string path) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(path)) return null;
            var key = new CacheKey(path, typeof(T));
            if (Cache.TryGetValue(key, out UnityEngine.Object cached))
            {
                // Return cached asset or cached miss (null); handle destroyed runtime objects safely.
                if (cached != null) return cached as T;
                if (ReferenceEquals(cached, null)) return null;
            }

            T loaded = Resources.Load<T>(path);
            Cache[key] = loaded;
            return loaded;
        }

        public static async UniTask<T> LoadAsync<T>(string path, CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (string.IsNullOrEmpty(path)) return null;
            var key = new CacheKey(path, typeof(T));
            if (Cache.TryGetValue(key, out UnityEngine.Object cached))
            {
                if (cached != null) return cached as T;
                if (ReferenceEquals(cached, null)) return null;
            }

            ResourceRequest req = Resources.LoadAsync<T>(path);
            if (req == null)
            {
                Cache[key] = null;
                return null;
            }

            await req.ToUniTask(cancellationToken: cancellationToken);
            T loaded = req.asset as T;
            Cache[key] = loaded;
            return loaded;
        }

        public static async UniTask PrewarmAsync<T>(IReadOnlyList<string> paths, CancellationToken cancellationToken = default) where T : UnityEngine.Object
        {
            if (paths == null || paths.Count == 0) return;
            for (int i = 0; i < paths.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await LoadAsync<T>(paths[i], cancellationToken);
            }
        }

        public static void Clear()
        {
            Cache.Clear();
        }
    }
}
