using UnityEngine;

namespace FreehandCharting
{
    internal enum ChartTool { Native, Lettering, Eraser }

    // The pen lies beside the quill. The cloth unfolds when picked up.
    internal sealed class ToolTray : MonoBehaviour
    {
        internal const float CursorDepth = .7f;
        private GameObject pointer;
        private MeshFilter pointerMesh;
        private MeshRenderer pointerRenderer;
        private ChartKitButton letteringButton, eraserButton;
        private Transform holder;

        internal void Install(MapTableCamera table)
        {
            holder = new GameObject("Freehand Charting tools").transform;
            holder.SetParent(table.kit, false);

            letteringButton = Button(ChartAssets.Pen, ToolLayout.Pen);
            eraserButton = Button(ChartAssets.Draped, ToolLayout.Cloth);
            pointer = Model(ChartAssets.Pen, transform);
            pointerMesh = pointer.GetComponent<MeshFilter>();
            pointerRenderer = pointer.GetComponent<MeshRenderer>();
            pointer.SetActive(false);
        }

        private GameObject Model(Mesh mesh, Transform parent)
        {
            var obj = new GameObject(mesh == ChartAssets.Pen ? "Lettering pen" : "Ink cloth");
            obj.transform.SetParent(parent, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>().sharedMaterial = mesh == ChartAssets.Pen ? ChartAssets.PenFinish : ChartAssets.ClothFinish;
            return obj;
        }

        private ChartKitButton Button(Mesh mesh, ToolLayout pose)
        {
            var obj = Model(mesh, holder);
            obj.transform.localPosition = pose.Position;
            obj.transform.localScale = pose.Scale;
            obj.transform.localRotation = pose.Rotation;
            var hit = obj.AddComponent<BoxCollider>();
            hit.isTrigger = true;
            hit.center = mesh.bounds.center;
            hit.size = mesh.bounds.size + new Vector3(.004f, .006f, .002f);
            var button = obj.AddComponent<ChartKitButton>();
            button.setLineColor = -1; // select the quill's last ink
            return button;
        }

        internal ChartTool ToolFor(ChartKitButton button)
        {
            if (button && button == letteringButton) return ChartTool.Lettering;
            if (button && button == eraserButton) return ChartTool.Eraser;
            return ChartTool.Native;
        }

        internal void ShowTip(MapTableCamera table, ChartTool tool, Vector2 screen, float depth)
        {
            bool custom = tool != ChartTool.Native;
            letteringButton.gameObject.SetActive(tool != ChartTool.Lettering);
            eraserButton.gameObject.SetActive(tool != ChartTool.Eraser);
            pointer.SetActive(custom);
            if (!custom) return;
            table.kitQuill.gameObject.SetActive(true);
            table.quill.gameObject.SetActive(false);
            var eye = table.cam;
            // Work in camera space. The mesh origin is the exact contact
            // point even far from the world origin or at maximum zoom.
            var viewport = eye.ScreenToViewportPoint(screen);
            // Use the paper depth on the chart and vanilla cursor depth outside it.
            var projection = eye.projectionMatrix;
            float z = projection.MultiplyPoint(Vector3.back * depth).z;
            var position = projection.inverse.MultiplyPoint(new Vector3(2f * viewport.x - 1f, 2f * viewport.y - 1f, z));
            position.z = -position.z;
            // Keep the model's size constant as it moves between paper and cursor depth.
            // Zoom and depth then affect its apparent size just like the vanilla quill.
            float scale = eye.orthographic ? 1f : CursorDepth;
            bool wiping = tool == ChartTool.Eraser;
            pointerMesh.sharedMesh = wiping ? ChartAssets.Cloth : ChartAssets.Pen;
            pointerRenderer.sharedMaterial = wiping ? ChartAssets.ClothFinish : ChartAssets.PenFinish;
            if (pointer.transform.parent != eye.transform) pointer.transform.SetParent(eye.transform, false);
            pointer.transform.localPosition = position;
            // At the bottom of a wide view the raised folds can obscure the
            // contact corner. Limit the tilt relative to the viewing ray.
            float tilt = wiping ? 47f : 53f;
            if (wiping && !eye.orthographic)
                tilt = Mathf.Min(tilt, 65f + Mathf.Atan2(position.y, depth) * Mathf.Rad2Deg);
            pointer.transform.localRotation = Quaternion.AngleAxis(wiping ? 87f : 86f, Vector3.forward)
                * Quaternion.AngleAxis(tilt, Vector3.up) * Quaternion.AngleAxis(-90f, Vector3.right);
            pointer.transform.localScale = Vector3.one * (scale * (wiping ? 1.94f : 1.46f));
        }

        internal void Hide()
        {
            if (pointer) pointer.SetActive(false);
            if (holder) holder.gameObject.SetActive(false);
        }

        internal void Open() => holder.gameObject.SetActive(true);

        private void OnDestroy()
        {
            if (holder) Destroy(holder.gameObject);
            if (pointer) Destroy(pointer);
        }
    }

}

