using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace LmdTogether.Ghosts;

internal static class Shapes
{
    private const string FallbackShader = "UI/Default";

    private static readonly int[][] BoxFaces =
    {
        new[] { 0, 3, 2, 1 }, new[] { 5, 6, 7, 4 }, new[] { 4, 7, 3, 0 },
        new[] { 1, 2, 6, 5 }, new[] { 3, 7, 6, 2 }, new[] { 4, 0, 1, 5 },
    };

    public static GameObject CreateTemplate(string name)
    {
        var template = new GameObject(name);
        template.SetActive(false);
        Object.DontDestroyOnLoad(template);
        return template;
    }

    public static Transform AddPart(
        Transform parent,
        string name,
        Mesh mesh,
        Vector3 at,
        Material material,
        bool castsShadow = true)
    {
        var part = new GameObject(name);
        part.transform.SetParent(parent, false);
        part.transform.localPosition = at;
        part.AddComponent<MeshFilter>().sharedMesh = mesh;

        MeshRenderer renderer = part.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = castsShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return part.transform;
    }

    public static Material Solid(Color color)
    {
        var shader = Shader.Find("Standard");
        var material = new Material(shader != null ? shader : Shader.Find(FallbackShader))
        {
            color = color,
            mainTexture = null,
        };
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);

        return material;
    }

    public static Material Glow(Color color) => new(Shader.Find(FallbackShader)) { color = color };

    public static Material Transparent(Color color)
    {
        var shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        var material = new Material(shader != null ? shader : Shader.Find(FallbackShader)) { color = color };
        material.SetColor("_TintColor", color);
        return material;
    }

    public static Mesh Box(Vector3 size)
    {
        Vector3 half = size * 0.5f;
        Vector3[] corners =
        {
            new(-half.x, -half.y, -half.z), new(half.x, -half.y, -half.z),
            new(half.x, half.y, -half.z), new(-half.x, half.y, -half.z),
            new(-half.x, -half.y, half.z), new(half.x, -half.y, half.z),
            new(half.x, half.y, half.z), new(-half.x, half.y, half.z),
        };
        var vertices = new List<Vector3>();
        var triangles = new List<int>();

        foreach (int[] face in BoxFaces)
        {
            int start = vertices.Count;
            vertices.AddRange(face.Select(corner => corners[corner]));
            triangles.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
        }

        return Finish(vertices, triangles);
    }

    public static Mesh Cylinder(float radius, float height, int sides)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        Vector3 top = Vector3.up * (height * 0.5f);

        for (var side = 0; side < sides; side++)
        {
            Vector3 from = Ring(side, sides, radius);
            Vector3 to = Ring(side + 1, sides, radius);

            AddFace(vertices, triangles, to - top, to + top, from + top, from - top);
            AddFace(vertices, triangles, top, from + top, to + top);
            AddFace(vertices, triangles, -top, to - top, from - top);
        }

        return Finish(vertices, triangles);
    }

    public static Mesh Strip(Vector3[] path, float[] widths, float thickness)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        int last = path.Length - 1;
        Vector3 down = Vector3.down * thickness;

        for (var index = 0; index < last; index++)
        {
            (Vector3 leftTop, Vector3 rightTop) = Edges(path[index], widths[index]);
            (Vector3 nextLeftTop, Vector3 nextRightTop) = Edges(path[index + 1], widths[index + 1]);

            AddFace(vertices, triangles, leftTop, nextLeftTop, nextRightTop, rightTop);
            AddFace(vertices, triangles, rightTop + down, nextRightTop + down, nextLeftTop + down, leftTop + down);
            AddFace(vertices, triangles, rightTop + down, rightTop, nextRightTop, nextRightTop + down);
            AddFace(vertices, triangles, nextLeftTop + down, nextLeftTop, leftTop, leftTop + down);
        }

        (Vector3 rootLeft, Vector3 rootRight) = Edges(path[0], widths[0]);
        (Vector3 tipLeft, Vector3 tipRight) = Edges(path[last], widths[last]);

        AddFace(vertices, triangles, rootLeft + down, rootLeft, rootRight, rootRight + down);
        AddFace(vertices, triangles, tipRight + down, tipRight, tipLeft, tipLeft + down);
        return Finish(vertices, triangles);
    }

    private static (Vector3 Left, Vector3 Right) Edges(Vector3 center, float width)
    {
        Vector3 half = Vector3.right * (width * 0.5f);
        return (center - half, center + half);
    }

    private static void AddFace(List<Vector3> vertices, List<int> triangles, params Vector3[] corners)
    {
        int start = vertices.Count;
        vertices.AddRange(corners);

        for (var index = 1; index < corners.Length - 1; index++)
        {
            triangles.AddRange(new[] { start, start + index, start + index + 1 });
        }
    }

    private static Vector3 Ring(int side, int sides, float radius)
    {
        float angle = side * Mathf.PI * 2f / sides;
        return new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius);
    }

    private static Mesh Finish(List<Vector3> vertices, List<int> triangles)
    {
        var mesh = new Mesh { vertices = vertices.ToArray(), triangles = triangles.ToArray() };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
