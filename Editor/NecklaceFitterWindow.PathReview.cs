using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitterWindow
    {
        bool inspectProposal;
        CordLandmark correctionShoulder;

        public void SelectCorrectionSection(int section)
        {
            if (VisibleCorrection == null) return;
            inspectProposal = true;
            selectedSection = section;
            Refresh();
        }

        CordFitPreview MagnifiedFit(CordFitPreview current) =>
            inspectProposal ? CorrectionFor(current) ?? current : current;

        CordFitPreview correctionSource, correctionProposal;

        public string CorrectionProblem => correctionSource != null && correctionProposal == null &&
            showAutomaticFit && correctionSource == fitter.PreviewEditedFit() ?
            "This lift is already at the available span limit. Try reducing its height." : null;

        public CordFitPreview VisibleCorrection =>
            correctionProposal == null ? null : CorrectionFor(showAutomaticFit ? fitter.PreviewEditedFit() : null);

        CordFitPreview CorrectionFor(CordFitPreview edited)
        {
            if (correctionSource != edited) correctionSource = correctionProposal = null;
            return correctionProposal;
        }

        public CordFitPreview PreviewCorrection(CordLandmark shoulder)
        {
            inspectProposal = false;
            correctionSource = correctionProposal = null;
            var baseline = showAutomaticFit ? fitter.PreviewAutomaticFit() : null;
            if (baseline == null || fitter.ShoulderLiftMm(shoulder) == 0 ||
                fitter.ShoulderSpan(shoulder) == LiftSpan.Spread) return null;

            correctionShoulder = shoulder;
            correctionSource = fitter.PreviewEditedFit(baseline);
            LiftSpan Proposed(CordLandmark side) => shoulder == side ? LiftSpan.Spread : fitter.ShoulderSpan(side);
            correctionProposal = baseline.WithCorrections(fitter, fitter.DrapeWidthMm,
                fitter.ShoulderLiftMm(CordLandmark.RightShoulder), fitter.ShoulderLiftMm(CordLandmark.LeftShoulder),
                Proposed(CordLandmark.RightShoulder), Proposed(CordLandmark.LeftShoulder));
            if (correctionProposal.Vertices.SequenceEqual(correctionSource.Vertices)) correctionProposal = null;
            Refresh();
            return correctionProposal;
        }

        public void CancelCorrection()
        {
            inspectProposal = false;
            correctionSource = correctionProposal = null;
            Refresh();
        }

        public void AcceptCorrection()
        {
            // Reject a stale proposal if the pose, surface or edits changed.
            if (VisibleCorrection != null)
                fitter.SetLiftSpan(correctionShoulder, LiftSpan.Spread);
            CancelCorrection();
        }

        static string Symbol(CordPathFinding finding) => finding.Kind switch
        {
            CordPathIssue.SelfIntersection => "X",
            CordPathIssue.Reversal => "!",
            _ => "~"
        };

        void DrawPathReview(CordFitPreview fit)
        {
            EditorGUILayout.LabelField("Cord path review", EditorStyles.boldLabel);
            var proposed = CorrectionFor(fit);
            if (proposed == null)
            {
                DrawFindings(fit);
                if (CorrectionProblem is string problem) EditorGUILayout.HelpBox(problem, MessageType.Info);
                return;
            }
            int section = fit.LandmarkSection(correctionShoulder);
            string label = ObjectNames.NicifyVariableName(correctionShoulder.ToString());
            float lift = fitter.ShoulderLiftMm(correctionShoulder);
            EditorGUILayout.LabelField($"{label} · Spread the lift and keep {lift:+0.###;-0.###;0} mm",
                EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField($"Current bend {fit.BendDegrees(section):0.#}° · Proposed {proposed.BendDegrees(section):0.#}°");
            EditorGUILayout.LabelField("Current fit", EditorStyles.boldLabel);
            DrawFindings(fit);
            EditorGUILayout.LabelField("Proposed fit  " + proposed.Clearance.Label, EditorStyles.wordWrappedLabel);
            DrawFindings(proposed);
            using var actions = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("Cancel")) CancelCorrection();
            if (GUILayout.Button("Accept correction")) AcceptCorrection();
        }

        void DrawFindings(CordFitPreview fit)
        {
            if (fit.PathFindings.Count == 0) EditorGUILayout.LabelField("Path clear");
            foreach (var finding in fit.PathFindings)
            {
                using var row = new EditorGUILayout.HorizontalScope();
                if (GUILayout.Button($"{Symbol(finding)}  Section {finding.Section + 1}", GUILayout.Width(105)))
                {
                    if (fit == correctionProposal) SelectCorrectionSection(finding.Section);
                    else SelectAutomaticFitSection(finding.Section);
                }
                var status = finding.IsFailure ? "Failure" : "Advisory";
                EditorGUILayout.LabelField(status + " · " + finding.Explanation, EditorStyles.wordWrappedLabel);
            }
        }

        void DrawLiftSpan(CordLandmark shoulder)
        {
            if (fitter.ShoulderLiftMm(shoulder) == 0) return;
            using var row = new EditorGUILayout.HorizontalScope();
            var span = fitter.ShoulderSpan(shoulder);
            EditorGUILayout.LabelField("Span  " + span, GUILayout.Width(105));
            bool narrow = span == LiftSpan.Narrow;
            if (GUILayout.Button(narrow ? "Local" : "Narrow"))
            {
                fitter.SetLiftSpan(shoulder, narrow ? LiftSpan.Local : LiftSpan.Narrow);
                Refresh();
            }
            if (span != LiftSpan.Spread && GUILayout.Button("Preview correction")) PreviewCorrection(shoulder);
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
