using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        static string Symbol(CordPathFinding finding) => finding.Kind switch
        {
            CordPathIssue.SelfIntersection => "X",
            CordPathIssue.Reversal => "!",
            _ => "~"
        };

        void DrawPathReview(CordFitPreview fit)
        {
            EditorGUILayout.LabelField("Cord path review", EditorStyles.boldLabel);
            if (fit.PathFindings.Count == 0) EditorGUILayout.LabelField("Path clear");
            foreach (var finding in fit.PathFindings)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button($"{Symbol(finding)}  Section {finding.Section + 1}", GUILayout.Width(105)))
                    SelectAutomaticFitSection(finding.Section);
                var status = finding.IsFailure ? "Failure" : "Advisory";
                EditorGUILayout.LabelField(status + " · " + finding.Explanation, EditorStyles.wordWrappedLabel);
            }
        }

        void DrawLiftSpan(CordLandmark shoulder)
        {
            if (fitter.ShoulderLiftMm(shoulder) == 0) return;
            var span = fitter.ShoulderSpan(shoulder);
            var chosen = (LiftSpan)EditorGUILayout.EnumPopup(new GUIContent(ObjectNames.NicifyVariableName(shoulder.ToString()) + " lift",
                "How much of the cord the lift affects. Spread is the gentlest bend."), span);
            if (chosen == span) return;
            fitter.SetLiftSpan(shoulder, chosen);
            Refresh();
        }

        static void DrawPathMarks(CordFitPreview fit, CordFitPreview reference, Camera camera)
        {
            Handles.color = new Color(.28f, .66f, 1f);
            var path = fit.Path;
            for (int i = 0; i < path.Count - (fit.OpenCord ? 1 : 0); i++)
            {
                int next = (i + 1) % path.Count;
                if (path[i] != reference.Path[i] || path[next] != reference.Path[next])
                    Handles.DrawAAPolyLine(3, path[i], path[next]);
            }

            int row = 0;
            foreach (var finding in fit.PathFindings)
            {
                int i = finding.Section;
                var point = path[i];
                var color = finding.IsFailure ? new Color(1, .22f, .18f) : new Color(1, .71f, .12f);
                Handles.color = color;
                if (!fit.OpenCord || i > 0)
                    Handles.DrawAAPolyLine(5, path[(i + path.Count - 1) % path.Count], point);
                if (!fit.OpenCord || i + 1 < path.Count)
                    Handles.DrawAAPolyLine(5, point, path[(i + 1) % path.Count]);
                float size = HandleUtility.GetHandleSize(point);
                Handles.DrawSolidDisc(point, camera.transform.forward, size * .05f);
                var label = point + camera.transform.up * (size * (.28f + .23f * (row++ % 4)));
                Handles.DrawLine(point, label);
                Handles.Label(label, Symbol(finding) + "  " + finding.Explanation,
                    new GUIStyle(EditorStyles.whiteBoldLabel) { normal = { textColor = color } });
            }
        }
    }
}
