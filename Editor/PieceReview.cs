using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        [SerializeField] List<NecklacePiece> pieces = new();
        [SerializeField] int selectedPiece = -1;
        [SerializeField] List<int> otherSelected = new();
        [SerializeField] int tracedPiece = -1;

        public IReadOnlyList<NecklacePiece> Pieces
        {
            get { RefreshCord(); return pieces; }
        }
        public int SelectedPiece => selectedPiece;

        public bool IsSelected(int index) => index == selectedPiece || otherSelected.Contains(index);

        public IEnumerable<NecklacePiece> SelectedPieces => Pieces.Where((_, i) => IsSelected(i));

        public void SelectPiece(int index)
        {
            if (index < 0 || index >= Pieces.Count) throw new ArgumentOutOfRangeException(nameof(index));
            selectedPiece = index;
            otherSelected.Clear();
        }

        public bool SelectPiece(Ray ray)
        {
            int nearest = PickPiece(ray);
            if (nearest < 0) return false;
            SelectPiece(nearest);
            return true;
        }

        /// <summary>Add a piece to the selection, or take it out again. One piece always stays selected.</summary>
        public void TogglePiece(int index)
        {
            if (index < 0 || index >= Pieces.Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (otherSelected.Remove(index)) return;
            if (index != selectedPiece)
            {
                otherSelected.Add(selectedPiece);
                selectedPiece = index;
            }
            else if (otherSelected.Count > 0)
            {
                selectedPiece = otherSelected[^1];
                otherSelected.RemoveAt(otherSelected.Count - 1);
            }
        }

        /// <summary>Select everything from the last chosen piece to this one.</summary>
        public void SelectPiecesTo(int index)
        {
            if (index < 0 || index >= Pieces.Count) throw new ArgumentOutOfRangeException(nameof(index));
            int from = selectedPiece;
            otherSelected = Enumerable.Range(Mathf.Min(from, index), Mathf.Abs(from - index) + 1).Where(i => i != from).ToList();
        }

        internal int PickPiece(Ray ray)
        {
            RefreshCord();
            float best = float.PositiveInfinity;
            int nearest = -1;
            for (int i = 0; i < pieces.Count; i++)
            {
                float distance = pieces[i].Distance(ray);
                if (distance >= best) continue;
                best = distance;
                nearest = i;
            }
            return nearest;
        }

        public void AssignRole(PieceRole role)
        {
            RefreshCord();
            var changed = SelectedPieces.Where(piece => piece.Role != role).ToArray();
            if (changed.Length == 0) return;
            BeginEdit("Assign " + role);
            foreach (var piece in changed) piece.Role = role;
            int single = pieces.FindIndex(p => p.Role == PieceRole.Cord);
            if (single >= 0 && single != tracedPiece && single == pieces.FindLastIndex(p => p.Role == PieceRole.Cord))
                TracePiece(single);
            ValidateRoles();
        }

        void TracePiece(int index)
        {
            tracedPiece = index;
            var tube = pieces[index];
            cord = tube.Renderer;
            geometry = CordTrace.Analyze(SourceMesh(cord), tube);
            ResetMarks();
            SuggestMarks();
        }

        [SerializeField] Transform validatedPivot;
        // Check again when the scripts reload, in case the rules changed.
        [NonSerialized] bool rolesChecked;

        void ValidateRoles()
        {
            bonesByPart.Clear();
            rolesChecked = true;
            validatedPivot = FindSwingPivot();
            foreach (var group in pieces.GroupBy(p => p.Role))
            {
                string issue = group.Key switch
                {
                    PieceRole.Unknown => "Unknown piece. Choose its role or Ignore unrelated details.",
                    PieceRole.Cord when group.Count() > 1 =>
                        "Choose a single Cord. Change the barrel to Clasp or Ignore extra strands.",
                    PieceRole.Clasp when group.Count() > 1 =>
                        "Keep at most one Clasp. Change or Ignore the other piece.",
                    PieceRole.Pendant when group.Select(p => p.Renderer).Distinct().Count() > 1 =>
                        $"Keep at most one {group.Key}. Change or Ignore the other piece.",
                    _ => null
                };
                foreach (var piece in group) piece.Problem = issue;
            }
            if (!geometry.Tube && pieces[tracedPiece].Role == PieceRole.Cord)
                pieces[tracedPiece].Problem = "Select one unbranched cord. Separate a welded clasp or branch in a mesh editor.";
            var strands = pieces.Where(p => (p.Role == PieceRole.Clasp || p.Role == PieceRole.Pendant) && p.Problem == null &&
                p.IsSlender && CordTrace.Analyze(SourceMesh(p.Renderer), p).Tube).ToArray();
            // A thin ring on a larger solid part is trim, such as the rim around a gem.
            foreach (var strand in strands)
                if (!pieces.Any(p => p.Role == strand.Role && p.Renderer == strand.Renderer && p.Size > strand.Size &&
                        !strands.Contains(p) && p.Bounds.Intersects(strand.Bounds)))
                    strand.Problem = $"This strand cannot be the {strand.Role}. Ignore the extra strand.";
            // A separately driven assembly can only move as a whole.
            // Islands sharing the cord mesh are baked by vertex instead.
            foreach (var group in pieces.Where(p => p.Renderer != cord &&
                         (p.Role == PieceRole.Pendant || p.Role == PieceRole.Clasp)).GroupBy(p => p.Role))
            {
                var rigid = group.First();
                var pivot = rigid.Role == PieceRole.Pendant ? validatedPivot : null;
                var node = pivot ? pivot : rigid.Renderer.transform;
                foreach (var other in pieces.Where(p => p.Role != rigid.Role && p.Renderer.transform.IsChildOf(node)))
                {
                    string conflict = $"{other.Role} would move with {rigid.Role}. Separate their meshes and transforms or correct the roles.";
                    other.Problem ??= conflict;
                    rigid.Problem ??= conflict;
                }
            }
            if (!pieces.Any(p => p.Role == PieceRole.Cord))
                pieces[tracedPiece].Problem = "Assign Cord to one unbranched tube.";
        }

        public bool OpenCord => geometry.OpenTube;

        string RoleProblem()
        {
            var issue = pieces.Select(p => p.Problem).FirstOrDefault(message => message != null);
            if (issue != null || !geometry.OpenTube) return issue;
            foreach (var piece in pieces.Where(p => p.Role == PieceRole.Clasp || p.Role == PieceRole.Pendant))
            {
                if (ConnectsCordEnds(piece)) return null;
            }
            return "Both cord ends must meet at one Clasp or Pendant. Assign or reposition the connecting piece.";
        }

        [SerializeField] Hash128 sourceSignature, poseSignature;

        void ReadSignatures(out Hash128 source, out Hash128 pose)
        {
            source = pose = default;
            if (!necklace) return;
            foreach (var renderer in RenderersOf(necklace))
            {
                var mesh = SourceMesh(renderer);
                if (!mesh) continue;
                source.Append(renderer.GetInstanceID());
                source.Append(mesh.GetInstanceID());
                var shape = CordTrace.Signature(mesh);
                source.Append(ref shape);
                // A renderer-less group may move beneath a swing pivot
                // without changing renderer order or any immediate parent.
                for (var node = renderer.transform; node && node != necklace.transform; node = node.parent)
                    pose.Append(node.GetInstanceID());
                pose.Append(0);
                if (renderer is not SkinnedMeshRenderer skinned) continue;
                pose.Append(CordSkin.InfluenceLimit(skinned));
                for (int i = 0; i < mesh.blendShapeCount; ++i)
                    pose.Append(skinned.GetBlendShapeWeight(i));
                foreach (var bone in skinned.bones)
                {
                    if (!bone) continue;
                    var matrix = renderer.transform.worldToLocalMatrix * bone.localToWorldMatrix;
                    pose.Append(ref matrix);
                }
            }
        }

        void RefreshCord()
        {
            ReadSignatures(out var source, out var pose);
            if (source != sourceSignature)
            {
                DiscoverPieces();
                return;
            }
            if (pose == poseSignature)
            {
                // A PhysBone can change its driven subtree without any
                // transform, mesh or skinning input changing.
                if (tracedPiece >= 0 && (!rolesChecked || validatedPivot != FindSwingPivot())) ValidateRoles();
                return;
            }
            poseSignature = pose;
            foreach (var group in pieces.GroupBy(p => p.Renderer))
            {
                if (group.Key is not SkinnedMeshRenderer skinned) continue;
                var positions = NecklacePiece.CapturePose(skinned, SourceMesh(skinned));
                foreach (var piece in group)
                {
                    piece.ApplyPose(positions);
                    samples.Remove(piece);
                }
            }
            if (tracedPiece < 0) return;
            var previous = geometry;
            geometry = CordTrace.Analyze(SourceMesh(cord), pieces[tracedPiece]);
            if (previous.Surface.Length > 0 && (manual || geometry.Sections.Length == previous.Sections.Length))
            {
                for (int i = 0; i < landmarks.Length; i++)
                    if (marked[i]) landmarks[i] = new CordTrace.MarkAnchor(landmarks[i], previous).Follow(landmarks[i], geometry);
                for (int i = 0; i < guides.Count; i++)
                    guides[i] = new CordTrace.MarkAnchor(guides[i], previous).Follow(guides[i], geometry);
                UpdatePath();
            }
            else if (!manual && geometry.Sections.Length > 0) SuggestMarks();
            else ResetMarks();
            ValidateRoles();
            // A new pose is not a new choice. Keep confirmation only if
            // the updated path and roles still pass the usual checks.
            if (confirmed) ConfirmPath();
        }

        void DiscoverPieces()
        {
            FindSavedSources();
            refitBaseline = null;
            missingRoles.Clear();
            ReadSignatures(out sourceSignature, out poseSignature);
            frontDropMm = horizontalShiftMm = drapeWidthMm = 0;
            rightShoulderLiftMm = leftShoulderLiftMm = 0;
            rightShoulderSpan = leftShoulderSpan = LiftSpan.Local;
            ResetFur();
            pieces.Clear();
            bonesByPart.Clear();
            tracedPiece = selectedPiece = -1;
            otherSelected.Clear();
            cord = null;
            geometry = new CordGeometry();
            ResetMarks();
            if (!necklace) return;
            pieces = RenderersOf(necklace)
                .Where(r => SourceMesh(r))
                .SelectMany(r => NecklacePiece.Capture(r, SourceMesh(r)))
                .OrderByDescending(p => p.Size)
                .ToList();
            if (pieces.Count == 0) return;
            int first = pieces.FindIndex(p => p.Role == PieceRole.Unknown);
            TracePiece(first < 0 ? 0 : first);
            for (int i = tracedPiece + 1; i < pieces.Count && !geometry.Tube; i++)
            {
                var other = pieces[i];
                if (other.Role == PieceRole.Unknown && CordTrace.Analyze(SourceMesh(other.Renderer), other).Tube)
                    TracePiece(i);
            }
            selectedPiece = tracedPiece;
            var tube = pieces[tracedPiece];
            if (first >= 0) tube.Role = PieceRole.Cord;
            // Small parts on the cord are the pendant at the front and the clasp behind the neck.
            var stand = StandingInItsFile();
            float middle = stand.MultiplyPoint3x4(tube.Bounds.center).z;
            foreach (var piece in pieces.Where(p => p.Role == PieceRole.Unknown))
            {
                if (piece.Renderer == cord && piece.Bounds.size.magnitude < tube.Bounds.size.magnitude / 4 &&
                    geometry.Sections.Any(piece.Bounds.Contains))
                    piece.Role = stand.MultiplyPoint3x4(piece.Bounds.center).z > middle ? PieceRole.Pendant : PieceRole.Clasp;
            }
            if (!geometry.OpenTube && pieces.Any(p => p.Renderer == cord && p.Role == PieceRole.Pendant)) SuggestMarks();
            ValidateRoles();
        }
    }
}
