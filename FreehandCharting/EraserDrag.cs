using System.Collections.Generic;
using UnityEngine;

namespace FreehandCharting
{
    internal static class EraserDrag
    {
        internal static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        // Clip the zero-width tip path to each edge of the ink triangle.
        internal static bool HitsTriangle(Vector2 from, Vector2 to, Vector2 a, Vector2 b, Vector2 c)
        {
            if (Mathf.Max(from.x, to.x) < Mathf.Min(a.x, Mathf.Min(b.x, c.x)) ||
               Mathf.Min(from.x, to.x) > Mathf.Max(a.x, Mathf.Max(b.x, c.x)) ||
               Mathf.Max(from.y, to.y) < Mathf.Min(a.y, Mathf.Min(b.y, c.y)) ||
               Mathf.Min(from.y, to.y) > Mathf.Max(a.y, Mathf.Max(b.y, c.y))) return false;
            float area = Cross(b - a, c - a);
            if (area == 0f) return false;
            float sign = area > 0f ? 1f : -1f;
            float enter = 0f, exit = 1f;
            return Clip(from, to, a, b, sign, ref enter, ref exit) &&
                   Clip(from, to, b, c, sign, ref enter, ref exit) &&
                   Clip(from, to, c, a, sign, ref enter, ref exit);
        }

        private static bool Clip(Vector2 from, Vector2 to, Vector2 a, Vector2 b, float sign, ref float enter, ref float exit)
        {
            float first = sign * Cross(b - a, from - a), last = sign * Cross(b - a, to - a);
            if (first < 0f && last < 0f) return false;
            if (first < 0f) enter = Mathf.Max(enter, first / (first - last));
            if (last < 0f) exit = Mathf.Min(exit, first / (first - last));
            return enter <= exit;
        }

        private static Mesh capMesh;
        private static readonly List<Vector3> capVertices = new List<Vector3>();
        private static readonly List<int> capIndices = new List<int>();

        internal static void Release()
        {
            if (capMesh) Object.Destroy(capMesh);
        }

        private static bool NearCap(Vector2 a, Vector2 b, Vector2 center, float radius)
        {
            return Mathf.Min(a.x, b.x) <= center.x + radius && Mathf.Max(a.x, b.x) >= center.x - radius &&
                Mathf.Min(a.y, b.y) <= center.y + radius && Mathf.Max(a.y, b.y) >= center.y - radius;
        }

        private static bool HitsLine(ChartLine line, LineRenderer nib, Vector2 from, Vector2 to)
        {
            Vector2 start = new Vector2(line.startX, line.startY), end = new Vector2(line.endX, line.endY);
            Vector2 delta = end - start;
            float length = delta.magnitude;
            if (length == 0f || line.color <= 0) return false;
            var normal = new Vector2(-delta.y, delta.x) / length;
            var a = normal * (nib.startWidth * .5f);
            var b = normal * (nib.endWidth * .5f);
            if (HitsTriangle(from, to, start + a, start - a, end + b) || HitsTriangle(from, to, start - a, end - b, end + b)) return true;
            if (nib.numCapVertices == 0 || (!NearCap(from, to, start, nib.startWidth * .5f) && !NearCap(from, to, end, nib.endWidth * .5f))) return false;
            var rig = MapChartTextureRenderer.instance;
            if (!capMesh) capMesh = new Mesh { name = "Chart ruler hit geometry", hideFlags = HideFlags.DontSave };
            nib.BakeMesh(capMesh, rig.renderCam, false);
            capMesh.GetVertices(capVertices);
            capMesh.GetTriangles(capIndices, 0);
            for (int i = 0; i < capIndices.Count; i += 3)
                if (HitsTriangle(from, to, capVertices[capIndices[i]], capVertices[capIndices[i + 1]], capVertices[capIndices[i + 2]])) return true;
            return false;
        }

        internal static bool Sweep(Vector2 from, Vector2 to, List<ChartLine> vanilla, List<ChartMark> marks)
        {
            bool changed = false;
            if (vanilla != null && vanilla.Count > 0)
            {
                var pool = MapChartTextureRenderer.instance;
                for (int i = vanilla.Count - 1; i >= 0; i--)
                {
                    var nib = ChartRenderer.RulerAt(pool, i, vanilla[i]);
                    if (!nib || !HitsLine(vanilla[i], nib, from, to)) continue;
                    vanilla.RemoveAt(i);
                    changed = true;
                }
            }
            for (int i = marks.Count - 1; i >= 0; i--)
            {
                ChartMark mark = marks[i];
                ChartStroke ribbon;
                bool hit = mark.IsLabel ? ChartText.Touches(mark, from, to) :
                    ChartRenderer.Ribbons.TryGetValue(mark, out ribbon) && ribbon.Touches(from, to);
                if (hit) { marks.RemoveAt(i); changed = true; }
            }
            return changed;
        }
    }
}
