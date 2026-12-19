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
        int editing = -1;
        bool picking;

        [MenuItem("Tools/Avatar Accessory Fitter/Necklace")]
        public static void Open()
        {
            var window = GetWindow<NecklaceFitterWindow>("Necklace Fitter");
            if (!window.fitter.Necklace && Selection.activeGameObject &&
                !EditorUtility.IsPersistent(Selection.activeGameObject))
                window.Select(Selection.activeGameObject);
        }

        void OnEnable()
        {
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
            editing = -1;
            picking = false;
            fitter.SelectNecklace(root);
            Refresh();
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var selected = (GameObject)EditorGUILayout.ObjectField("Necklace", fitter.Necklace, typeof(GameObject), true);
            if (selected != fitter.Necklace && !EditorUtility.IsPersistent(selected)) Select(selected);
            if (fitter.CordRenderer) DrawPathControls();
            if (fitter.PathProblem != null)
                EditorGUILayout.HelpBox(fitter.PathProblem, MessageType.Warning);
            else if (fitter.PathConfirmed)
                EditorGUILayout.HelpBox("Cord path confirmed.", MessageType.Info);
            using (new EditorGUI.DisabledScope(fitter.PathProblem != null || fitter.PathConfirmed))
                if (GUILayout.Button("Confirm path")) fitter.ConfirmPath();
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
                    StartMark((int)landmark, point);
            }
            using (new EditorGUI.DisabledScope(fitter.CordPath.Count == 0))
                if (GUILayout.Button("Add guide")) StartMark(4, null);
            if (editing >= 0)
            {
                EditorGUILayout.HelpBox("Click near the cord in the Scene view. Adjust the handle to the tube center.", MessageType.Info);
                cursor = EditorGUILayout.Vector3Field("World position", cursor);
                if (GUILayout.Button("Place point"))
                {
                    if (editing == 4) fitter.AddGuide(cursor);
                    else fitter.Mark((CordLandmark)editing, cursor);
                    editing = -1;
                    Refresh();
                }
                if (GUILayout.Button("Cancel")) { editing = -1; Refresh(); }
            }
            if (GUILayout.Button("Clear path and mark from scratch"))
            {
                editing = -1;
                fitter.ClearPath();
                Refresh();
            }
        }

        void StartMark(int index, Vector3? point)
        {
            editing = index;
            cursor = point ?? fitter.CordRenderer.bounds.center;
            picking = true;
            SceneView.RepaintAll();
        }

        void DrawScene(SceneView view)
        {
            if (!fitter || !fitter.CordRenderer) return;
            if (Event.current.type == EventType.Repaint)
            {
                Handles.DrawOutline(new[] { fitter.CordRenderer }, Color.cyan, Color.cyan, 1f);
                using var drawing = new Handles.DrawingScope(fitter.PathProblem == null ? Color.yellow : Color.red);
                var path = fitter.CordPath;
                if (path.Count > 0) Handles.DrawAAPolyLine(3, path.Append(path[0]).ToArray());
                foreach (CordLandmark landmark in Enum.GetValues(typeof(CordLandmark)))
                    if (fitter.Landmark(landmark) is Vector3 point)
                        Handles.Label(point, ObjectNames.NicifyVariableName(landmark.ToString()));
                foreach (var guide in fitter.GuidePoints) Handles.Label(guide, "Guide");
            }

            if (editing < 0) return;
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
