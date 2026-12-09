using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FreehandCharting
{
    // One mesh per pen stroke. Segment widths depend only on distance from pen-down.
    internal sealed class ChartStroke : MonoBehaviour
    {
        private Mesh mesh;
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<int> triangles = new List<int>();
        private float startDiameter, endDiameter, taperLength, distance;
        private int consumed, previousEnd = -1;
        private bool flip;
        private int bodyVertices, bodyIndices;
        private Vector2 firstNormal, firstPoint, lastNormal, lastPoint;
        internal float TipDiameter => 2f * HalfWidth(distance);

        internal void Initialize(LineRenderer native, Material material, PenProfile pen, Camera camera)
        {
            startDiameter = pen.Start;
            endDiameter = pen.End;
            taperLength = pen.taperDistance;
            flip = Vector3.Dot(transform.forward, camera.transform.forward) < 0f;
            mesh = new Mesh { name = "Freehand Charting stroke", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = native.sortingOrder + 1;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private void Triangle(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(flip ? c : b);
            triangles.Add(flip ? b : c);
        }

        private float HalfWidth(float at) => 0.5f * Mathf.Lerp(startDiameter, endDiameter, at / taperLength);

        private void Segment(Vector2 a, Vector2 b, Vector2 normal, float endDistance)
        {
            if (previousEnd < 0) { firstPoint = a; firstNormal = normal; }
            lastPoint = b;
            lastNormal = normal;
            int i = vertices.Count;
            Vector2 startOffset = normal * HalfWidth(distance), endOffset = normal * HalfWidth(endDistance);
            vertices.Add(a + startOffset);
            vertices.Add(a - startOffset);
            vertices.Add(b + endOffset);
            vertices.Add(b - endOffset);
            Triangle(i, i + 2, i + 1);
            Triangle(i + 2, i + 3, i + 1);
            if (previousEnd >= 0)
            {
                // Bevel just the outside of the bend, leaving earlier segment edges fixed.
                Vector2 oldOffset = (Vector2)vertices[previousEnd] - a;
                float turn = oldOffset.x * startOffset.y - oldOffset.y * startOffset.x;
                if (turn != 0f)
                {
                    int center = vertices.Count;
                    vertices.Add(a);
                    if (turn > 0f) Triangle(previousEnd + 1, center, i + 1);
                    else Triangle(previousEnd, i, center);
                }
            }
            previousEnd = i + 2;
            distance = endDistance;
        }

        private void RoundCap(Vector2 center, Vector2 normal, float radius)
        {
            int fan = vertices.Count;
            vertices.Add(center);
            for (int i = 0; i <= 8; i++)
            {
                float angle = Mathf.PI * i / 8f;
                Vector2 edge = Mathf.Cos(angle) * normal + Mathf.Sin(angle) * new Vector2(-normal.y, normal.x);
                vertices.Add(center + edge * radius);
                if (i > 0) Triangle(fan, fan + i + 1, fan + i);
            }
        }

        internal void Extend(IList<Vector2> path)
        {
            vertices.RemoveRange(bodyVertices, vertices.Count - bodyVertices);
            triangles.RemoveRange(bodyIndices, triangles.Count - bodyIndices);
            for (int i = Mathf.Max(1, consumed); i < path.Count; i++)
            {
                var a = path[i - 1];
                var b = path[i];
                var delta = b - a;
                float length = delta.magnitude;
                if (length <= 0f) continue;
                var normal = new Vector2(-delta.y, delta.x) / length;
                float endDistance = distance + length;
                if (distance < taperLength && endDistance > taperLength)
                {
                    var split = a + delta * ((taperLength - distance) / length);
                    Segment(a, split, normal, taperLength);
                    a = split;
                }
                Segment(a, b, normal, endDistance);
            }
            consumed = path.Count;
            bodyVertices = vertices.Count;
            bodyIndices = triangles.Count;
            if (previousEnd >= 0)
            {
                RoundCap(firstPoint, firstNormal, startDiameter * .5f);
                RoundCap(lastPoint, -lastNormal, HalfWidth(distance));
            }
            if (vertices.Count > 65535 && mesh.indexFormat != IndexFormat.UInt32) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
        }

        internal bool Touches(Vector2 from, Vector2 to)
        {
            for (int i = 0; i < triangles.Count; i += 3)
                if (EraserDrag.HitsTriangle(from, to, vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]]))
                    return true;
            return false;
        }

        private void OnDestroy()
        {
            if (mesh) Destroy(mesh);
        }
    }
}
