using UnityEngine;
namespace MassiveArmy.Planetary
{
    public struct ScaledBodyPose {public Vector3 position;public float radius,factor;}
    public static class ScaledSpace
    {
        /// <summary>Rendering only: same factor for centre and radius preserves angular size.</summary>
        public static ScaledBodyPose Project(UniversePosition body,UniversePosition observer,double radius,float shellDistance=10000)
        {
            var d=body.RelativeTo(observer);double distance=d.Magnitude;
            double factor=System.Math.Min(1,shellDistance/System.Math.Max(1,distance));
            return new ScaledBodyPose{position=(d*factor).Float,radius=(float)(radius*factor),factor=(float)factor};
        }
    }

    internal static class CelestialWarpProjection
    {
        const float CompressionCone = .625f;
        const float DepthEdge = .81096312f;
        internal const float AngularStrength = .20f;

        internal static Vector3 DepthShift(Vector3 centre, float radius, Vector4 warp)
        {
            if (warp.w <= 0) return Vector3.zero;
            float distance = centre.magnitude;
            float clearance = distance - 2 * radius;
            if (clearance <= 0 || distance < 1e-5f) return Vector3.zero;
            var direction = centre / distance;
            float forward = Vector3.Dot(direction, (Vector3)warp);
            float depth = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(DepthEdge, 1, forward));
            float range = clearance * (clearance / (clearance + .5f * radius));
            return direction * (.65f * warp.w * depth * range);
        }

        // Matches CelestialWarp.hlsl for the atmosphere screen bounds.
        internal static Vector3 Direction(Vector3 ray, Vector4 warp)
        {
            if (warp.w <= 0) return ray;
            var axis = (Vector3)warp;
            float axisLength = axis.magnitude;
            if (axisLength < 1e-5f) return ray;
            axis /= axisLength;
            float mu = Mathf.Clamp(Vector3.Dot(ray, axis), -1, 1);
            var lateral = ray - mu * axis;
            float lateralLength = lateral.magnitude;
            float x = Mathf.Atan2(lateralLength, mu) / CompressionCone;
            if (x >= 1) return ray;
            float strength = warp.w * AngularStrength;
            float tail = 1 - x;
            float mapped = x < .7f ? x * (1 - strength + (17f / 14f) * strength * x) : x - (7f / 6f) * strength * tail * tail;
            float angle = CompressionCone * mapped;
            return lateral * (Mathf.Sin(angle) / Mathf.Max(lateralLength, 1e-7f)) + Mathf.Cos(angle) * axis;
        }

        internal static void WidenTerrainFrustum(Camera camera, Plane[] planes)
        {
            // The remaining angular warp can pull terrain rays inward by .021 radians.
            for (int i = 0; i < 4; i++)
            {
                var normal = Vector3.RotateTowards(planes[i].normal, camera.transform.forward, .025f, 0);
                planes[i] = new Plane(normal, camera.transform.position);
            }
        }
    }
}
