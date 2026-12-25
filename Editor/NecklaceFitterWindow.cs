using System;
using System.Collections.Generic;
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
            var window = GetWindow<NecklaceFitterWindow>("Necklace Fitter");
            window.minSize = new Vector2(330, 420);
            if (window.fitter.Necklace) return;
            window.ReviewSelection();
            // A finished necklace skips the step where the avatar is chosen.
            if (window.step != FitStep.Choose) window.ShowAvatar(window.fitter.AttachmentAvatar);
        }

        /// <summary>Open the window with this necklace.</summary>
        public static void Open(GameObject necklace)
        {
            var window = GetWindow<NecklaceFitterWindow>("Necklace Fitter");
            window.minSize = new Vector2(330, 420);
            window.Select(necklace);
        }

        void OnEnable()
        {
            autoRepaintOnSceneChange = true;
            wantsMouseMove = wantsMouseEnterLeaveWindow = true;
            if (!fitter) fitter = DraftFor(null);
            SceneView.duringSceneGui += DrawScene;
            Undo.undoRedoPerformed += Refresh;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        void OnDisable()
        {
            // The fit itself does not survive a script reload. Recognize it again afterwards.
            expectBaked |= ShowsBakedResult;
            RememberNecklace();
            SceneView.duringSceneGui -= DrawScene;
            Undo.undoRedoPerformed -= Refresh;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            StopWaiting();
            RestoreScene();
            foreach (var shape in new[] { pointedShape, problemShape, surfaceWire }.Concat(faceWires.Values)) DestroyImmediate(shape);
            faceWires.Clear();
            problemFit = null;
            SceneView.RepaintAll();
        }

        void OnDestroy()
        {
            DisposeDrafts();
            Scratch.Release();
        }

        void Refresh()
        {
            stale = true;
            Repaint();
            SceneView.RepaintAll();
        }

        public void Select(GameObject root)
        {
            if (root && (EditorUtility.IsPersistent(root) || !root.scene.isLoaded)) return;
            placement = Placement.None;
            picking = false;
            showAutomaticFit = false;
            fitComparisonVisible = false;
            EndShoulderDrag();
            CancelFrontDrag();
            RestoreScene();
            fitter = DraftFor(ResolveNecklace(root));
            displayedFit = automaticFit = bakedFit = triedOn = letGo = null;
            afterwards = null;
            bakedBody = null;
            status = null;
            expectBaked = showOriginal = panelDrag = false;
            nearNeck = null;
            displayedSurface = null;
            ready = false;
            selectedSection = -1;
            attachTo = null;
            otherBone = null;
            avatarCleared = false;
            step = fitter.CurrentFit != null ? FitStep.Done : fitter.HasFittingSurface ? FitStep.Adjust : FitStep.Choose;
            breathNote = null;
            Refresh();
        }

        void DrawPathControls()
        {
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

        static void DrawCordPath(IReadOnlyList<Vector3> path, bool open)
        {
            if (path.Count < 2) return;
            Handles.DrawAAPolyLine(3, (open ? path : path.Append(path[0])).ToArray());
            if (!open) return;
            foreach (var end in new[] { path[0], path[^1] })
                Handles.DotHandleCap(0, end, Quaternion.identity, HandleUtility.GetHandleSize(end) * .035f, EventType.Repaint);
        }

        bool DecidesPieces => NeedsHelp || placement != Placement.None || showAdvanced && (showPieces || showPath);

        void DrawScene(SceneView view)
        {
            if (!fitter || Playing) return;
            if (Event.current.type == EventType.Layout)
            {
                if (stale) CatchUp();
                if (!Progress.Active) UpdateSolidPreview();
            }
            if (clipping) ClipInScene(view);
            if (Event.current.type == EventType.Repaint)
            {
                if (ShowsMeasurements) DrawFittingSurface(displayedSurface);
                if (pointedMesh) Paint(pointedShape, new Color(.4f, .7f, 1, .5f));
            }
            if (showAutomaticFit)
            {
                var depth = Handles.zTest;
                try
                {
                    Handles.zTest = CompareFunction.Always;
                    if (showAdvanced && showPieces && !Dragging && !clipping && Event.current.type == EventType.Repaint) DrawSelectedPieces();
                    if (ShowsMeasurements) DrawFitPreview();
                    else DrawFit();
                }
                finally { Handles.zTest = depth; }
                return;
            }
            if (!fitter.CordRenderer || AlreadyFitted) return;
            // Outline the pieces and the cord path only while there is something to decide about them.
            if (!DecidesPieces) return;
            DrawPieces();
            if (Event.current.type == EventType.Repaint)
            {
                using var drawing = new Handles.DrawingScope(fitter.PathProblem == null ? Color.yellow : Color.red);
                DrawCordPath(fitter.CordPath, fitter.OpenCord);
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
