using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ninequeen.UnityView
{
    /// <summary>Owns resource handles and prefab instances for one game session. Call on the Unity thread.</summary>
    public sealed class NinequeenResources : IDisposable
    {
        public const string BundleFolder = "NinequeenBundles";
        private const int MaxIdleCopies = 4;

        private sealed class AssetEntry
        {
            public readonly string Path;
            public readonly List<BundleEntry> Bundles = new List<BundleEntry>();
            public Task<Object> Loading;
            public int References;

            public AssetEntry(string path) { Path = path; }
        }

        private sealed class BundleEntry
        {
            public readonly string Name;
            public readonly Task<AssetBundle> Loading;
            public int References;

            public BundleEntry(string name, Task<AssetBundle> loading)
            {
                Name = name;
                Loading = loading;
            }
        }

        private sealed class PrefabCopy
        {
            public readonly string Path;
            public readonly NinequeenAsset<GameObject> Source;
            public readonly GameObject Instance;

            public PrefabCopy(string path, NinequeenAsset<GameObject> source, GameObject instance)
            {
                Path = path;
                Source = source;
                Instance = instance;
            }

            public void Destroy()
            {
                if (Instance != null)
                {
                    Instance.SetActive(false);
                    Object.Destroy(Instance);
                }
                Source.Dispose();
            }
        }

        private readonly string bundleDirectory;
        private readonly Dictionary<string, AssetEntry> assets = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, BundleEntry> bundles = new Dictionary<string, BundleEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Stack<PrefabCopy>> idle = new Dictionary<string, Stack<PrefabCopy>>(StringComparer.Ordinal);
        private readonly HashSet<PrefabCopy> rented = new HashSet<PrefabCopy>();
        private Dictionary<string, NinequeenBundleLocation> locations;
        private GameObject poolRoot;
        private Task cleanup;
        internal bool IsDisposed { get; private set; }

        public NinequeenResources()
        {
#if !UNITY_EDITOR
            bundleDirectory = Path.Combine(Application.streamingAssetsPath, BundleFolder);
#endif
        }

        /// <summary>Use a specific local AssetBundle directory, including in Editor verification.</summary>
        public NinequeenResources(string bundleDirectory)
        {
            if (string.IsNullOrWhiteSpace(bundleDirectory)) throw new ArgumentException("A local bundle directory is required.", nameof(bundleDirectory));
            this.bundleDirectory = bundleDirectory;
        }

        public async Task<NinequeenAsset<T>> AcquireAsync<T>(string logicalPath) where T : Object
        {
            RequireOpen();
            if (string.IsNullOrWhiteSpace(logicalPath)) throw new ArgumentException("An asset path is required.", nameof(logicalPath));
            while (cleanup != null && !cleanup.IsCompleted)
            {
                await cleanup;
                RequireOpen();
            }
            if (!assets.TryGetValue(logicalPath, out AssetEntry entry))
            {
                entry = new AssetEntry(logicalPath);
                assets.Add(logicalPath, entry);
                entry.Loading = LoadAssetAsync(entry);
            }

            entry.References++;
            try
            {
                Object asset = await entry.Loading;
                RequireOpen();
                if (!(asset is T typed))
                    throw new InvalidOperationException($"Ninequeen asset '{logicalPath}' is not a {typeof(T).Name}.");
                return new NinequeenAsset<T>(this, typed, () => Release(entry));
            }
            catch
            {
                Release(entry);
                throw;
            }
        }

        public async Task<NinequeenPrefabLease> RentAsync(string logicalPath, Transform parent = null)
        {
            RequireOpen();
            if (string.IsNullOrWhiteSpace(logicalPath)) throw new ArgumentException("A prefab path is required.", nameof(logicalPath));
            while (cleanup != null && !cleanup.IsCompleted)
            {
                await cleanup;
                RequireOpen();
            }
            if (idle.TryGetValue(logicalPath, out Stack<PrefabCopy> available))
            {
                while (available.Count > 0)
                {
                    PrefabCopy copy = available.Pop();
                    if (copy.Instance == null)
                    {
                        copy.Destroy();
                        continue;
                    }

                    copy.Instance.transform.SetParent(parent, false);
                    return Activate(copy);
                }
            }

            NinequeenAsset<GameObject> source = await AcquireAsync<GameObject>(logicalPath);
            GameObject instance = null;
            try
            {
                RequireOpen();
                // Parenting under the inactive pool first defers activation until ownership is recorded.
                instance = Object.Instantiate(source.Asset, PoolRoot(), false);
                instance.name = source.Asset.name;
                instance.SetActive(false);
                instance.transform.SetParent(parent, false);
                return Activate(new PrefabCopy(logicalPath, source, instance));
            }
            catch
            {
                if (instance != null) Object.Destroy(instance);
                source.Dispose();
                throw;
            }
        }

        private NinequeenPrefabLease Activate(PrefabCopy copy)
        {
            rented.Add(copy);
            copy.Instance.SetActive(true);
            RequireOpen();
            return new NinequeenPrefabLease(this, copy.Instance, () => Return(copy));
        }

        private void Return(PrefabCopy copy)
        {
            if (!rented.Remove(copy)) return;
            if (copy.Instance != null) copy.Instance.SetActive(false);
            if (IsDisposed || copy.Instance == null)
            {
                copy.Destroy();
                return;
            }
            if (!idle.TryGetValue(copy.Path, out Stack<PrefabCopy> available))
                idle.Add(copy.Path, available = new Stack<PrefabCopy>());
            if (available.Count >= MaxIdleCopies)
            {
                copy.Destroy();
                return;
            }
            copy.Instance.transform.SetParent(PoolRoot(), false);
            available.Push(copy);
        }

        private Transform PoolRoot()
        {
            if (poolRoot == null)
            {
                poolRoot = new GameObject("Ninequeen Resource Pool") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave };
                poolRoot.SetActive(false);
            }
            return poolRoot.transform;
        }

        private async Task<Object> LoadAssetAsync(AssetEntry entry)
        {
            Object asset;
            if (bundleDirectory == null)
            {
                ResourceRequest request = Resources.LoadAsync(entry.Path);
                await Awaitable.FromAsyncOperation(request);
                asset = request.asset;
            }
            else
            {
                NinequeenBundleLocation location = FindLocation(entry.Path);
                foreach (string dependency in location.dependencies)
                {
                    await HoldBundle(entry, dependency).Loading;
                    RequireOpen();
                }
                AssetBundle bundle = await HoldBundle(entry, location.bundle).Loading;
                RequireOpen();
                AssetBundleRequest request = bundle.LoadAssetAsync<Object>(location.asset);
                await Awaitable.FromAsyncOperation(request);
                asset = request.asset;
            }

            if (asset == null) throw new FileNotFoundException($"Ninequeen asset '{entry.Path}' could not be loaded.");
            return asset;
        }

        private NinequeenBundleLocation FindLocation(string path)
        {
            if (locations == null)
            {
                string manifest = Path.Combine(bundleDirectory, NinequeenBundleCatalog.FileName);
                NinequeenBundleCatalog catalog = JsonUtility.FromJson<NinequeenBundleCatalog>(File.ReadAllText(manifest));
                if (catalog == null || catalog.version != NinequeenBundleCatalog.CurrentVersion || catalog.assets == null)
                    throw new InvalidDataException($"Invalid Ninequeen AssetBundle catalog '{manifest}'.");
                var loaded = new Dictionary<string, NinequeenBundleLocation>(StringComparer.Ordinal);
                foreach (NinequeenBundleLocation location in catalog.assets)
                {
                    if (location == null || string.IsNullOrEmpty(location.path) || string.IsNullOrEmpty(location.asset) ||
                        !IsBundleName(location.bundle) || location.dependencies == null ||
                        Array.Exists(location.dependencies, name => !IsBundleName(name) || name == location.bundle) ||
                        !loaded.TryAdd(location.path, location))
                        throw new InvalidDataException($"Invalid entry in Ninequeen AssetBundle catalog '{manifest}'.");
                }
                locations = loaded;
            }

            if (!locations.TryGetValue(path, out NinequeenBundleLocation found))
                throw new FileNotFoundException($"Ninequeen asset '{path}' is missing from the AssetBundle catalog.");
            return found;
        }

        private static bool IsBundleName(string name) => !string.IsNullOrWhiteSpace(name) && name != "." && name != ".." &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Path.GetFileName(name) == name;

        private BundleEntry HoldBundle(AssetEntry asset, string name)
        {
            if (!bundles.TryGetValue(name, out BundleEntry bundle))
            {
                bundle = new BundleEntry(name, OpenBundleAsync(name));
                bundles.Add(name, bundle);
            }
            bundle.References++;
            asset.Bundles.Add(bundle);
            return bundle;
        }

        private async Task<AssetBundle> OpenBundleAsync(string name)
        {
            string file = Path.Combine(bundleDirectory, name);
            if (!File.Exists(file)) throw new FileNotFoundException("Ninequeen AssetBundle file is missing.", file);
            AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(file);
            await Awaitable.FromAsyncOperation(request);
            return request.assetBundle != null ? request.assetBundle : throw new IOException($"Cannot open Ninequeen AssetBundle '{file}'.");
        }

        private void Release(AssetEntry entry)
        {
            entry.References--;
            if (entry.References == 0 && (IsDisposed || entry.Loading.IsFaulted || entry.Loading.IsCanceled)) Evict(entry);
        }

        private void Evict(AssetEntry entry)
        {
            if (!assets.Remove(entry.Path)) return;
            // Keep loaded data alive through delayed destruction of instances, then let Unity collect it.
            for (int i = entry.Bundles.Count - 1; i >= 0; i--)
            {
                BundleEntry bundle = entry.Bundles[i];
                if (--bundle.References != 0) continue;
                bundles.Remove(bundle.Name);
                if (bundle.Loading.Status == TaskStatus.RanToCompletion) bundle.Loading.Result.Unload(false);
            }
        }

        private void ClearIdle()
        {
            foreach (Stack<PrefabCopy> copies in idle.Values)
                while (copies.Count > 0) copies.Pop().Destroy();
            idle.Clear();
            if (poolRoot != null) Object.Destroy(poolRoot);
            poolRoot = null;
        }

        public Task CollectUnusedAsync()
        {
            RequireOpen();
            if (cleanup == null || cleanup.IsCompleted) cleanup = CollectUnusedCoreAsync();
            return cleanup;
        }

        private async Task CollectUnusedCoreAsync()
        {
            ClearIdle();
            await Awaitable.NextFrameAsync();
            if (IsDisposed) return;
            foreach (AssetEntry entry in new List<AssetEntry>(assets.Values))
                if (entry.References == 0 && entry.Loading.IsCompleted) Evict(entry);
            // A full native sweep is reserved for idle transitions, away from live handles and loads.
            if (assets.Count == 0) await Awaitable.FromAsyncOperation(Resources.UnloadUnusedAssets());
        }

        public async Task DisposeAndCollectAsync()
        {
            var pending = new List<Task>();
            foreach (AssetEntry entry in assets.Values) pending.Add(entry.Loading);
            if (cleanup != null && !cleanup.IsCompleted) pending.Add(cleanup);
            Dispose();
            try { await Task.WhenAll(pending); }
            catch (Exception) { /* Concurrent acquisition reports its own failure. */ }
            await Awaitable.NextFrameAsync();
            await Awaitable.FromAsyncOperation(Resources.UnloadUnusedAssets());
        }

        public void Dispose()
        {
            if (IsDisposed) return;
            IsDisposed = true;
            foreach (PrefabCopy copy in new List<PrefabCopy>(rented)) Return(copy);
            ClearIdle();
            foreach (AssetEntry entry in new List<AssetEntry>(assets.Values))
                if (entry.Loading.IsCompleted) Evict(entry);
        }

        private void RequireOpen()
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(NinequeenResources));
        }
    }

    public sealed class NinequeenAsset<T> : IDisposable where T : Object
    {
        private readonly NinequeenResources owner;
        private T asset;
        private Action release;

        internal NinequeenAsset(NinequeenResources owner, T asset, Action release)
        {
            this.owner = owner;
            this.asset = asset;
            this.release = release;
        }

        public T Asset => release != null && !owner.IsDisposed ? asset : throw new ObjectDisposedException(nameof(NinequeenAsset<T>));

        public void Dispose()
        {
            Action done = release;
            release = null;
            asset = null;
            done?.Invoke();
        }
    }

    public sealed class NinequeenPrefabLease : IDisposable
    {
        private readonly NinequeenResources owner;
        private GameObject instance;
        private Action release;

        internal NinequeenPrefabLease(NinequeenResources owner, GameObject instance, Action release)
        {
            this.owner = owner;
            this.instance = instance;
            this.release = release;
        }

        public GameObject Instance => release != null && !owner.IsDisposed ? instance : throw new ObjectDisposedException(nameof(NinequeenPrefabLease));

        public void SetVisible(bool visible)
        {
            if (Instance != null) Instance.SetActive(visible);
        }

        public void Dispose()
        {
            Action done = release;
            release = null;
            instance = null;
            done?.Invoke();
        }
    }

    [Serializable]
    public sealed class NinequeenBundleCatalog
    {
        public const string FileName = "catalog.json";
        public const int CurrentVersion = 1;
        public int version = CurrentVersion;
        public NinequeenBundleLocation[] assets;
    }

    [Serializable]
    public sealed class NinequeenBundleLocation
    {
        public string path;
        public string bundle;
        public string asset;
        public string[] dependencies;
    }
}
