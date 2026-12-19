using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Jabulba.AvatarAccessoryFitter.NecklaceHistory;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed class GeneratedMeshUse
    {
        internal NecklaceHistory History { get; }
        public FitVersion Version { get; }
        public string RetainedBy { get; }
        readonly bool active;
        public bool Active => active && !Missing;
        public bool Missing => !Mesh;
        public string Path { get; }
        public Mesh Mesh { get; }
        string protectedReason;
        public string ProtectedReason
        {
            get => Missing ? "Missing mesh · " + Version.MeshGuid : protectedReason;
            internal set => protectedReason = value;
        }
        public IReadOnlyList<string> PreviousDirectDependencies =>
            Version.previousDirectDependencies ?? System.Array.Empty<string>();
        public IReadOnlyList<string> PreviousIndirectDependencies =>
            Version.previousIndirectDependencies ?? System.Array.Empty<string>();
        public IReadOnlyList<string> Assignments => assignments;
        public IReadOnlyList<string> DirectDependencies { get; internal set; }
        public IReadOnlyList<string> IndirectDependencies { get; internal set; }

        internal readonly List<string> assignments = new();
        internal readonly HashSet<Component> owners = new();

        internal GeneratedMeshUse(NecklaceHistory history, int number)
        {
            History = history;
            Version = history.versions[number - 1];
            var renderer = Resolve<Renderer>(history.rendererId);
            Mesh = Version.Mesh;
            Path = Mesh ? AssetDatabase.GetAssetPath(Mesh) : string.Empty;
            RetainedBy = $"{NecklaceLabel(history)} · Fit {number}";
            active = renderer && Mesh && NecklaceFitter.SharedMesh(renderer) == Mesh;
        }

        internal static string NecklaceLabel(NecklaceHistory history)
        {
            var root = Resolve<GameObject>(history.rootId);
            if (root) return $"{root.scene.path} · {AnimationUtility.CalculateTransformPath(root.transform, null)}";
            string scene = GlobalObjectId.TryParse(history.rootId, out var id)
                ? AssetDatabase.GUIDToAssetPath(id.assetGUID.ToString()) : null;
            var label = history.versions.LastOrDefault()?.necklaceName;
            if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(scene))
                return AssetDatabase.GetAssetPath(history);
            return $"{scene} · {label} (last saved name)";
        }
    }

    public sealed class GeneratedMeshReview
    {
        public IReadOnlyList<GeneratedMeshUse> Versions { get; }

        public string Coverage =>
            "This snapshot checks MeshFilter and SkinnedMeshRenderer assignments in loaded scenes (including inactive objects) " +
            "and current Prefab Mode, retained fits and saved file dependencies under Assets. Saved dependencies do not " +
            "identify a component. Other fields, uninspected files, packages and references supplied by code may be missed. " +
            "Even with no matches, deletion can break Undo or Redo.";
        readonly List<string> broken = new();
        public IReadOnlyList<string> BrokenReferences => broken;
        public GeneratedMeshUse Selected { get; private set; }
        public string Warning => Selected == null ? null :
            $"Delete {Selected.Path} for {Selected.RetainedBy}? This can break active and shared references. " +
            "You cannot recover this mesh with Undo or revisit the deleted fit. Undo and Redo may fail.";

        public bool SelectForDeletion(Mesh mesh)
        {
            Cancel();
            if (!mesh) return false;
            var row = Versions.FirstOrDefault(v => v.Mesh == mesh && v.ProtectedReason == null);
            if (row == null || CheckDeletion(row, Histories()) != null) return false;
            Selected = row;
            return true;
        }

        public void Cancel() => Selected = null;

        public bool DeleteAnyway()
        {
            var target = Selected;
            Cancel();
            if (target == null || !StillCurrent(target)) return false;

            // Save the evidence while the graph still exists. A failed save
            // must leave the mesh in place, and a failed delete must not
            // leave this attempt recorded as a completed deletion.
            var version = target.Version;
            var previousDirect = version.previousDirectDependencies;
            var previousIndirect = version.previousIndirectDependencies;
            bool deleted = false;
            try
            {
                if (!SaveEvidence(target, target.DirectDependencies.ToArray(),
                        target.IndirectDependencies.ToArray())) return false;
                if (StillCurrent(target))
                    deleted = AssetDatabase.DeleteAsset(target.Path);
                return deleted;
            }
            finally
            {
                if (!deleted && target.History && target.History.versions.Contains(version))
                    SaveEvidence(target, previousDirect, previousIndirect);
            }
        }

        static bool SaveEvidence(GeneratedMeshUse target, string[] direct, string[] indirect)
        {
            try
            {
                string path = AssetDatabase.GetAssetPath(target.History);
                var before = File.ReadAllBytes(path);
                var version = target.Version;
                bool changed = !target.PreviousDirectDependencies.SequenceEqual(direct ?? System.Array.Empty<string>()) ||
                    !target.PreviousIndirectDependencies.SequenceEqual(indirect ?? System.Array.Empty<string>());
                version.previousDirectDependencies = direct;
                version.previousIndirectDependencies = indirect;
                EditorUtility.SetDirty(target.History);
                AssetDatabase.SaveAssetIfDirty(target.History);
                return !EditorUtility.IsDirty(target.History) && File.Exists(path) &&
                    (!changed || !before.SequenceEqual(File.ReadAllBytes(path)));
            }
            catch (System.Exception error) when (error is IOException or System.UnauthorizedAccessException or UnityException)
            {
                return false;
            }
        }

        static bool StillCurrent(GeneratedMeshUse target)
        {
            if (!target.Mesh) return false;
            var fresh = new GeneratedMeshReview();
            var current = fresh.Versions.FirstOrDefault(v => v.Mesh == target.Mesh && v.ProtectedReason == null);
            return current != null && current.Version == target.Version && current.Path == target.Path &&
                current.owners.SetEquals(target.owners) &&
                current.Active == target.Active && current.RetainedBy == target.RetainedBy &&
                current.Assignments.SequenceEqual(target.Assignments) &&
                current.DirectDependencies.SequenceEqual(target.DirectDependencies) &&
                current.IndirectDependencies.SequenceEqual(target.IndirectDependencies);
        }

        static List<NecklaceHistory> Histories() => AssetDatabase.FindAssets("t:NecklaceHistory")
            .Select(id => AssetDatabase.LoadAssetAtPath<NecklaceHistory>(AssetDatabase.GUIDToAssetPath(id)))
            .Where(history => history).ToList();

        internal GeneratedMeshReview()
        {
            var histories = Histories();
            Versions = histories.SelectMany(history => history.versions.Select((version, i) =>
                new GeneratedMeshUse(history, i + 1))).ToArray();
            foreach (var row in Versions)
                row.ProtectedReason = CheckDeletion(row, histories);
            ScanLiveAssignments();
            ScanDependencies();
        }

        static string CheckDeletion(GeneratedMeshUse row, List<NecklaceHistory> histories)
        {
            if (row.Missing) return "Missing mesh · " + row.Version.MeshGuid;
            var originals = histories.Where(h => h.original?.Mesh == row.Mesh)
                .Select(GeneratedMeshUse.NecklaceLabel).ToArray();
            if (originals.Length != 0)
                return "Protected original setup for " + string.Join(", ", originals);
            var historyFile = new FileInfo(AssetDatabase.GetAssetPath(row.History));
            if (!historyFile.Exists || historyFile.IsReadOnly || EditorUtility.IsDirty(row.History) ||
                !AssetDatabase.IsOpenForEdit(row.History))
                return "Save the version history and make it writable to retain affected files.";
            var path = row.Path;
            var guid = row.Version.MeshGuid;
            if (string.IsNullOrEmpty(row.Version.generatedFileStamp))
                return "This older fit has no saved file fingerprint. Its source cannot be verified for deletion.";
            if (EditorUtility.IsDirty(row.Mesh)) return "Protected mesh · changed since its last save.";
            if (!path.StartsWith("Assets/") || !path.EndsWith(".asset") ||
                AssetDatabase.AssetPathToGUID(path) != guid || AssetDatabase.LoadMainAssetAtPath(path) != row.Mesh)
                return "Protected mesh · path or file identity changed since Bake.";
            if (AssetDatabase.LoadAllAssetsAtPath(path).Length != 1)
                return "Protected mesh · file contents changed. Only standalone meshes can be deleted.";
            if (row.Version.Mesh != row.Mesh || !histories.Any(h => h.versions.Contains(row.Version)) ||
                histories.SelectMany(h => h.versions).Count(v => v.Mesh == row.Mesh || v.MeshGuid == guid) != 1)
                return "Protected mesh · history has changed or contains conflicting records.";
            try
            {
                if (row.Version.generatedFileStamp == FitVersion.FileStamp(guid, path)) return null;
            }
            catch (System.Exception error) when (error is IOException or System.UnauthorizedAccessException)
            {
                return "Cannot read the generated file. Check file permissions and refresh.";
            }
            return "Protected mesh · file changed since Bake. The original generated file cannot be verified.";
        }

        void ScanLiveAssignments()
        {
            var byMesh = Versions.Where(row => row.Mesh).ToLookup(row => row.Mesh);
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.prefabContentsRoot)
                InspectRoot(stage.prefabContentsRoot, $"Prefab Mode · {stage.assetPath}" +
                    (stage.scene.isDirty ? " (unsaved changes)" : ""));
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || EditorSceneManager.IsPreviewScene(scene)) continue;
                string location = string.IsNullOrEmpty(scene.path) ? "Unsaved scene" :
                    scene.path + (scene.isDirty ? " (unsaved changes)" : "");
                foreach (var root in scene.GetRootGameObjects()) InspectRoot(root, location);
            }

            void InspectRoot(GameObject root, string location)
            {
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    Inspect(filter, filter.sharedMesh, location);
                foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    Inspect(skin, skin.sharedMesh, location);
            }

            void Inspect(Component owner, Mesh mesh, string location)
            {
                if (mesh && !byMesh.Contains(mesh)) return;
                string label = $"{location} · {AnimationUtility.CalculateTransformPath(owner.transform, null)} ({owner.GetType().Name})";
                if (!mesh)
                {
                    using var fields = new SerializedObject(owner);
                    if (fields.FindProperty("m_Mesh").objectReferenceInstanceIDValue != 0)
                        broken.Add(label);
                    return;
                }
                foreach (var row in byMesh[mesh])
                {
                    row.owners.Add(owner);
                    row.assignments.Add(label);
                }
            }
        }

        void ScanDependencies()
        {
            // Build the reverse graph once. A scene can reach a mesh through
            // a prefab even when no component in that scene wears this fit.
            var parents = AssetDatabase.GetAllAssetPaths()
                .Where(path => path.StartsWith("Assets/") && !AssetDatabase.IsValidFolder(path))
                .SelectMany(path => AssetDatabase.GetDependencies(path, false),
                    (path, dependency) => (path, dependency))
                .ToLookup(edge => edge.dependency, edge => edge.path);
            foreach (var row in Versions)
            {
                string path = row.Path;
                row.DirectDependencies = parents[path].ToArray();
                var seen = new HashSet<string>(row.DirectDependencies) { path };
                var pending = new Queue<string>(row.DirectDependencies);
                var indirect = new List<string>();
                while (pending.Count != 0)
                {
                    foreach (var parent in parents[pending.Dequeue()])
                        if (seen.Add(parent))
                        {
                            indirect.Add(parent);
                            pending.Enqueue(parent);
                        }
                }
                row.IndirectDependencies = indirect;
            }
        }
    }

    public sealed partial class NecklaceFitterWindow
    {
        GeneratedMeshReview review;

        public GeneratedMeshReview ManageGeneratedMeshes() => review = new GeneratedMeshReview();

        void DrawGeneratedMeshes()
        {
            if (GUILayout.Button(review == null ? "Manage Generated Meshes" : "Refresh generated mesh scan"))
                ManageGeneratedMeshes();
            if (review == null) return;
            if (GUILayout.Button("Close mesh report"))
            {
                review = null;
                return;
            }

            EditorGUILayout.HelpBox(review.Coverage, MessageType.Info);
            if (review.Versions.Count == 0) GUILayout.Label("No retained fits found.");
            ShowUses("Broken mesh reference", review.BrokenReferences);
            foreach (var row in review.Versions)
            {
                EditorGUILayout.Space();
                GUILayout.Label("Retained · " + row.RetainedBy + (row.Active ? " · Active" : ""), EditorStyles.wordWrappedLabel);
                if (row.Missing)
                {
                    ShowUses("Inspect previous direct dependency", row.PreviousDirectDependencies.Concat(row.DirectDependencies));
                    ShowUses("Inspect previous indirect dependency", row.PreviousIndirectDependencies.Concat(row.IndirectDependencies));
                }
                else
                {
                    GUILayout.Label(row.Path, EditorStyles.wordWrappedLabel);
                    ShowUses("Live component", row.Assignments);
                    ShowUses("Saved direct dependency", row.DirectDependencies);
                    ShowUses("Saved indirect dependency", row.IndirectDependencies);
                }
                if (row.ProtectedReason != null)
                    EditorGUILayout.HelpBox(row.ProtectedReason, row.Missing ? MessageType.Warning : MessageType.Info);
                else if (GUILayout.Button("Select for deletion")) ConfirmDeletion(row);
            }

            void ShowUses(string kind, IEnumerable<string> uses)
            {
                foreach (var use in uses)
                    GUILayout.Label($"{kind} · {use}", EditorStyles.wordWrappedLabel);
            }
        }

        void ConfirmDeletion(GeneratedMeshUse row)
        {
            bool deleted = false;
            if (review.SelectForDeletion(row.Mesh))
            {
                if (!EditorUtility.DisplayDialog("Delete generated mesh?", review.Warning, "Delete Anyway", "Cancel"))
                {
                    review.Cancel();
                    return;
                }
                deleted = review.DeleteAnyway();
            }
            if (!deleted)
                EditorUtility.DisplayDialog("Mesh kept", "Check the refreshed report and file permissions.", "OK");
            ManageGeneratedMeshes();
            Refresh();
            GUIUtility.ExitGUI();
        }
    }
}
