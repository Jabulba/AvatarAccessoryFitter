using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public enum CordLandmark { Front, RightShoulder, Back, LeftShoulder }

    public sealed partial class NecklaceFitter : ScriptableObject
    {
        [SerializeField] GameObject necklace;
        [SerializeField] Renderer cord;
        [SerializeField] CordGeometry geometry = new();
        [SerializeField] Vector3[] path = {};
        [SerializeField] Vector3[] landmarks = new Vector3[4];
        [SerializeField] bool[] marked = new bool[4];
        [SerializeField] List<Vector3> guides = new();
        [SerializeField] bool confirmed;
        [SerializeField] bool manual;
        [SerializeField] string problem;
        [SerializeField] bool hasProblemPoint;
        [SerializeField] Vector3 problemPoint;

        public GameObject Necklace => necklace;
        public Renderer CordRenderer => cord;
        public IReadOnlyList<Vector3> CordPath
        {
            get { RefreshCord(); return WorldPath(); }
        }
        internal IEnumerable<Vector3> MarkCandidates =>
            (geometry.Sections.Length == 0 ? geometry.Surface : geometry.Sections).Select(cord.transform.TransformPoint);
        internal IEnumerable<Vector3> GuidePoints => guides.Select(cord.transform.TransformPoint);
        public string PathProblem
        {
            get
            {
                RefreshCord();
                if (!cord || !geometry.Mesh) return "Select a necklace with one continuous tube.";
                if (histories.TryGetValue(cord, out var saved) && saved && saved.ChangedTopology(SharedMesh(cord)))
                    return "The original mesh topology changed. Refit to review the pieces and confirm a new path.";
                if (missingRoles.Count != 0)
                    return "Saved " + string.Join(", ", missingRoles) + " missing. Replace or remove the missing role before fitting.";
                if (RoleProblem() is string issue) return issue;
                var barrel = InspectionBarrel();
                if (barrel != null)
                {
                    bool endsAtClasp = ConnectsCordEnds(barrel);
                    if (claspPath == ClaspPathChoice.Join && endsAtClasp)
                        return "The joined path crosses a gap. Choose Split path at clasp to stop at the two cord ends.";
                    if (claspPath == ClaspPathChoice.Split && !endsAtClasp)
                        return "The split path stops inside a continuous tube. Choose Join path through clasp.";
                }
                return string.IsNullOrEmpty(problem) ? null : problem;
            }
        }
        public Vector3? PathProblemPoint => PathProblem == problem && hasProblemPoint
            ? cord.transform.TransformPoint(problemPoint) : null;

        public bool HasDetectedCord
        {
            get { RefreshCord(); return geometry.Sections.Length > 0; }
        }
        public bool FollowDetectedCord => HasDetectedCord && !manual;
        public bool PathConfirmed => PathProblem == null && confirmed;

        internal static Mesh SharedMesh(Renderer renderer) => renderer is SkinnedMeshRenderer skinned
            ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;

        public void SelectNecklace(GameObject root)
        {
            Undo.ClearUndo(this);
            if (root != necklace)
            {
                surfaceChoices.Clear();
                avatar = null;
            }
            necklace = root;
            DiscoverPieces();
        }

        void SuggestMarks()
        {
            var sections = geometry.Sections;
            if (sections.Length == 0) return;
            manual = false;
            int front = geometry.OpenTube
                ? System.Array.IndexOf(sections, sections.OrderByDescending(p => p.z).First()) : 0;
            int direction = geometry.OpenTube &&
                sections[(front + 1) % sections.Length].x < sections[(front + sections.Length - 1) % sections.Length].x ? -1 : 1;
            for (int i = 0; i < landmarks.Length; i++)
            {
                landmarks[i] = sections[(front + sections.Length + direction * i * sections.Length / landmarks.Length) % sections.Length];
                marked[i] = true;
            }
            if (!geometry.OpenTube) landmarks[(int)CordLandmark.Front] = SuggestAttachment(sections);
            UpdatePath();
        }

        public bool ConfirmPath()
        {
            confirmed = PathProblem == null;
            return confirmed;
        }

        public void ClearPath()
        {
            RefreshCord();
            BeginEdit("Clear cord marks");
            ResetMarks(manual);
        }

        public void SetFollowDetectedCord(bool follow)
        {
            if (!HasDetectedCord || follow == !manual) return;
            BeginEdit(follow ? "Follow detected cord" : "Interpolate cord marks");
            manual = !follow;
            UpdatePath();
        }

        public void RestoreSuggestedPath()
        {
            if (!HasDetectedCord) return;
            BeginEdit("Restore suggested path");
            ResetMarks();
            SuggestMarks();
        }

        void ResetMarks(bool manualPath = true)
        {
            confirmed = false;
            manual = manualPath;
            guides.Clear();
            marked = new bool[landmarks.Length];
            UpdatePath();
        }

        public Vector3? Landmark(CordLandmark point)
        {
            RefreshCord();
            return cord && marked[(int)point] ? cord.transform.TransformPoint(landmarks[(int)point]) : (Vector3?)null;
        }

        public void Mark(CordLandmark point, Vector3 worldPoint)
        {
            if (!cord) return;
            RefreshCord();
            BeginEdit("Mark " + ObjectNames.NicifyVariableName(point.ToString()));
            int i = (int)point;
            marked[i] = true;
            landmarks[i] = cord.transform.InverseTransformPoint(worldPoint);
            UpdatePath();
        }

        public void AddGuide(Vector3 worldPoint)
        {
            RefreshCord();
            if (!cord || path.Length == 0) return;
            BeginEdit("Add cord guide");
            guides.Add(cord.transform.InverseTransformPoint(worldPoint));
            UpdatePath();
        }

        void BeginEdit(string name)
        {
            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(this, name);
            confirmed = false;
        }

        void UpdatePath()
        {
            hasProblemPoint = false;
            path = System.Array.Empty<Vector3>();
            for (int i = 0; i < marked.Length; i++)
            {
                if (marked[i]) continue;
                problem = "Mark " + ObjectNames.NicifyVariableName(((CordLandmark)i).ToString()) +
                    " on the cord to complete the path.";
                return;
            }
            bool traced = !manual && geometry.Sections.Length > 0;
            var trace = traced ? geometry.Sections : CordTrace.Interpolate(landmarks);
            path = CordTrace.ApplyMarks(trace, landmarks.Concat(guides), traced, out bool conflict, traced && geometry.OpenTube);
            if (!traced && geometry.OpenTube) path = CordTrace.TrimToEnds(path, geometry);
            problem = conflict ? "Overlapping marks. Undo or move the guide to a different place along the cord."
                : CordTrace.Check(path, geometry, out problemPoint);
            hasProblemPoint = !conflict && problem != null;
        }
    }
}
