using System;
using System.Collections.Generic;
using System.Numerics;
using AssetsManager.Utils.Viewport;

namespace AssetsManager.Services.Viewer.Semantics
{
    internal static class SknMeshDiffAnalyzer
    {
        private const double PositionScale = 100000.0;

        internal static MeshGeometry3D ExtractDifferenceMesh(MeshGeometry3D sourceMesh, MeshGeometry3D targetMesh) =>
            ExtractTriangles(sourceMesh, targetMesh, common: false);

        internal static MeshGeometry3D ExtractCommonMesh(MeshGeometry3D sourceMesh, MeshGeometry3D targetMesh) =>
            ExtractTriangles(sourceMesh, targetMesh, common: true);

        internal static MeshGeometry3D ExtractAffectedMesh(MeshGeometry3D mesh, IReadOnlySet<Vector3> positions)
        {
            if (mesh == null || positions == null || positions.Count == 0) return null;
            var result = new MeshGeometry3D();
            var map = new Dictionary<int, int>();
            for (int i = 0; i + 2 < mesh.TriangleIndices.Count; i += 3)
            {
                bool affected = false;
                for (int corner = 0; corner < 3; corner++)
                {
                    Point3D point = mesh.Positions[mesh.TriangleIndices[i + corner]];
                    affected |= positions.Contains(new Vector3((float)point.X, (float)point.Y, (float)point.Z));
                }
                if (!affected) continue;

                for (int corner = 0; corner < 3; corner++)
                    result.TriangleIndices.Add(GetOrCreateVertex(mesh.TriangleIndices[i + corner], mesh, result, map));
            }
            return result.TriangleIndices.Count == 0 ? null : result;
        }

        private static MeshGeometry3D ExtractTriangles(MeshGeometry3D sourceMesh, MeshGeometry3D targetMesh, bool common)
        {
            if (sourceMesh == null || targetMesh == null) return null;

            Dictionary<TriangleKey, int> sourceTriangles = BuildTriangleCounts(sourceMesh);
            var diffMesh = new MeshGeometry3D();
            var diffMap = new Dictionary<int, int>();

            for (int i = 0; i + 2 < targetMesh.TriangleIndices.Count; i += 3)
            {
                int i1 = targetMesh.TriangleIndices[i];
                int i2 = targetMesh.TriangleIndices[i + 1];
                int i3 = targetMesh.TriangleIndices[i + 2];
                TriangleKey key = TriangleKey.Create(
                    targetMesh.Positions[i1],
                    targetMesh.Positions[i2],
                    targetMesh.Positions[i3]);

                bool matched = sourceTriangles.TryGetValue(key, out int remaining) && remaining > 0;
                if (matched)
                {
                    if (remaining == 1) sourceTriangles.Remove(key);
                    else sourceTriangles[key] = remaining - 1;
                }
                if (matched != common) continue;

                int n1 = GetOrCreateVertex(i1, targetMesh, diffMesh, diffMap);
                int n2 = GetOrCreateVertex(i2, targetMesh, diffMesh, diffMap);
                int n3 = GetOrCreateVertex(i3, targetMesh, diffMesh, diffMap);
                diffMesh.TriangleIndices.Add(n1);
                diffMesh.TriangleIndices.Add(n2);
                diffMesh.TriangleIndices.Add(n3);
            }

            return diffMesh.TriangleIndices.Count > 0 ? diffMesh : null;
        }

        internal static int GetTriangleCount(MeshGeometry3D mesh) =>
            mesh?.TriangleIndices?.Count / 3 ?? 0;

        internal static bool AreEquivalent(MeshGeometry3D left, MeshGeometry3D right)
        {
            if (left == null || right == null) return left == right;
            if (GetTriangleCount(left) != GetTriangleCount(right)) return false;

            Dictionary<TriangleKey, int> leftTriangles = BuildTriangleCounts(left);
            Dictionary<TriangleKey, int> rightTriangles = BuildTriangleCounts(right);
            if (leftTriangles.Count != rightTriangles.Count) return false;

            foreach ((TriangleKey key, int count) in leftTriangles)
            {
                if (!rightTriangles.TryGetValue(key, out int rightCount) || rightCount != count)
                    return false;
            }
            return true;
        }

