using System.Numerics;
using Xertrov.Draw3D.Api;
using Xertrov.Draw3D.Geometry;

namespace Xertrov.Draw3D.Render;

internal sealed record PreparedMesh(MeshVert[] Vertices, int[] Indices, Vector3[] Positions, int[] Edges, MeshTopology Topology) {
    public const int MaxPositions = 1_048_576, MaxIndices = MaxPositions * 3;

    public static PreparedMesh Build(MeshData data) {
        int n = data.Positions.Length, count = data.Indices.IsEmpty ? n : data.Indices.Length;
        int step = data.Topology switch {
            MeshTopology.Triangles => 3, MeshTopology.Lines => 2,
            _ => throw new ArgumentException("unsupported mesh topology"),
        };
        if (n is < 1 or > MaxPositions || count > MaxIndices || count % step != 0) { throw new ArgumentException("invalid mesh vertex or index count"); }
        if (!Matches(data.Normals.Length, n) || !Matches(data.Uvs.Length, n) || !Matches(data.Colors.Length, n)) {
            throw new ArgumentException("mesh attributes must be empty or match the position count");
        }
        Vector3[] positions = data.Positions.ToArray();
        foreach (Vector3 p in positions) { if (!Finite(p)) { throw new ArgumentException("non-finite mesh position"); } }
        int[] indices = data.Indices.ToArray();
        if (indices.Length == 0) {
            indices = new int[count];
            for (int i = 0; i < count; i++) { indices[i] = i; }
        }
        foreach (int i in indices) { if ((uint)i >= n) { throw new ArgumentException("mesh index out of range"); } }
        int[] edges = step == 2 ? indices : TriangleEdges(indices);
        if (step == 2) { return new PreparedMesh([], [], positions, edges, data.Topology); }
        bool flat = data.Normals.IsEmpty;
        var vertices = new MeshVert[flat ? count : n];
        if (flat) {
            for (int i = 0; i < count; i += 3) {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                Vector3 normal = Shapes.SafeNormal(Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]), Api.Draw3D.Up);
                vertices[i] = Vertex(data, positions, a, normal);
                vertices[i + 1] = Vertex(data, positions, b, normal);
                vertices[i + 2] = Vertex(data, positions, c, normal);
                indices[i] = i; indices[i + 1] = i + 1; indices[i + 2] = i + 2;
            }
        } else {
            for (int i = 0; i < n; i++) { vertices[i] = Vertex(data, positions, i, Shapes.SafeNormal(data.Normals.Span[i], Api.Draw3D.Up)); }
        }
        return new PreparedMesh(vertices, indices, positions, edges, data.Topology);
    }

    private static bool Matches(int len, int n) => len == 0 || len == n;
    private static bool Finite(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z);

    private static MeshVert Vertex(MeshData data, Vector3[] positions, int i, Vector3 normal) {
        Vector2 uv = data.Uvs.IsEmpty ? Vector2.Zero : data.Uvs.Span[i];
        if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y)) { throw new ArgumentException("non-finite mesh UV"); }
        return new MeshVert {
            P = positions[i], N = normal, Uv = uv, Rgba = (data.Colors.IsEmpty ? Color4.White : data.Colors.Span[i]).ToRgba8(),
            Anchor = Pack.NO_ANCHOR,
        };
    }

    private static int[] TriangleEdges(int[] indices) {
        var seen = new HashSet<ulong>();
        var result = new List<int>();
        for (int i = 0; i < indices.Length; i += 3) {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            Add(a, b); Add(b, c); Add(c, a);
        }
        return result.ToArray();

        void Add(int a, int b) {
            if (a != b && seen.Add(((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b))) { result.Add(a); result.Add(b); }
        }
    }
}
