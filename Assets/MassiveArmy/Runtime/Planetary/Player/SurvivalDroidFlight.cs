using System;
using UnityEngine;
using MassiveArmy.Industrial;
using MassiveArmy.Networking;

namespace MassiveArmy.Planetary
{
    internal static class SurvivalDroidFlight
    {
        const double Clearance = 6.0;
        internal const int StepTicks = 5;
        internal const float StepSeconds = StepTicks * .1f;
        const double StepDistance = 2.5;

        internal static FramePose Pose(int body, Double3 p) => new FramePose { body = body, x = p.x, y = p.y, z = p.z };
        internal static Double3 Point(FramePose pose) => new Double3(pose.x, pose.y, pose.z);

        internal static FramePose Launch(SurvivalShipState ship, int slot)
        {
            var pose = SurvivalShipInteriorModel.World(ship, IndustrialAuthority.DroidDock(ship, slot));
            var up = PlanetPrecisionPolicy.Direction(Point(pose));
            var heading = Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, up)) *
                (SurvivalShipInteriorModel.Rotation(ship) * Vector3.forward);
            pose.yaw = Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg;
            return pose;
        }

        internal static bool CanWork(PlanetSurface surface, FramePose from, SurvivalNatureNode node,
            Func<Double3, Double3, long, bool> obstructed)
        {
            var start = Point(from);
            var target = Point(node.pose);
            var end = target + new Double3(PlanetPrecisionPolicy.Direction(target)) * (node.stage == 0 ? .8 : .35);
            return from.body == node.pose.body && (end - start).Magnitude <= 7.25 &&
                !obstructed(start, end, checked(node.id * 8 + 7)) &&
                !SurvivalWeaponGeometry.TerrainBlocked(surface, start, end);
        }

        internal static FramePose? Advance(PlanetSurface surface, FramePose from, FramePose to, bool docking,
            Func<Double3, Double3, long, bool> obstructed)
        {
            if (from.body != to.body) return null;
            var start = Point(from);
            var destination = Point(to);
            var up = new Double3(PlanetPrecisionPolicy.Direction(start));
            bool finalApproach = docking && Vector3.ProjectOnPlane((destination - start).Float, up.Float).sqrMagnitude <= 64;
            var target = finalApproach ? destination : surface.ProjectToSurface(destination, Clearance);
            var difference = target - start;
            double distance = difference.Magnitude;
            if (distance <= .02) return from;
            var step = difference * (Math.Min(StepDistance, distance) / distance);
            var next = start + step;
            if (!finalApproach)
            {
                var safe = surface.ProjectToSurface(next, Clearance);
                if (safe.Magnitude > next.Magnitude) next = safe;
            }
            var travel = next - start;
            if (travel.Magnitude > StepDistance) next = start + travel * (StepDistance / travel.Magnitude);
            bool Clear(Double3 end) => (end - start).Magnitude <= StepDistance + .001 &&
                !obstructed(start, end, 0) && !SurvivalWeaponGeometry.TerrainBlocked(surface, start, end);

            if (!Clear(next))
            {
                // Rise over steep banks and structures before retrying the direct line.
                if (start.Magnitude - surface.ProjectToSurface(start).Magnitude >= 18) return null;
                next = start + up * StepDistance;
                if (!Clear(next)) return null;
            }

            var result = Pose(from.body, next);
            var tangent = Vector3.ProjectOnPlane(step.Float, up.Float);
            if (tangent.sqrMagnitude > .05f)
                result.yaw = Mathf.MoveTowardsAngle(from.yaw,
                    (Quaternion.Inverse(Quaternion.FromToRotation(Vector3.up, up.Float)) *
                    Quaternion.LookRotation(tangent, up.Float)).eulerAngles.y, 75);
            else result.yaw = from.yaw;
            return result;
        }
    }

    internal sealed class SurvivalDroidArt : MonoBehaviour
    {
        Material shell, light;
        Double3 previousPoint, samplePoint;
        Quaternion previousRotation, sampleRotation;
        float fraction = 1;
        int sampleBody;
        bool sampleAboard;

        internal void Present(PlanetDevelopment world, int body, Double3 point, Quaternion rotation,
            bool aboard, float elapsed, float timeScale)
        {
            if (sampleBody != body || (point - samplePoint).Magnitude > 8)
            {
                previousPoint = samplePoint = point;
                previousRotation = sampleRotation = rotation;
                fraction = 1;
            }
            else if (aboard && sampleAboard)
            {
                // Keep the berth attached to the ship while blending any residual arrival offset.
                previousPoint += point - samplePoint;
                previousRotation = (rotation * Quaternion.Inverse(sampleRotation)) * previousRotation;
                samplePoint = point;
                sampleRotation = rotation;
            }
            else if (aboard != sampleAboard || (point - samplePoint).Magnitude > .001 ||
                Quaternion.Angle(rotation, sampleRotation) > .05f)
            {
                previousPoint += (samplePoint - previousPoint) * fraction;
                previousRotation = Quaternion.Slerp(previousRotation, sampleRotation, fraction);
                samplePoint = point;
                sampleRotation = rotation;
                fraction = 0;
            }
            sampleBody = body;
            sampleAboard = aboard;
            fraction = Mathf.Min(1, fraction + elapsed * timeScale / SurvivalDroidFlight.StepSeconds);
            transform.SetPositionAndRotation(
                world.RenderBodyPosition(previousPoint + (samplePoint - previousPoint) * fraction),
                Quaternion.Slerp(previousRotation, sampleRotation, fraction));
        }

        internal static GameObject Create(Transform parent)
        {
            var root = new GameObject("Ship helper droid");
            root.transform.SetParent(parent, false);
            var art = root.AddComponent<SurvivalDroidArt>();
            var shader = Shader.Find("HDRP/Lit");
            art.shell = new Material(shader);
            art.shell.SetColor("_BaseColor", new Color(.32f, .38f, .42f));
            art.light = new Material(shader);
            art.light.SetColor("_BaseColor", new Color(.055f, .92f, .71f));

            void Part(string name, PrimitiveType shape, Vector3 position, Vector3 scale, Material material)
            {
                var model = GameObject.CreatePrimitive(shape);
                model.name = name;
                model.transform.SetParent(root.transform, false);
                model.transform.localPosition = position;
                model.transform.localScale = scale;
                var collider = model.GetComponent<Collider>();
                collider.enabled = false;
                Destroy(collider);
                model.GetComponent<Renderer>().sharedMaterial = material;
            }
            Part("Armoured body", PrimitiveType.Sphere, Vector3.zero, new Vector3(1.05f,.58f,.91f), art.shell);
            Part("Scanner", PrimitiveType.Cube, new Vector3(0,.08f,.44f), new Vector3(.55f,.14f,.12f), art.light);
            Part("Left hover pod", PrimitiveType.Cylinder, new Vector3(-.58f,-.03f,0), new Vector3(.34f,.15f,.34f), art.shell);
            Part("Right hover pod", PrimitiveType.Cylinder, new Vector3(.58f,-.03f,0), new Vector3(.34f,.15f,.34f), art.shell);
            Part("Utility arm", PrimitiveType.Cube, new Vector3(.15f,-.34f,.19f), new Vector3(.14f,.35f,.21f), art.shell);
            return root;
        }

        void OnDestroy()
        {
            if (shell != null) Destroy(shell);
            if (light != null) Destroy(light);
        }
    }
}
