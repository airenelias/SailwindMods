using UnityEngine;

namespace FreehandCharting
{
    internal struct PenProfile
    {
        internal readonly float width, endRatio, taperDistance;
        internal PenProfile(float width, float endRatio, float taperDistance = 0f)
        {
            this.width = width;
            this.endRatio = endRatio;
            this.taperDistance = taperDistance;
        }

        internal static PenProfile NativeRuler(float width) => new PenProfile(width, ChartRenderer.FineNib / ChartRenderer.BroadNib);

        internal float Start => width * ChartRenderer.BroadNib;
        internal float End => Start * endRatio;
        internal void ApplyRuler(LineRenderer renderer)
        {
            var style = renderer.GetComponent<RulerCurve>();
            if (!style) style = renderer.gameObject.AddComponent<RulerCurve>();
            style.Set(renderer, ChartRenderer.BroadNib * endRatio);
            renderer.widthMultiplier = width;
        }
    }

    // Chart redraws reuse the same pool. Allocate a Unity curve only when the
    // normalized width profile on this renderer changes.
    internal sealed class RulerCurve : MonoBehaviour
    {
        private float end = -1f;

        internal void Set(LineRenderer renderer, float nextEnd)
        {
            if (end == nextEnd) return;
            end = nextEnd;
            renderer.widthCurve = AnimationCurve.Linear(0f, ChartRenderer.BroadNib, 1f, end);
        }
    }
}
