using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Jabulba.AvatarAccessoryFitter.NecklaceHistory;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        [field: System.NonSerialized] public string HistoryProblem { get; private set; }

        public IReadOnlyList<string> HistoryConflicts { get; private set; } = System.Array.Empty<string>();

        public bool SwitchToFit(FitVersion version, bool overwriteEdits = false) =>
            WithoutPlan("Switch necklace fit", () => ChangeFit(version, SetupAction.Switch, overwriteEdits));

        public bool RestoreOriginal(bool overwriteEdits = false)
        {
            if (!PlanHolder) return ChangeFit(null, SetupAction.Restore, overwriteEdits);
            HistoryProblem = null;
            HistoryConflicts = System.Array.Empty<string>();
            if (!overwriteEdits && Planned is { keepsPlacement: false } old &&
                (old.parent != necklace.transform.parent || old.position != necklace.transform.localPosition || old.rotation != necklace.transform.localRotation))
            {
                HistoryConflicts = new[] { "necklace placement" };
                return Reject("An earlier version moved the necklace. Its saved placement may no longer match its parent or your edits. Removing the fit discards that record and keeps the current position and rotation.");
            }
            return WithoutPlan("Restore original necklace", () =>
            {
                Undo.RegisterCompleteObjectUndo(this, "Restore original necklace");
                swing = new SwingSettings();
                return true;
            });
        }

        public bool Refit(FitVersion version, bool overwriteEdits = false) =>
            WithoutPlan("Refit necklace", () => ChangeFit(version, SetupAction.Refit, overwriteEdits));

        enum SetupAction { Switch, Restore, Refit }

        // An unbaked revision uses the original mesh with different sliders.
        // Record the actual scene state, including any Unity bounds overrides.
        [SerializeReference] CordSetup refitBaseline;
        [SerializeField] List<PieceRole> missingRoles = new();
        public IReadOnlyList<PieceRole> MissingRoles => missingRoles;

        public void RemoveMissingRole(PieceRole role)
        {
            if (!missingRoles.Contains(role)) return;
            BeginEdit("Remove missing " + role);
            missingRoles.Remove(role);
            ConfirmPath();
        }

        bool ChangeFit(FitVersion version, SetupAction action, bool overwriteEdits)
        {
            HistoryProblem = null;
            HistoryConflicts = System.Array.Empty<string>();
            var saved = SelectedHistory;
            if (!saved || (action != SetupAction.Restore && (version == null || !saved.versions.Contains(version))))
                return Reject("Choose a retained fit on this necklace.");
            var renderer = Resolve<Renderer>(saved.rendererId);
            var root = Resolve<GameObject>(saved.rootId);
            bool onBone = root && IsAvatarBone(root.transform, AvatarOf(root) ?? Avatar);
            // A fit made on a joint by an older version can still give the cord
            // its original mesh back. Never replay the joint's saved transform.
            if (onBone && (action != SetupAction.Restore || root == necklace || OnAvatarBone))
                return Reject("This fit was saved on an avatar bone. Select the cord, restore the original if needed, and fit the necklace on upload.");
            if (!renderer || !necklace || !root || !renderer.transform.IsChildOf(necklace.transform) ||
                !(onBone ? necklace.transform.IsChildOf(root.transform) : root == necklace))
                return Reject("Select the original necklace root and check that its cord is still present.");
            if (version != null && !version.Mesh) return Reject("This fit's mesh is missing.");
            if (action != SetupAction.Switch && !saved.original.Mesh) return Reject("The original mesh is missing.");
            var setup = action switch
            {
                SetupAction.Switch => version.Setup,
                SetupAction.Refit => saved.original.WithAdjustments(version.Setup),
                _ => saved.original
            };
            Component owner = renderer is SkinnedMeshRenderer ? renderer : renderer.GetComponent<MeshFilter>();
            if (!owner) return Reject("The cord mesh component is missing.");

            bool Reparented(Transform node, string parentId) => parentId != null && !Same(ParentId(node), parentId);
            var assigned = SharedMesh(renderer);
            var current = !assigned ? null : assigned == saved.original.Mesh ? refitBaseline ?? saved.original :
                saved.versions.FirstOrDefault(v => v.Mesh == assigned)?.Setup;
            // Attaching the necklace to a bone or moving it to another avatar gives it a new parent.
            // Its saved position means nothing there, so leave it in place and restore only what is inside it.
            bool carried = onBone || Reparented(root.transform, setup.RootParentId) ||
                current?.RootParentId != null && setup.RootParentId != null && !Same(current.RootParentId, setup.RootParentId);
            if (renderer.transform != root.transform && Reparented(renderer.transform, setup.CordParentId))
                return Reject("Return the cord to its saved parent before restoring its local position.");
            var parts = saved.RigidParts(setup, action == SetupAction.Switch ? version : null).ToArray();
            foreach (var (label, part) in parts)
            {
                if (part == null || !part.Transform || !part.Transform.IsChildOf(necklace.transform))
                    return Reject(label + " or its saved placement is missing from this necklace.");
                if (Reparented(part.Transform, part.ParentId))
                    return Reject("Return the " + label + " to its saved parent before restoring its local position.");
            }

            var targets = new HashSet<Component> { owner, root.transform, renderer.transform };
            foreach (var item in parts) targets.Add(item.part.Transform);
            if (carried) targets.Remove(root.transform);
            var conflicts = new List<string>();
            if (current == null) conflicts.Add(assigned ? "cord mesh" : "cord (missing mesh, placement cannot be verified)");
            else
            {
                foreach (var target in targets)
                {
                    if (!current.RecordsOverridesOf(target)) continue;
                    var recorded = SavedProperties(current, target).Select(change => change.Path).ToHashSet();
                    // Switching can require a new override to preserve a
                    // slider whose inherited default has changed since Bake.
                    if (target is SkinnedMeshRenderer skinTarget &&
                        PrefabUtility.GetCorrespondingObjectFromSource(skinTarget) is SkinnedMeshRenderer inherited &&
                        inherited.sharedMesh)
                        for (int i = 0; i < current.BlendShapeWeights.Count && i < inherited.sharedMesh.blendShapeCount; i++)
                            if (inherited.GetBlendShapeWeight(i) != current.BlendShapeWeights[i])
                                recorded.Add($"m_BlendShapeWeights.Array.data[{i}]");
                    var live = SetupOverride.Capture(target).Select(change => change.Path).Where(FittingField);
                    // Trying out the shapes of the body in the Inspector changes nothing worth keeping.
                    bool OfTheBody(string path) => path == "m_BlendShapeWeights.Array.size" ||
                        path.StartsWith("m_BlendShapeWeights.") && !Enumerable.Range(0, current.BlendShapeWeights.Count).Any(i => path == $"m_BlendShapeWeights.Array.data[{i}]");
                    if (!recorded.Where(path => !OfTheBody(path)).ToHashSet().SetEquals(live.Where(path => !OfTheBody(path)))) conflicts.Add(target.name + " prefab overrides");
                }
                if (root.transform != renderer.transform || !carried)
                    CheckTransform(conflicts, "Cord", renderer.transform, current.LocalPosition, current.LocalRotation, current.LocalScale);
                if (root.transform != renderer.transform && !carried)
                    CheckTransform(conflicts, "Necklace", root.transform, current.RootPosition, current.RootRotation, current.RootScale);
                foreach (var (label, destination) in parts)
                {
                    var part = current.PlacementFor(destination.TransformId);
                    if (part == null) conflicts.Add(label + " (previous placement unknown)");
                    else CheckTransform(conflicts, label, destination.Transform, part.LocalPosition, part.LocalRotation, part.LocalScale);
                }
                if (renderer is SkinnedMeshRenderer skin)
                {
                    for (int i = 0; i < current.BlendShapeWeights.Count; i++)
                        if (skin.GetBlendShapeWeight(i) != current.BlendShapeWeights[i])
                            conflicts.Add(assigned.GetBlendShapeName(i) + " adjustment");
                    if (skin.localBounds != current.LocalBounds) conflicts.Add("Cord bounds");
                }
            }
            if (!CheckConflicts(conflicts, overwriteEdits)) return false;
            ApplySetup(root.transform, renderer, owner, setup, version, action, parts.Select(item => item.part).ToArray(), targets);
            return true;
        }

        bool CheckConflicts(List<string> conflicts, bool overwriteEdits, System.Func<string, bool> confirm = null)
        {
            if (SwingWasEdited) conflicts.Add("the PhysBone of the swing");
            HistoryConflicts = conflicts;
            HistoryProblem = null;
            if (conflicts.Count == 0 || overwriteEdits) return true;
            string problem = "This would replace later edits to " + string.Join(", ", conflicts) + ".";
            return confirm?.Invoke(problem) == true || Reject(problem);
        }

        // A new permanent fit can keep some hand edits. Only ask about placements
        // that differ from the worn version and would change in the next fit.
        bool CheckLaterEdits(CordFitPreview fit, System.Func<string, bool> confirm)
        {
            var conflicts = new List<string>();
            if (BakedVersion?.Setup is CordSetup current)
            {
                using var pose = new CandidatePose();
                PlaceParts(fit, pose.Copy);
                void Check(string label, Transform node, Vector3 position, Quaternion rotation)
                {
                    if (!node || node.localPosition == position && node.localRotation == rotation) return;
                    var next = pose.Copy(node);
                    if (node.localPosition != position && node.localPosition != next.localPosition) conflicts.Add(label + " position");
                    if (node.localRotation != rotation && node.localRotation != next.localRotation) conflicts.Add(label + " rotation");
                }
                Check("Necklace", necklace.transform, current.RootPosition, current.RootRotation);
                foreach (var (label, part) in current.ActiveParts(includeCandidates: true))
                    Check(label, part.Transform, part.LocalPosition, part.LocalRotation);
                if (cord is SkinnedMeshRenderer skin && skin.localBounds != current.LocalBounds)
                    conflicts.Add("Cord bounds");
            }
            return CheckConflicts(conflicts, false, confirm);
        }

        bool Reject(string reason)
        {
            HistoryProblem = reason;
            return false;
        }

        static void CheckTransform(List<string> conflicts, string label, Transform t, Vector3 position,
            Quaternion rotation, Vector3 scale)
        {
            if (t.localPosition != position) conflicts.Add(label + " position");
            if (t.localRotation != rotation) conflicts.Add(label + " rotation");
            if (t.localScale != scale) conflicts.Add(label + " scale");
        }

        void ApplySetup(Transform root, Renderer renderer, Component owner, CordSetup setup, FitVersion version,
            SetupAction operation, Placement[] parts, HashSet<Component> targets)
        {
            string action = operation switch
            {
                SetupAction.Restore => "Restore original necklace",
                SetupAction.Refit => "Refit necklace",
                _ => "Switch necklace fit"
            };
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, action);
            try
            {
                TakeOffFollow(action, operation == SetupAction.Restore);
                foreach (var target in targets.Where(setup.RecordsOverridesOf).ToArray())
                {
                    RestorePrefabProperties(setup, target);
                    targets.Remove(target);
                }
                Undo.RecordObjects(targets.ToArray(), action);
                void Place(Transform target, Vector3 position, Quaternion rotation, Vector3 scale)
                {
                    if (!targets.Contains(target)) return;
                    target.SetLocalPositionAndRotation(position, rotation);
                    target.localScale = scale;
                }
                Place(root, setup.RootPosition, setup.RootRotation, setup.RootScale);
                Place(renderer.transform, setup.LocalPosition, setup.LocalRotation, setup.LocalScale);
                foreach (var part in parts) Place(part.Transform, part.LocalPosition, part.LocalRotation, part.LocalScale);
                // Replaying overrides alone would inherit a replacement
                // source or slider default from an edited prefab.
                bool overrideDefaults = operation != SetupAction.Restore && !targets.Contains(owner) &&
                    (SharedMesh(renderer) != setup.Mesh || owner is SkinnedMeshRenderer skin &&
                        setup.BlendShapeWeights.Where((weight, i) => skin.GetBlendShapeWeight(i) != weight).Any());
                if (targets.Contains(owner) || overrideDefaults)
                {
                    if (overrideDefaults) Undo.RecordObject(owner, action);
                    if (owner is SkinnedMeshRenderer skinned)
                    {
                        skinned.sharedMesh = setup.Mesh;
                        skinned.localBounds = setup.LocalBounds;
                        for (int i = 0; i < setup.BlendShapeWeights.Count; i++)
                            skinned.SetBlendShapeWeight(i, setup.BlendShapeWeights[i]);
                    }
                    else ((MeshFilter)owner).sharedMesh = setup.Mesh;
                    if (overrideDefaults) PrefabUtility.RecordPrefabInstancePropertyModifications(owner);
                }
                foreach (var target in targets) KeepOverride(target);

                DiscoverPieces();
                if (version != null) LoadChoices(version, operation == SetupAction.Refit ? setup.Mesh : null);
                else swing = new SwingSettings();
                if (operation == SetupAction.Switch)
                {
                    WearFollow(version.breath);
                    WearSwing(version.swing);
                }
                Undo.FlushUndoRecordObjects();
                if (operation == SetupAction.Refit)
                    refitBaseline = new CordSetup(necklace, renderer, owner, external: parts.Select(part => part.Transform));
                Undo.CollapseUndoOperations(group);
            }
            catch
            {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(group);
                throw;
            }
            finally { Undo.IncrementCurrentGroup(); }
        }

        static bool FittingField(string path) => path == "m_Mesh" || path == "m_DirtyAABB" ||
            path.StartsWith("m_AABB.") || path.StartsWith("m_BlendShapeWeights.") ||
            path.StartsWith("m_LocalPosition.") || path.StartsWith("m_LocalRotation.") || path.StartsWith("m_LocalScale.");

        static IEnumerable<SetupOverride> SavedProperties(CordSetup setup, Component target)
        {
            var id = Id(target);
            return setup.Overrides.Where(o => o.targetId == id && FittingField(o.Path));
        }

        // Revert inherited fields before replaying the recorded overrides. Writing a
        // whole Vector3 or Bounds would also override axes changed on the prefab.
        static void RestorePrefabProperties(CordSetup setup, Component target)
        {
            var saved = SavedProperties(setup, target).ToDictionary(o => o.Path);
            using var instance = new SerializedObject(target);
            foreach (var change in SetupOverride.Capture(target))
            {
                if (!FittingField(change.Path) || saved.ContainsKey(change.Path)) continue;
                var property = instance.FindProperty(change.Path);
                if (property != null && property.prefabOverride)
                    PrefabUtility.RevertPropertyOverride(property, InteractionMode.UserAction);
            }
            instance.Update();
            foreach (var change in saved.Values.OrderByDescending(o => o.Path.EndsWith(".Array.size")))
            {
                var property = instance.FindProperty(change.Path);
                if (change.Path == "m_Mesh") property.objectReferenceValue = setup.Mesh;
                else if (change.Path == "m_DirtyAABB") property.boolValue = change.Value == "1";
                else if (change.Path.EndsWith(".Array.size")) property.intValue = int.Parse(change.Value);
                else property.floatValue = float.Parse(change.Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            instance.ApplyModifiedProperties();

            // Assigning the same value Unity already inherits is a no-op. Keep
            // an explicit override so later prefab edits still leave it alone.
            var missing = saved.Values.Where(o => !instance.FindProperty(o.Path).prefabOverride).ToArray();
            if (missing.Length == 0) return;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(target);
            string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
            var source = PrefabUtility.GetCorrespondingObjectFromSourceAtPath(target, path);
            var changes = PrefabUtility.GetPropertyModifications(root).ToList();
            foreach (var change in missing)
                changes.Add(new PropertyModification
                {
                    target = source, propertyPath = change.Path, value = change.Value, objectReference = change.Reference
                });
            Undo.RegisterCompleteObjectUndo(PrefabUtility.GetPrefabInstanceHandle(root), "Restore prefab overrides");
            PrefabUtility.SetPropertyModifications(root, changes.ToArray());
        }

        // Opening a permanent fit for adjustment must leave its meshes and PhysBone in place.
        internal void ReadBakedChoices() => LoadChoices(BakedVersion, null);

        void LoadChoices(FitVersion version, Mesh refitSource)
        {
            requestedClearanceMm = version.requestedClearanceMm;
            overrideClaspClearance = version.overrideClaspClearance;
            overridePendantClearance = version.overridePendantClearance;
            claspClearanceMm = version.claspClearanceMm;
            pendantClearanceMm = version.pendantClearanceMm;
            frontDropMm = version.frontDropMm;
            horizontalShiftMm = version.horizontalShiftMm;
            drapeWidthMm = version.drapeWidthMm;
            fur = version.fur;
            furAtBack = version.furAtBack;
            overridePendantFur = version.overridePendantFur;
            pendantFur = version.pendantFur;
            pressFur = version.pressFur;
            rightShoulderSpan = version.rightShoulderSpan;
            leftShoulderSpan = version.leftShoulderSpan;
            rightShoulderLiftMm = version.rightShoulderLiftMm;
            leftShoulderLiftMm = version.leftShoulderLiftMm;
            breathing = version.breath?.clip;
            follow = version.follow;
            followExceptions = version.followExceptions?.ToList() ?? new List<string>();
            swing = version.swing?.settings.Copy() ?? new SwingSettings();
            surfaceChoices = version.surfaces.Select(saved => new SurfaceChoice(saved)).ToList();
            // A non-humanoid avatar still has animations for the necklace to follow.
            if (!avatar || UsesSurfaceOutside(avatar))
                avatar = surfaceChoices.Where(choice => choice.Source).Select(choice => AvatarAround(choice.Source.transform)).FirstOrDefault(root => root);

            if (refitSource && version.Mesh && !SameTopology(refitSource, version)) return;

            // Island sizes and display order can change with the sliders.
            var unmatched = version.pieces.ToList();
            foreach (var piece in pieces)
            {
                var match = version.pieces.FirstOrDefault(p => p.Is(piece));
                piece.Role = match?.role ?? PieceRole.Unknown;
                unmatched.Remove(match);
            }
            if (refitSource)
                missingRoles.AddRange(unmatched.Select(p => p.role)
                    .Where(role => role == PieceRole.Pendant || role == PieceRole.Clasp).Distinct());
            int index = pieces.FindIndex(p => p.Role == PieceRole.Cord);
            if (index < 0) return;
            if (index != tracedPiece) TracePiece(index);
            SelectPiece(index);
            manual = version.manual;
            landmarks = version.landmarks.ToArray();
            marked = Enumerable.Repeat(true, landmarks.Length).ToArray();
            guides = version.guides.ToList();
            if (version.anchors?.Length == landmarks.Length + guides.Count)
            {
                for (int i = 0; i < landmarks.Length; i++)
                    landmarks[i] = version.anchors[i].Follow(landmarks[i], geometry);
                for (int i = 0; i < guides.Count; i++)
                    guides[i] = version.anchors[landmarks.Length + i].Follow(guides[i], geometry);
            }
            ValidateRoles();
            UpdatePath();
            ConfirmPath();
        }
    }

    public sealed partial class NecklaceFitterWindow
    {
        static bool ReplaceLaterEdits(string problem) => !Application.isBatchMode &&
            Progress.Ask("Replace later edits?", problem, "Proceed", "Cancel");

        public bool SwitchToFit(FitVersion version, bool overwriteEdits = false) =>
            expectBaked = FinishHistoryAction(fitter.SwitchToFit(version, overwriteEdits));

        // Show what was restored instead of previewing the next fit over it.
        public bool RestoreOriginal(bool overwriteEdits = false) =>
            showOriginal = FinishHistoryAction(fitter.RestoreOriginal(overwriteEdits));

        public bool Refit(FitVersion version, bool overwriteEdits = false) =>
            FinishHistoryAction(fitter.Refit(version, overwriteEdits));

        bool FinishHistoryAction(bool changed)
        {
            if (changed) Select(fitter.Necklace);
            return changed;
        }

        void ChooseSetup(FitVersion version, bool refit = false)
        {
            bool Apply(bool overwrite) => version == null ? RestoreOriginal(overwrite) :
                refit ? Refit(version, overwrite) : SwitchToFit(version, overwrite);
            if (Apply(false) || fitter.HistoryConflicts.Count == 0) return;
            bool removing = version == null && fitter.FitsOnUpload;
            if (Progress.Ask(removing ? "Keep the current placement?" : "Replace later edits?", fitter.HistoryProblem, removing ? "Remove Fit" : "Proceed", "Cancel"))
                Apply(true);
        }

        void DrawHistoryControls()
        {
            var versions = fitter.FitVersions;
            if (versions.Count == 0) return;
            int number = 0;
            foreach (var version in versions)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    using (new EditorGUI.DisabledScope(true))
                        EditorGUILayout.ObjectField($"Fit {++number} · {version.RequestedClearanceMm:0.###} mm", version.Mesh, typeof(Mesh), false);
                    using (new EditorGUI.DisabledScope(!version.Mesh))
                    {
                        if (GUILayout.Button(version.Mesh ? "Switch to fit" : "Missing mesh")) Later(() => ChooseSetup(version));
                        if (GUILayout.Button(new GUIContent("Refit", "Use this fit’s choices and the original shape.")))
                            Later(() => ChooseSetup(version, refit: true));
                    }
                }
                foreach (string failure in version.Failures)
                    EditorGUILayout.HelpBox("Accepted failure · " + failure, MessageType.Warning);
                foreach (string advisory in version.Advisories)
                    EditorGUILayout.HelpBox(advisory, MessageType.Info);
            }
            if (GUILayout.Button("Restore Original")) Later(() => ChooseSetup(null));
            if (fitter.HistoryProblem != null)
                EditorGUILayout.HelpBox(fitter.HistoryProblem, MessageType.Warning);
        }
    }
}
