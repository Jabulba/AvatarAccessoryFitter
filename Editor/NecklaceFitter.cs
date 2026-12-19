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

        public GameObject Necklace => necklace;
        public Renderer CordRenderer => cord;
        public IReadOnlyList<Vector3> CordPath
        {
            get
            {
                RefreshCord();
                return cord ? path.Select(cord.transform.TransformPoint).ToArray() : System.Array.Empty<Vector3>();
            }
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
                if (!geometry.ClosedTube) return "Select one unbranched closed cord. Separate welded pieces in a mesh editor.";
                return string.IsNullOrEmpty(problem) ? null : problem;
            }
        }
        public bool PathConfirmed => PathProblem == null && confirmed;

        static Mesh SharedMesh(Renderer renderer) => renderer is SkinnedMeshRenderer skinned
            ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;

        void RefreshCord()
        {
            if (!cord) return;
            var mesh = SharedMesh(cord);
            if (mesh == geometry.Mesh && CordTrace.Signature(mesh) == geometry.Signature) return;
            DiscoverPieces();
        }

        public void SelectNecklace(GameObject root)
        {
            Undo.ClearUndo(this);
            necklace = root;
            DiscoverPieces();
        }

        void DiscoverPieces()
        {
            cord = null;
            geometry = new CordGeometry();
            ResetMarks();
            if (!necklace) return;
            var pieces = necklace.GetComponentsInChildren<Renderer>(true)
                .Where(r => SharedMesh(r))
                .SelectMany(r => NecklacePiece.Capture(r, SharedMesh(r)))
                .OrderByDescending(p => p.Bounds.size.sqrMagnitude);
            foreach (var piece in pieces)
            {
                var candidate = CordTrace.Analyze(SharedMesh(piece.Renderer), piece);
                if (cord && !candidate.ClosedTube) continue;
                cord = piece.Renderer;
                geometry = candidate;
                if (geometry.ClosedTube) break;
            }
            SuggestMarks();
        }

        void SuggestMarks()
        {
            var sections = geometry.Sections;
            if (sections.Length == 0) return;
            manual = false;
            for (int i = 0; i < landmarks.Length; i++)
            {
                landmarks[i] = sections[i * sections.Length / landmarks.Length];
                marked[i] = true;
            }
            UpdatePath();
        }

        public bool ConfirmPath()
        {
            confirmed = PathProblem == null;
            return confirmed;
        }

        public void ClearPath()
        {
            BeginEdit("Clear cord path");
            ResetMarks();
        }

        void ResetMarks()
        {
            confirmed = false;
            manual = true;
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
            path = System.Array.Empty<Vector3>();
            for (int i = 0; i < marked.Length; i++)
            {
                if (marked[i]) continue;
                problem = "Mark " + ObjectNames.NicifyVariableName(((CordLandmark)i).ToString()) +
                    " on the cord to complete the path.";
                return;
            }
            var trace = manual ? CordTrace.Interpolate(landmarks) : geometry.Sections;
            path = CordTrace.ApplyMarks(trace, landmarks.Concat(guides), !manual, out bool conflict);
            problem = conflict ? "Overlapping marks. Undo or move the guide to a different place along the cord."
                : CordTrace.Check(path, geometry);
        }
    }
}