        private static Dictionary<TriangleKey, int> BuildTriangleCounts(MeshGeometry3D mesh)
        {
            var result = new Dictionary<TriangleKey, int>();
            for (int i = 0; i + 2 < mesh.TriangleIndices.Count; i += 3)
            {
                int i1 = mesh.TriangleIndices[i];
                int i2 = mesh.TriangleIndices[i + 1];
                int i3 = mesh.TriangleIndices[i + 2];
                TriangleKey key = TriangleKey.Create(
                    mesh.Positions[i1],
                    mesh.Positions[i2],
                    mesh.Positions[i3]);
                result.TryGetValue(key, out int count);
                result[key] = count + 1;
            }
            return result;
        }

        private static int GetOrCreateVertex(
            int sourceIndex,
            MeshGeometry3D sourceMesh,
            MeshGeometry3D targetMesh,
            Dictionary<int, int> map)
        {
            if (map.TryGetValue(sourceIndex, out int mappedIndex))
                return mappedIndex;

            int index = targetMesh.Positions.Count;
            targetMesh.Positions.Add(sourceMesh.Positions[sourceIndex]);
            if (sourceMesh.Normals != null && sourceMesh.Normals.Count > sourceIndex)
                targetMesh.Normals.Add(sourceMesh.Normals[sourceIndex]);
            if (sourceMesh.TextureCoordinates != null && sourceMesh.TextureCoordinates.Count > sourceIndex)
                targetMesh.TextureCoordinates.Add(sourceMesh.TextureCoordinates[sourceIndex]);
            map[sourceIndex] = index;
            return index;
        }

        private readonly struct VertexKey : IEquatable<VertexKey>, IComparable<VertexKey>
        {
            private readonly long _x;
            private readonly long _y;
            private readonly long _z;

            private VertexKey(Point3D point)
            {
                _x = (long)Math.Round(point.X * PositionScale, MidpointRounding.AwayFromZero);
                _y = (long)Math.Round(point.Y * PositionScale, MidpointRounding.AwayFromZero);
                _z = (long)Math.Round(point.Z * PositionScale, MidpointRounding.AwayFromZero);
            }

            internal static VertexKey Create(Point3D point) => new(point);

            public int CompareTo(VertexKey other)
            {
                int result = _x.CompareTo(other._x);
                if (result != 0) return result;
                result = _y.CompareTo(other._y);
                return result != 0 ? result : _z.CompareTo(other._z);
            }

            public bool Equals(VertexKey other) =>
                _x == other._x && _y == other._y && _z == other._z;

            public override bool Equals(object obj) => obj is VertexKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(_x, _y, _z);
        }

        private readonly struct TriangleKey : IEquatable<TriangleKey>
        {
            private readonly VertexKey _a;
            private readonly VertexKey _b;
            private readonly VertexKey _c;

            private TriangleKey(VertexKey a, VertexKey b, VertexKey c)
            {
                _a = a;
                _b = b;
                _c = c;
            }

            internal static TriangleKey Create(Point3D p1, Point3D p2, Point3D p3)
            {
                VertexKey a = VertexKey.Create(p1);
                VertexKey b = VertexKey.Create(p2);
                VertexKey c = VertexKey.Create(p3);
                if (a.CompareTo(b) > 0) (a, b) = (b, a);
                if (b.CompareTo(c) > 0) (b, c) = (c, b);
                if (a.CompareTo(b) > 0) (a, b) = (b, a);
                return new TriangleKey(a, b, c);
            }

            public bool Equals(TriangleKey other) =>
                _a.Equals(other._a) && _b.Equals(other._b) && _c.Equals(other._c);

            public override bool Equals(object obj) => obj is TriangleKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(_a, _b, _c);
        }
    }
}
