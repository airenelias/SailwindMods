using UnityEngine;

namespace FreehandCharting
{
    // Resting transforms in charting kit space.
    internal readonly struct ToolLayout
    {
        internal readonly Vector3 Position, Scale;
        internal readonly Quaternion Rotation;

        private ToolLayout(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
        }

        internal static readonly ToolLayout Pen = new ToolLayout(
            new Vector3(-0.273616999f, 0.0430000015f, -0.00400000019f),
            new Quaternion(0f, -0.0186741389f, 0f, 0.999825656f),
            new Vector3(1f, 1f, 1f));

        internal static readonly ToolLayout Cloth = new ToolLayout(
            new Vector3(-0.259161115f, 0.118000001f, 0.112000003f),
            new Quaternion(-0f, -0.707106829f, -0f, 0.707106709f),
            new Vector3(1f, 1f, 1f));
    }
}
