using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace canjewelry.src.render
{
    /// <summary>
    /// Uploaded meshes by key, kept to a ceiling. The least recently used one is disposed when a
    /// new one would go over it, and a replaced mesh is disposed too.
    /// </summary>
    public sealed class MeshRefLru
    {
        private readonly int capacity;
        private readonly object sync = new object();
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, MultiTextureMeshRef>>> byKey
            = new Dictionary<string, LinkedListNode<KeyValuePair<string, MultiTextureMeshRef>>>();
        // Most recently used first.
        private readonly LinkedList<KeyValuePair<string, MultiTextureMeshRef>> order
            = new LinkedList<KeyValuePair<string, MultiTextureMeshRef>>();

        public MeshRefLru(int capacity)
        {
            this.capacity = capacity < 1 ? 1 : capacity;
        }

        public int Count
        {
            get { lock (sync) return byKey.Count; }
        }

        /// <summary>False for a missing key and for a mesh disposed behind the cache's back.</summary>
        public bool TryGet(string key, out MultiTextureMeshRef meshref)
        {
            meshref = null;
            if (key == null) return false;
            lock (sync)
            {
                if (!byKey.TryGetValue(key, out var node)) return false;

                MultiTextureMeshRef found = node.Value.Value;
                if (found == null || found.Disposed)
                {
                    order.Remove(node);
                    byKey.Remove(key);
                    return false;
                }

                order.Remove(node);
                order.AddFirst(node);
                meshref = found;
                return true;
            }
        }

        public MultiTextureMeshRef Get(string key) => TryGet(key, out var meshref) ? meshref : null;

        /// <summary>Stores the mesh, disposing the one it replaces and whatever falls off the end. Null removes the key.</summary>
        public void Put(string key, MultiTextureMeshRef meshref)
        {
            if (key == null) return;
            lock (sync)
            {
                if (byKey.TryGetValue(key, out var old))
                {
                    order.Remove(old);
                    byKey.Remove(key);
                    if (old.Value.Value != meshref) old.Value.Value?.Dispose();
                }
                if (meshref == null) return;

                byKey[key] = order.AddFirst(new KeyValuePair<string, MultiTextureMeshRef>(key, meshref));

                while (byKey.Count > capacity && order.Last != null)
                {
                    var last = order.Last;
                    order.RemoveLast();
                    byKey.Remove(last.Value.Key);
                    last.Value.Value?.Dispose();
                }
            }
        }

        public void DisposeAll()
        {
            lock (sync)
            {
                foreach (var entry in order) entry.Value?.Dispose();
                order.Clear();
                byKey.Clear();
            }
        }

        /// <summary>
        /// Disposes and removes every mesh ref cached in the api's object cache under a key starting
        /// with <paramref name="prefix"/>. Other objects under such keys are left alone.
        /// </summary>
        public static void DisposeCachedByPrefix(ICoreAPI api, string prefix)
        {
            if (api?.ObjectCache == null || string.IsNullOrEmpty(prefix)) return;

            var keys = new List<string>();
            foreach (var pair in api.ObjectCache)
            {
                if (pair.Value is MultiTextureMeshRef && pair.Key.StartsWith(prefix, StringComparison.Ordinal)) keys.Add(pair.Key);
            }
            foreach (string key in keys)
            {
                (api.ObjectCache[key] as MultiTextureMeshRef)?.Dispose();
                api.ObjectCache.Remove(key);
            }
        }
    }
}
