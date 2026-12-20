using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow : EditorWindow
    {
        [SerializeField] NecklaceFitter fitter;
        Vector2 scroll;
        Vector3 cursor;
        enum Placement { None, Landmark, Guide }
        Placement placement;
        CordLandmark target;
        bool picking;

        public NecklaceFitter Workflow => fitter;

        [MenuItem("Tools/Avatar Accessory Fitter/Necklace")]
        public static void Open()
        {
            GetWindow<NecklaceFitterWindow>("Necklace Fitter").ReviewSelection();
        }

        public void ReviewSelection()
        {
            if (!fitter.Necklace && Selection.activeGameObject &&
                !EditorUtility.IsPersistent(Selection.activeGameObject))
                Select(Selection.activeGameObject);
        }

        void OnEnable()
        {
            autoRepaintOnSceneChange = true;
            if (!fitter) fitter = DraftFor(null);
            SceneView.duringSceneGui += DrawScene;
            Undo.undoRedoPerformed += RefreshAfterUndo;
        }

        void OnDisable()
        {
            if (proposedSurfaces) CancelProjection();
            SceneView.duringSceneGui -= DrawScene;
            Undo.undoRedoPerformed -= RefreshAfterUndo;
            SceneView.RepaintAll();
        }

        void OnDestroy()
        {
            DisposeDrafts();
        }

        void RefreshAfterUndo()
        {
            appliedFit = null;
            Refresh();
        }

        void Refresh()
        {
            Repaint();
            SceneView.RepaintAll();
        }

        public void Select(GameObject root)
        {
            if (root && (EditorUtility.IsPersistent(root) || !root.scene.isLoaded)) return;
            placement = Placement.None;
            picking = false;
            if (proposedSurfaces) CancelProjection();
            appliedFit = null;
            showAutomaticFit = false;
            fitComparisonVisible = false;
            correctionSource = correctionProposal = null;
            EndShoulderDrag();
            draggingFront = null;
            FrontDragPreview = null;
            DeclinePlacement();
            fitter = DraftFor(ResolveNecklace(root));
            displayedSurfaceChoices = null;
            ClearCounterpartPicker();
            Refresh();
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (proposedSurfaces)
            {
                DrawProjectionControls();
                EditorGUILayout.EndScrollView();
                return;
            }
            var selected = (GameObject)EditorGUILayout.ObjectField("Necklace", fitter.Necklace, typeof(GameObject), true);
            if (selected != fitter.Necklace && !EditorUtility.IsPersistent(selected)) Select(selected);
            DrawHistoryControls();
            DrawGeneratedMeshes();
            DrawPieceControls();
            DrawClaspInspection();
            if (fitter.CordRenderer) DrawPathControls();
            if (fitter.PathProblem != null)
                EditorGUILayout.HelpBox(fitter.PathProblem, MessageType.Warning);
            else if (fitter.PathConfirmed)
                EditorGUILayout.HelpBox("Cord path confirmed.", MessageType.Info);
            using (new EditorGUI.DisabledScope(fitter.PathProblem != null || fitter.PathConfirmed))
                if (GUILayout.Button("Confirm path")) fitter.ConfirmPath();
            DrawFittingSurfaceControls();
            DrawFitControls();
            if (showAutomaticFit && requestedFront == null) DrawBakeControls();
            if (fitter.Necklace) DrawCounterpartControls();
            EditorGUILayout.EndScrollView();
        }

        void DrawPathControls()
        {
            EditorGUILayout.LabelField("Cord path", EditorStyles.boldLabel);
            GUILayout.Label(fitter.CordRenderer.name, EditorStyles.miniLabel);
            bool detected = fitter.HasDetectedCord;
            if (detected)
            {
                bool follow = fitter.FollowDetectedCord;
                if (EditorGUILayout.ToggleLeft(new GUIContent("Follow detected cord",
                    "Use the detected centerline between marks. Turn off to draw the curve from marks and guides alone."), follow) != follow)
                {
                    fitter.SetFollowDetectedCord(!follow);
                    Refresh();
                }
                if (!fitter.FollowDetectedCord)
                    EditorGUILayout.HelpBox("Using marks and guides alone. Enable Follow detected cord to keep your points and follow the tube between them.", MessageType.Info);
            }
            foreach (CordLandmark landmark in Enum.GetValues(typeof(CordLandmark)))
            {
                Vector3? point = fitter.Landmark(landmark);
                string label = ObjectNames.NicifyVariableName(landmark.ToString());
                if (GUILayout.Button((point.HasValue ? "Move " : "Mark ") + label))
                    StartMark(landmark, point);
            }
            using (new EditorGUI.DisabledScope(fitter.CordPath.Count == 0))
                if (GUILayout.Button("Add guide")) StartMark(null, null);
            if (placement != Placement.None)
            {
                EditorGUILayout.HelpBox("Click near the cord in the Scene view. Adjust the handle to the tube center.", MessageType.Info);
                cursor = EditorGUILayout.Vector3Field("World position", cursor);
                if (GUILayout.Button("Place point"))
                {
                    if (placement == Placement.Guide) fitter.AddGuide(cursor);
                    else fitter.Mark(target, cursor);
                    placement = Placement.None;
                    Refresh();
                }
                if (GUILayout.Button("Cancel")) { placement = Placement.None; Refresh(); }
            }
            if (detected && GUILayout.Button(new GUIContent("Restore suggested path",
                "Replace all marks and guides with the original suggestion for this cord.")))
            {
                placement = Placement.None;
                fitter.RestoreSuggestedPath();
                Refresh();
            }
            if (GUILayout.Button("Clear marks and guides"))
            {
                placement = Placement.None;
                fitter.ClearPath();
                Refresh();
            }
        }

        void StartMark(CordLandmark? landmark, Vector3? point)
        {
            placement = landmark.HasValue ? Placement.Landmark : Placement.Guide;
            target = landmark.GetValueOrDefault();
            cursor = point ?? fitter.CordRenderer.bounds.center;
            picking = true;
            SceneView.RepaintAll();
        }

        void DrawScene(SceneView view)
        {
            if (!fitter) return;
            bool repaint = Event.current.type == EventType.Repaint;
            if (repaint || showAutomaticFit)
            {
                var preview = fitter.CaptureFittingSurface();
                if (repaint) DrawFittingSurface(preview);
                if (showAutomaticFit)
                {
                    var depth = Handles.zTest;
                    try
                    {
                        Handles.zTest = CompareFunction.Always;
                        DrawFitPreview(preview);
                    }
                    finally { Handles.zTest = depth; }
                    return;
                }
            }
            if (!fitter.CordRenderer) return;
            DrawPieces();
            if (Event.current.type == EventType.Repaint)
            {
                using var drawing = new Handles.DrawingScope(fitter.PathProblem == null ? Color.yellow : Color.red);
                var path = VisibleSceneCordPath;
                foreach (var segment in path.Segments) Handles.DrawAAPolyLine(3, segment.start, segment.end);
                foreach (var end in path.Endpoints)
                    Handles.DotHandleCap(0, end, Quaternion.identity, HandleUtility.GetHandleSize(end) * .035f, EventType.Repaint);
                foreach (CordLandmark landmark in Enum.GetValues(typeof(CordLandmark)))
                    if (fitter.Landmark(landmark) is Vector3 point)
                        Handles.Label(point, ObjectNames.NicifyVariableName(landmark.ToString()));
                foreach (var guide in fitter.GuidePoints) Handles.Label(guide, "Guide");
                if (fitter.PathProblemPoint is Vector3 spot)
                {
                    var camera = view.camera.transform;
                    float radius = HandleUtility.GetHandleSize(spot) * .09f;
                    var depth = Handles.zTest;
                    try
                    {
                        Handles.zTest = CompareFunction.Always;
                        Handles.DrawWireDisc(spot, camera.forward, radius, 3);
                        Handles.Label(spot + camera.up * radius * 2, "Check path here", EditorStyles.whiteBoldLabel);
                    }
                    finally { Handles.zTest = depth; }
                }
            }

            if (placement == Placement.None) return;
            var e = Event.current;
            if (picking && !e.alt)
            {
                HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                if (e.type == EventType.MouseDown && e.button == 0)
                {
                    cursor = fitter.MarkCandidates.OrderBy(p =>
                        (HandleUtility.WorldToGUIPoint(p) - e.mousePosition).sqrMagnitude).FirstOrDefault();
                    picking = false;
                    e.Use();
                    Refresh();
                }
            }
            EditorGUI.BeginChangeCheck();
            cursor = Handles.PositionHandle(cursor, Quaternion.identity);
            if (EditorGUI.EndChangeCheck()) Repaint();
        }
    }
}
