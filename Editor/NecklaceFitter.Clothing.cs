using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Jabulba.AvatarAccessoryFitter
{
    public sealed partial class NecklaceFitter
    {
        // Clothing the user lets the necklace go through.
        [SerializeField] List<GameObject> leftAlone = new();

        /// <summary>Clothing that the necklace goes through and does not lie over, with a point where it does. Fur and hair do not count.</summary>
        public IReadOnlyList<(GameObject Source, Vector3 Point)> ClothingInTheWay(CordFitPreview fit) =>
            Avatar is GameObject root && root ? ClothingInTheWay(fit, MeshesNearNeck(root)) : Array.Empty<(GameObject, Vector3)>();

        internal IReadOnlyList<(GameObject Source, Vector3 Point)> ClothingInTheWay(CordFitPreview fit, IEnumerable<AvatarMesh> near)
        {
            var found = new List<(GameObject, Vector3)>();
            ClearanceSurface.Crossings necklaceShape = null;
            foreach (var mesh in near)
            {
                if (!mesh.Source || mesh.IsFur || RestsOn(mesh.Source) || leftAlone.Contains(mesh.Source)) continue;
                necklaceShape ??= new ClearanceSurface.Crossings(fit);
                var renderer = mesh.Source.GetComponent<Renderer>();
                if (!renderer || !necklaceShape.Bounds.Intersects(renderer.bounds)) continue;
                if (necklaceShape.With(WorldVertices(renderer), SharedMesh(renderer).triangles) is Vector3 point) found.Add((mesh.Source, point));
            }
            return found;
        }

        /// <summary>Let the necklace go through this clothing.</summary>
        public void LeaveClothing(GameObject source)
        {
            if (!source || leftAlone.Contains(source)) return;
            Record("Leave clothing");
            leftAlone.Add(source);
        }

        internal static Vector3[] WorldVertices(Renderer renderer)
        {
            var world = renderer.transform.localToWorldMatrix;
            return Array.ConvertAll(PosedVertices(renderer), vertex => world.MultiplyPoint3x4(vertex));
        }
    }

    internal sealed partial class ClearanceSurface
    {
        /// <summary>Finds where another mesh cuts through a fitted necklace.</summary>
        internal sealed class Crossings
        {
            const int Cells = 64;
            readonly List<(Triangle Shape, Vector3 Low, Vector3 High, float Front)> faces = new();
            readonly Dictionary<Vector3Int, List<int>> grid = new();
            readonly Vector3 forward;
            readonly float cell;
            internal Bounds Bounds { get; }

            internal Crossings(CordFitPreview fit)
            {
                forward = fit.Forward;
                var bounds = new Bounds(fit.Vertices[0], Vector3.zero);
                foreach (var vertex in fit.Vertices.Concat(fit.Pendant?.Vertices ?? Array.Empty<Vector3>()).Concat(fit.Clasp?.Vertices ?? Array.Empty<Vector3>()))
                    bounds.Encapsulate(vertex);
                Bounds = bounds;
                cell = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z) / Cells;
                Add(fit.Vertices, fit.Triangles);
                foreach (var part in new[] { fit.Pendant, fit.Clasp })
                    if (part != null) Add(part.Vertices, part.Triangles);
            }

            void Add(IReadOnlyList<Vector3> vertices, IReadOnlyList<int> triangles)
            {
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    var (low, high) = Range(a, b, c);
                    foreach (var key in Between(low, high))
                    {
                        if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                        list.Add(faces.Count);
                    }
                    faces.Add((new Triangle(a, b, c), Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)), Front(a, b, c)));
                }
            }

            /// <summary>The place where the mesh cuts the necklace that is easiest to see, or null when it does not.</summary>
            internal Vector3? With(Vector3[] vertices, int[] triangles)
            {
                Vector3? best = null;
                float front = float.NegativeInfinity;
                var tried = new HashSet<int>();
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = vertices[triangles[i]], b = vertices[triangles[i + 1]], c = vertices[triangles[i + 2]];
                    Vector3 least = Vector3.Min(a, Vector3.Min(b, c)), most = Vector3.Max(a, Vector3.Max(b, c));
                    if (!Meet(least, most, Bounds.min, Bounds.max)) continue;
                    // Only a crossing further to the front than the last one is of interest.
                    if (Front(a, b, c) <= front) continue;
                    var (low, high) = Range(a, b, c);
                    tried.Clear();
                    var face = new Triangle(a, b, c);
                    foreach (var key in Between(Vector3Int.Max(low, Vector3Int.zero), Vector3Int.Min(high, Vector3Int.one * Cells)))
                    {
                        if (!grid.TryGetValue(key, out var list)) continue;
                        foreach (int index in list)
                        {
                            var part = faces[index];
                            // Measuring two triangles is slow. Most that share a cell do not touch.
                            if (part.Front <= front || !Meet(least, most, part.Low, part.High) || !tried.Add(index)) continue;
                            var gap = new Gap { Squared = double.PositiveInfinity };
                            gap.Check(part.Shape, face);
                            if (gap.Squared != 0 || Vector3.Dot(gap.Surface.World, forward) <= front) continue;
                            best = gap.Surface.World;
                            front = Vector3.Dot(gap.Surface.World, forward);
                        }
                    }
                }
                return best;
            }

            float Front(Vector3 a, Vector3 b, Vector3 c) => Mathf.Max(Vector3.Dot(a, forward), Mathf.Max(Vector3.Dot(b, forward), Vector3.Dot(c, forward)));

            static bool Meet(Vector3 low, Vector3 high, Vector3 otherLow, Vector3 otherHigh) =>
                low.x <= otherHigh.x && low.y <= otherHigh.y && low.z <= otherHigh.z &&
                high.x >= otherLow.x && high.y >= otherLow.y && high.z >= otherLow.z;

            (Vector3Int low, Vector3Int high) Range(Vector3 a, Vector3 b, Vector3 c) =>
                (Vector3Int.FloorToInt((Vector3.Min(a, Vector3.Min(b, c)) - Bounds.min) / cell),
                    Vector3Int.FloorToInt((Vector3.Max(a, Vector3.Max(b, c)) - Bounds.min) / cell));

            static IEnumerable<Vector3Int> Between(Vector3Int low, Vector3Int high)
            {
                for (int x = low.x; x <= high.x; x++)
                    for (int y = low.y; y <= high.y; y++)
                        for (int z = low.z; z <= high.z; z++) yield return new Vector3Int(x, y, z);
            }
        }
    }
}
