using UnityEngine;

namespace FreehandCharting
{
    // Sailwind displays the ink camera's texture on a unit Quad. Its collider
    // can sit above that quad, and the ink camera need not span one chart unit.
    internal sealed class ChartProjection
    {
        private readonly Transform paper, inkSpace;
        private readonly Camera camera;
        private readonly Vector2 tiling, offset;

        internal ChartProjection(MapChart chart, LineRenderer line)
        {
            paper = chart.chartRenderer.transform;
            var material = chart.chartRenderer.sharedMaterial;
            tiling = material.mainTextureScale;
            offset = material.mainTextureOffset;
            var rig = MapChartTextureRenderer.instance;
            camera = rig.renderCam;
            inkSpace = line.useWorldSpace ? null : line.transform;
        }

        internal static bool Project(Ray ray, Transform space, out Vector3 world)
        {
            var plane = space ? new Plane(space.forward, space.position) : new Plane(Vector3.forward, Vector3.zero);
            world = Vector3.zero;
            if (!plane.Raycast(ray, out float distance)) return false;
            world = ray.GetPoint(distance);
            return true;
        }

        // Keep the ray relative to the sheet. Some charts live tens of km from
        // the scene origin, where rounding a world-space hit moves it many pixels.
        private static bool PointOnSheet(Camera eye, Vector2 view, Transform sheet, out Vector3 local)
        {
            var inverse = eye.projectionMatrix.inverse;
            Vector3 clip = new Vector3(view.x * 2f - 1f, view.y * 2f - 1f, -1f);
            Vector3 near = inverse.MultiplyPoint(clip);
            clip.z = 0f;
            Vector3 direction = inverse.MultiplyPoint(clip) - near;
            near.z = -near.z;
            direction.z = -direction.z;
            var cameraTransform = eye.transform;
            Vector3 origin = cameraTransform.position - (sheet ? sheet.position : Vector3.zero);
            origin += cameraTransform.rotation * near;
            direction = cameraTransform.rotation * direction;
            if (sheet)
            {
                var toLocal = sheet.worldToLocalMatrix;
                origin = toLocal.MultiplyVector(origin);
                direction = toLocal.MultiplyVector(direction);
            }
            local = Vector3.zero;
            if (Mathf.Abs(direction.z) < 1e-10f) return false;
            local = origin - direction * (origin.z / direction.z);
            local.z = 0f;
            return true;
        }

        private static Vector2 ViewOf(Camera eye, Transform sheet, Vector2 local)
        {
            Vector3 relative = sheet ? (sheet.position - eye.transform.position) + sheet.TransformVector(local) :
                (Vector3)local - eye.transform.position;
            var view = Quaternion.Inverse(eye.transform.rotation) * relative;
            view.z = -view.z;
            return ((Vector2)eye.projectionMatrix.MultiplyPoint(view) + Vector2.one) * .5f;
        }

        internal bool ToInk(Camera eye, Vector2 screen, out Vector2 ink, out Vector3 contact)
        {
            ink = Vector2.zero;
            contact = Vector3.zero;
            if (!PointOnSheet(eye, eye.ScreenToViewportPoint(screen), paper, out var onPaper)) return false;
            contact = paper.TransformPoint(onPaper);
            Vector2 uv = (Vector2)onPaper + Vector2.one * .5f;
            var view = Vector2.Scale(uv, tiling) + offset;
            if (!PointOnSheet(camera, view, inkSpace, out var point)) return false;
            ink = point;
            return true;
        }

        internal Vector3 ToScreen(Camera eye, Vector2 ink)
        {
            Vector2 uv = ViewOf(camera, inkSpace, ink) - offset;
            Vector2 onPaper = new Vector2(uv.x / tiling.x - .5f, uv.y / tiling.y - .5f);
            return eye.ViewportToScreenPoint(new Vector3(0, 0, 1) + (Vector3)ViewOf(eye, paper, onPaper));
        }
    }
}
