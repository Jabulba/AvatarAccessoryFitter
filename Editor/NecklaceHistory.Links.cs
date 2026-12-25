using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Jabulba.AvatarAccessoryFitter
{
    /// <summary>The way from the cord to another object of the scene, by name. It leads to the same place in a copy.</summary>
    [Serializable]
    internal sealed class Route
    {
        [Serializable]
        struct Step
        {
            public string name;
            public int index;
        }

        [SerializeField] internal string id;
        [SerializeField] int up;
        [SerializeField] Step[] down;
        // Empty for a GameObject.
        [SerializeField] string component;
        [SerializeField] int componentIndex;

        internal static Route Between(Transform from, Object target)
        {
            var end = target is GameObject item ? item.transform : target is Component part ? part.transform : null;
            if (!from || !end || from.gameObject.scene != end.gameObject.scene) return null;
            var route = new Route { id = NecklaceHistory.Id(target) };
            var shared = from;
            for (; shared && !end.IsChildOf(shared); shared = shared.parent) route.up++;
            var steps = new List<Step>();
            for (var node = end; node != shared; node = node.parent)
                steps.Add(new Step { name = node.name, index = Namesakes(node.parent, node.gameObject.scene, node.name).IndexOf(node) });
            steps.Reverse();
            route.down = steps.ToArray();
            if (target is not Component found) return route;
            route.component = found.GetType().FullName;
            route.componentIndex = Array.IndexOf(Parts(end, route.component), found);
            return route;
        }

        internal Object Follow(Transform from)
        {
            var scene = from.gameObject.scene;
            var node = from;
            for (int i = 0; i < up; i++)
            {
                if (!node) return null;
                node = node.parent;
            }
            foreach (var step in down)
            {
                node = Namesakes(node, scene, step.name).ElementAtOrDefault(step.index);
                if (!node) return null;
            }
            if (!node) return null;
            return string.IsNullOrEmpty(component) ? node.gameObject : Parts(node, component).ElementAtOrDefault(componentIndex);
        }

        static List<Transform> Namesakes(Transform parent, Scene scene, string name) =>
            (parent ? parent.Cast<Transform>() : scene.GetRootGameObjects().Select(root => root.transform))
            .Where(node => node.name == name).ToList();

        static Component[] Parts(Transform node, string type) =>
            node.GetComponents<Component>().Where(part => part && part.GetType().FullName == type).ToArray();
    }

    // Unity gives an object another id when its prefab is unpacked or when it is copied.
    // This finds the saved fits again in both cases.
    internal sealed partial class NecklaceHistory
    {
        // Lead from the cord to everything named here, for a copy that outlives the first necklace.
        [SerializeField] List<Route> routes = new();

        /// <summary>A fit is being made on a copy of the avatar. Its objects have no ids of their own and only live until the copy is gone.</summary>
        internal static bool Building { get; private set; }
        const string Live = "Live-";

        internal readonly struct BuildScope : IDisposable
        {
            internal static BuildScope Begin()
            {
                Building = true;
                return default;
            }

            public void Dispose() => Building = false;
        }

        static bool InScene(string id, out GlobalObjectId key) => GlobalObjectId.TryParse(id, out key) && key.identifierType == 2;

        /// <summary>The id an object gets once every prefab around it is unpacked. It is the same before, during and after.</summary>
        internal static string Key(string id) => InScene(id, out var key) && key.targetPrefabId != 0
            ? $"GlobalObjectId_V1-2-{key.assetGUID}-{Unpacked(key)}-0" : id;

        static ulong Unpacked(GlobalObjectId key) => key.targetPrefabId == 0 ? key.targetObjectId
            : (key.targetObjectId ^ key.targetPrefabId) & long.MaxValue;

        internal static bool Same(string a, string b) => a == b || Key(a) == Key(b);

        /// <summary>The prefab instance that owned the object when this id was taken, or 0.</summary>
        internal static ulong Instance(string id) => InScene(id, out var key) ? key.targetPrefabId : 0;

        internal static T Resolve<T>(string id) where T : Object
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith(Live)) return EditorUtility.InstanceIDToObject(int.Parse(id[Live.Length..])) as T;
            if (resolved.TryGetValue(id, out var known) && known) return known as T;
            if (!GlobalObjectId.TryParse(id, out var key)) return null;
            var found = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(key);
            if (!found && key.identifierType == 2) found = FindRenamed(key);
            if (found) resolved[id] = found;
            return found as T;
        }

        // Unpacking only the outer prefab leaves an id that cannot be worked out, so look through the scene for it.
        static readonly Dictionary<string, Dictionary<ulong, Object>> scenes = new();

        // Asking Unity takes milliseconds in a large scene, and the window asks for the same few objects again and again.
        static readonly Dictionary<string, Object> resolved = new();
        internal static readonly HashSet<int> withSceneId = new();

        [InitializeOnLoadMethod]
        static void WatchScenes()
        {
            EditorApplication.hierarchyChanged += Forget;
            Undo.undoRedoPerformed += Forget;
            PrefabUtility.prefabInstanceUnpacked += (_, _) => Forget();

            static void Forget()
            {
                scenes.Clear();
                resolved.Clear();
                withSceneId.Clear();
            }
        }

        static Object FindRenamed(GlobalObjectId key)
        {
            var guid = key.assetGUID.ToString();
            if (!scenes.TryGetValue(guid, out var objects))
            {
                var scene = SceneManager.GetSceneByPath(AssetDatabase.GUIDToAssetPath(guid));
                if (!scene.isLoaded) return null;
                var items = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                    .SelectMany(node => new Object[] { node.gameObject, node, node.GetComponent<Renderer>(), node.GetComponent<MeshFilter>() })
                    .Where(item => item).ToArray();
                var ids = new GlobalObjectId[items.Length];
                GlobalObjectId.GetGlobalObjectIdsSlow(items, ids);
                scenes[guid] = objects = new Dictionary<ulong, Object>();
                for (int i = 0; i < items.Length; i++) objects[Unpacked(ids[i])] = items[i];
            }
            return objects.TryGetValue(Unpacked(key), out var found) && found ? found : null;
        }

        static IEnumerable<string> Files(string pattern) => Directory.Exists(Output + "/Editor")
            ? Directory.EnumerateFiles(Output + "/Editor", pattern).Select(path => path.Replace('\\', '/')) : Array.Empty<string>();

        internal static NecklaceHistory For(Renderer renderer)
        {
            if (Building || !renderer || string.IsNullOrEmpty(renderer.gameObject.scene.path)) return null;
            string id = Id(renderer);
            var saved = AssetDatabase.LoadAssetAtPath<NecklaceHistory>(PathFor(id));
            if (saved || File.Exists(PathFor(id)) || !InScene(id, out var key)) return saved;
            // The file keeps the name it got at the first bake.
            var unpacked = Files($"GlobalObjectId_V1-2-{key.assetGUID}-*.asset")
                .FirstOrDefault(path => Same(Path.GetFileNameWithoutExtension(path), id));
            return unpacked == null ? null : AssetDatabase.LoadAssetAtPath<NecklaceHistory>(unpacked);
        }

        /// <summary>The saved fits of this necklace. A copy of a baked necklace gets its own record of them.</summary>
        internal static NecklaceHistory ForNecklaceOrCopy(Renderer renderer)
        {
            if (Building) return null;
            var saved = For(renderer);
            if (saved || !renderer || string.IsNullOrEmpty(renderer.gameObject.scene.path) ||
                EditorApplication.isPlayingOrWillChangePlaymode || File.Exists(PathFor(Id(renderer)))) return saved;
            var worn = NecklaceFitter.SharedMesh(renderer);
            if (!worn || !AssetDatabase.Contains(worn)) return null;
            return Files("*.asset").Select(AssetDatabase.LoadAssetAtPath<NecklaceHistory>)
                .Where(history => history && history.versions.Any(version => version.Mesh == worn))
                .OrderByDescending(history => (bool)Resolve<Renderer>(history.rendererId))
                .Select(history => history.CopyFor(renderer)).FirstOrDefault(copy => copy);
        }

        NecklaceHistory CopyFor(Renderer renderer)
        {
            // A scene saved under another name keeps every id except its own.
            string scene = AssetDatabase.AssetPathToGUID(renderer.gameObject.scene.path);
            string InCopiedScene(string id) => InScene(id, out var key) ? id.Replace(key.assetGUID.ToString(), scene) : id;
            bool copiedScene = Same(InCopiedScene(rendererId), Id(renderer));
            var first = Resolve<Renderer>(rendererId);
            string Translate(string id)
            {
                if (!InScene(id, out _)) return id;
                if (copiedScene) return Resolve<Object>(InCopiedScene(id)) ? InCopiedScene(id) : id;
                var route = first && Resolve<Object>(id) is Object target && target ? Route.Between(first.transform, target)
                    : routes.Find(known => Same(known.id, id));
                var match = route?.Follow(renderer.transform);
                return match ? Id(match) : id;
            }

            var copy = Instantiate(this);
            copy.ChangeIds(Translate);
            var root = Resolve<GameObject>(copy.rootId);
            if (Resolve<Renderer>(copy.rendererId) != renderer || !root || !renderer.transform.IsChildOf(root.transform))
            {
                DestroyImmediate(copy);
                return null;
            }
            foreach (var (mine, theirs) in copy.Setups.Zip(Setups, (mine, theirs) => (mine, theirs))) mine.CompareWith(theirs);
            AssetDatabase.CreateAsset(copy, PathFor(copy.rendererId));
            return copy;
        }

        IEnumerable<CordSetup> Setups => versions.Select(version => version.setup).Prepend(original);

        void ChangeIds(Func<string, string> change)
        {
            var known = new Dictionary<string, string>();
            using var data = new SerializedObject(this);
            var property = data.GetIterator();
            for (bool enter = true; property.Next(enter);)
            {
                enter = property.propertyType != SerializedPropertyType.String;
                if (enter || !InScene(property.stringValue, out _)) continue;
                string id = property.stringValue;
                if (!known.TryGetValue(id, out var changed))
                {
                    known[id] = changed = change(id);
                    // A placement that two fits share is visited twice.
                    known[changed] = changed;
                }
                if (changed != id) property.stringValue = changed;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        internal void RememberRoutes(Transform cord)
        {
            var found = new List<Route>();
            ChangeIds(id =>
            {
                var route = Route.Between(cord, Resolve<Object>(id)) ?? routes.Find(known => Same(known.id, id));
                if (route != null && !found.Any(known => Same(known.id, route.id))) found.Add(route);
                return id;
            });
            routes = found;
        }
    }
}
