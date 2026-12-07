namespace Cognitive3D.Serialization
{
    /// <summary>
    /// Quantization step sizes for a pose block, stored as the format stores them: integer counts of
    /// 1e-9 units (nanometres for position, 1e-9 quaternion units for rotation, 1e-9 for scale). Integers
    /// so every language computes the same step (a float 0.0001 is inexact in binary). The real step used
    /// in arithmetic is <c>field * 1e-9</c>, computed in double.
    /// </summary>
    internal readonly struct PoseSteps
    {
        internal readonly int Pos;    // nanometres;        default 100000 = 0.1 mm
        internal readonly int Rot;    // 1e-9 quat units;   default 100000 = 0.0001 (~0.01 deg); max 100000000
        internal readonly int Scale;  // 1e-9 units;        default 100000 = 0.0001

        internal PoseSteps(int pos, int rot, int scale)
        {
            Pos = pos;
            Rot = rot;
            Scale = scale;
        }

        internal static PoseSteps Default { get { return new PoseSteps(100000, 100000, 100000); } }

        internal const int RotStepMax = 100000000; // a unit quaternion can never quantize to all zeros while rot_step <= 0.1
    }
}
