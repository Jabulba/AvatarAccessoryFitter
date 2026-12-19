using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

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
            if (!fitter)
            {
                fitter = CreateInstance<NecklaceFitter>();
                fitter.hideFlags = HideFlags.HideAndDontSave;
            }
            SceneView.duringSceneGui += DrawScene;
            Undo.undoRedoPerformed += Refresh;
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= DrawScene;
            Undo.undoRedoPerformed -= Refresh;
            SceneView.RepaintAll();
        }

        void OnDestroy()
        {
            if (fitter) DestroyImmediate(fitter);
        }

        void Refresh()
        {
            Repaint();
            SceneView.RepaintAll();
        }

        void Select(GameObject root)
        {
            placement = Placement.None;
            picking = false;
            fitter.SelectNecklace(root);
            Refresh();
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var selected = (GameObject)EditorGUILayout.ObjectField("Necklace", fitter.Necklace, typeof(GameObject), true);
            if (selected != fitter.Necklace && !EditorUtility.IsPersistent(selected)) Select(selected);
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
            EditorGUILayout.EndScrollView();
        }

        void DrawPathControls()
        {
            EditorGUILayout.LabelField("Cord path", EditorStyles.boldLabel);
            GUILayout.Label(fitter.CordRenderer.name, EditorStyles.miniLabel);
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
            if (GUILayout.Button("Clear path and mark from scratch"))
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
            if (fitter && Event.current.type == EventType.Repaint) DrawFittingSurface();
            if (!fitter || !fitter.CordRenderer) return;
            DrawPieces();
            if (Event.current.type == EventType.Repaint)
            {
                using var drawing = new Handles.DrawingScope(fitter.PathProblem == null ? Color.yellow : Color.red);
                if (fitter.InspectionBarrel == null || showClaspPath)
                {
                    var path = fitter.CordPath;
                    if (path.Count > 1)
                    {
                        bool split = fitter.ClaspPath == ClaspPathChoice.Split;
                        Handles.DrawAAPolyLine(3, split ? path.ToArray() : path.Append(path[0]).ToArray());
                        if (split)
                            foreach (var end in new[] { path[0], path[^1] })
                                Handles.DotHandleCap(0, end, Quaternion.identity, HandleUtility.GetHandleSize(end) * .035f, EventType.Repaint);
                    }
                }
                foreach (CordLandmark landmark in Enum.GetValues(typeof(CordLandmark)))
                    if (fitter.Landmark(landmark) is Vector3 point)
                        Handles.Label(point, ObjectNames.NicifyVariableName(landmark.ToString()));
                foreach (var guide in fitter.GuidePoints) Handles.Label(guide, "Guide");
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
