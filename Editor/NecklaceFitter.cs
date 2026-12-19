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
        [SerializeField] Vector3[] surface = {};
        [SerializeField] Vector3[] sections = {};
        [SerializeField] Vector3[] path = {};
        [SerializeField] Vector3[] landmarks = new Vector3[4];
        [SerializeField] bool[] marked = new bool[4];
        [SerializeField] List<Vector3> guides = new();
        [SerializeField] bool confirmed;
        [SerializeField] bool manual;
        [SerializeField] bool closedTube;
        [SerializeField] string problem;

        public GameObject Necklace => necklace;
        public Renderer CordRenderer => cord;
        public IReadOnlyList<Vector3> CordPath =>
            cord ? path.Select(cord.transform.TransformPoint).ToArray() : System.Array.Empty<Vector3>();
        internal IEnumerable<Vector3> MarkCandidates =>
            (sections.Length == 0 ? surface : sections).Select(cord.transform.TransformPoint);
        internal IEnumerable<Vector3> GuidePoints => guides.Select(cord.transform.TransformPoint);
        public string PathProblem => !cord ? "Select a necklace with one continuous tube." :
            !closedTube ? "Select one unbranched closed cord. Separate welded pieces in a mesh editor." :
            string.IsNullOrEmpty(problem) ? null : problem;
        public bool PathConfirmed => confirmed && PathProblem == null;

        public void SelectNecklace(GameObject root)
        {
            Undo.ClearUndo(this);
            necklace = root;
            cord = null;
            sections = System.Array.Empty<Vector3>();
            ResetMarks();
            if (!root) return;
            foreach (var candidate in root.GetComponentsInChildren<Renderer>(true)
                         .OrderByDescending(r => r.bounds.size.sqrMagnitude))
            {
                var mesh = candidate is SkinnedMeshRenderer skinned ? skinned.sharedMesh :
                    candidate.GetComponent<MeshFilter>()?.sharedMesh;
                if (!mesh) continue;
                cord = candidate;
                sections = CordTrace.Propose(mesh, out surface, out closedTube);
                if (closedTube) break;
            }
            if (sections.Length == 0) return;
            manual = false;
            for (int i = 0; i < 4; i++)
            {
                landmarks[i] = sections[i * sections.Length / 4];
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
            marked = new bool[4];
            UpdatePath();
        }

        public Vector3? Landmark(CordLandmark point) => cord && marked[(int)point] ?
            cord.transform.TransformPoint(landmarks[(int)point]) : (Vector3?)null;

        public void Mark(CordLandmark point, Vector3 worldPoint)
        {
            if (!cord) return;
            BeginEdit("Mark " + ObjectNames.NicifyVariableName(point.ToString()));
            int i = (int)point;
            marked[i] = true;
            landmarks[i] = cord.transform.InverseTransformPoint(worldPoint);
            UpdatePath();
        }

        public void AddGuide(Vector3 worldPoint)
        {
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
            path = manual ? CordTrace.Interpolate(landmarks) : (Vector3[])sections.Clone();
            if (!manual)
                for (int i = 0; i < 4; i++) path[i * sections.Length / 4] = landmarks[i];

            path = CordTrace.ApplyGuides(path, guides);
            problem = CordTrace.Check(path, sections, surface);
        }
    }
}
