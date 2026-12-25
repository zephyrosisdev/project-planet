#if !UNITY_SERVER
using System;
using UnityEngine;
using UnityEngine.VFX;

namespace MassiveArmy.Planetary
{
    internal sealed class ShipSpeedParticles : IDisposable
    {
        static readonly int EmissionRate = Shader.PropertyToID("EmissionRate");
        static readonly int Intensity = Shader.PropertyToID("Intensity");
        static readonly int Warp = Shader.PropertyToID("Warp");
        static readonly int SpeedFraction = Shader.PropertyToID("SpeedFraction");
        static readonly int FlowDirection = Shader.PropertyToID("FlowDirection");
        const double LightSpeed = 299792458;
        const float MaxCompression = .80f;
        const float MinimumVisibleCompression = .0001f;
        VisualEffect effect;
        bool assetMissing, wasWarping, warpHeadingPending, fadingWarpHeading;
        float intensity, warpBlend, compression;
        Vector3 direction = Vector3.forward;
        Vector3 compressionDirection = Vector3.forward;
        internal Vector4 CelestialWarp => compression == 0 ? Vector4.zero :
            new Vector4(compressionDirection.x, compressionDirection.y, compressionDirection.z, compression);

        internal void Present(PlanetSpacecraft ship, float atmosphereClearance, bool paused, float deltaTime)
        {
            if (ship == null)
            {
                compression = 0;
                wasWarping = warpHeadingPending = fadingWarpHeading = false;
                HideParticles();
                return;
            }
            if (effect != null) effect.pause = paused;
            if (paused) return;

            var navigation = ship.Navigation;
            bool routeWarp = navigation.phase == NavigationPhase.Warp;
            float warp = 0;
            double speed, peakWarpSpeed = 0;
            Vector3 travel = direction;
            if (ship.Landed || ship.Docked)
            {
                speed = 0;
            }
            else if (routeWarp)
            {
                double progress = Math.Clamp(navigation.warpProgress, 0, 1);
                var path = navigation.warpLeg == NavigationWarpLeg.Destination
                    ? navigation.exit - navigation.entry : navigation.warpExitOffset - navigation.warpEntryOffset;
                double distance = path.Magnitude;
                double speedFraction = navigation.WarpSpeedFraction(progress);
                warp = navigation.smoothWarp ? (float)speedFraction : Mathf.Lerp(.35f, 1, Mathf.Sin((float)progress * Mathf.PI));
                // The derivative of the eased warp path is the visual flight speed.
                peakWarpSpeed = distance * navigation.WarpPeakRate / Math.Max(1, navigation.warpDuration);
                speed = peakWarpSpeed * speedFraction;
                travel = distance > 1 ? (path * (1 / distance)).Float : ship.Rotation * Vector3.forward;
            }
            else if (ship.CruiseActive)
            {
                warp = 1;
                var velocity = ship.Pose.linearVelocity;
                speed = velocity.Magnitude;
                travel = double.IsFinite(speed) && speed > 1
                    ? (velocity * (1 / speed)).Float : ship.Rotation * Vector3.forward;
            }
            else
            {
                ship.FlightReference(out _, out var velocity, out _, out _);
                speed = velocity.Magnitude;
                if (double.IsFinite(speed) && speed > 1) travel = (velocity * (1 / speed)).Float;
            }

            if (!double.IsFinite(speed)) speed = peakWarpSpeed = 0;
            float target = routeWarp && navigation.smoothWarp ? warp :
                warp > 0 ? Mathf.Lerp(.56f, 1, warp) : FlightIntensity(speed);
            target *= atmosphereClearance;
            bool wasVisible = intensity > .001f;
            intensity = Mathf.MoveTowards(intensity, target, deltaTime * (target > intensity ? 3.5f : 2f));
            warpBlend = Mathf.MoveTowards(warpBlend, warp, deltaTime * 3f);
            UpdateCompression(speed, peakWarpSpeed, travel, routeWarp || warp > 0, routeWarp, deltaTime);
            direction = wasVisible ? Vector3.RotateTowards(direction, travel, deltaTime * 1.6f, 0) : travel;
            if (intensity <= .001f)
            {
                HideParticles();
                return;
            }
            if (effect == null && !Prepare()) return;
            bool start = !effect.gameObject.activeSelf;
            // Keep the particle space aligned to the render axes. Turning the flow
            // steers new streaks while existing ones finish along their old paths.
            effect.transform.position = ship.LocalToRender(Vector3.zero);
            effect.SetVector3(FlowDirection, direction);
            effect.SetFloat(EmissionRate, intensity * Mathf.Lerp(175, 380, warpBlend));
            effect.SetFloat(Intensity, intensity);
            effect.SetFloat(Warp, warpBlend);
            double stretchSpeed = peakWarpSpeed > 0 ? peakWarpSpeed :
                ship.CruiseActive ? PlanetSpacecraft.CruiseSpeed : LightSpeed;
            effect.SetFloat(SpeedFraction, Mathf.Clamp01((float)(speed / stretchSpeed)));
            if (start)
            {
                effect.gameObject.SetActive(true);
                effect.Reinit();
            }
        }

        internal static float AtmosphereClearance(PlanetDefinition body, UniversePosition observer)
        {
            float ceiling = body.AtmosphereCeiling;
            if (ceiling <= 0 || body.surfacePressure <= .001f) return 1;
            double altitude = observer.RelativeTo(body.position).Magnitude - body.radius;
            return Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.5f, 1, (float)(altitude / ceiling)));
        }

        internal static float FlightIntensity(double speed)
        {
            float fraction = Mathf.Clamp01((float)Math.Log10(Math.Max(1, speed) / 160) / 1.35f);
            return Mathf.SmoothStep(0, .60f, fraction);
        }

        void UpdateCompression(double speed, double peakWarpSpeed, Vector3 travel, bool warping, bool routeWarp, float deltaTime)
        {
            // Use light speed for ordinary flight and leave room for the full
            // acceleration and braking curve of a faster-than-light route.
            float target = MaxCompression * Mathf.Clamp01((float)(speed / Math.Max(LightSpeed, peakWarpSpeed)));
            if (warping || compression <= target + .0005f) fadingWarpHeading = false;
            else if (wasWarping) fadingWarpHeading = true;
            if (!warping) warpHeadingPending = false;
            else if (!wasWarping)
            {
                // Fade out any remaining sideways effect before lighting up
                // the path itself. The starfield never sweeps between axes.
                warpHeadingPending = compression > MinimumVisibleCompression &&
                    Vector3.Dot(compressionDirection, travel) < .99999f;
                if (!warpHeadingPending) compressionDirection = travel;
            }
            wasWarping = warping;
            if (warpHeadingPending && compression <= .0005f)
            {
                compression = 0;
                compressionDirection = travel;
                warpHeadingPending = false;
            }

            if (warpHeadingPending) target = 0;
            else if (routeWarp && warping) compressionDirection = travel;
            else if (target >= MinimumVisibleCompression && !fadingWarpHeading)
                compressionDirection = compression == 0 ? travel :
                    Vector3.RotateTowards(compressionDirection, travel, deltaTime * 4, 0);

            float responseTime = warpHeadingPending ? .045f : target > compression ? .12f : .30f;
            compression = Mathf.Lerp(compression, target, 1 - Mathf.Exp(-deltaTime / responseTime));
            if (target < MinimumVisibleCompression && compression < MinimumVisibleCompression)
                compression = 0;
        }

        bool Prepare()
        {
            if (assetMissing) return false;
            var asset = Resources.Load<VisualEffectAsset>("MassiveArmy/ShipArt/ShipSpeed");
            if (asset == null)
            {
                assetMissing = true;
                Debug.LogWarning("Ship speed Visual Effect Graph is missing.");
                return false;
            }
            var host = new GameObject("Ship speed streaks");
            host.SetActive(false);
            effect = host.AddComponent<VisualEffect>();
            effect.visualEffectAsset = asset;
            return true;
        }

        void HideParticles()
        {
            intensity = warpBlend = 0;
            if (effect != null && effect.gameObject.activeSelf) effect.gameObject.SetActive(false);
        }

        public void Dispose()
        {
            HideParticles();
            if (effect != null) ArmyLifetime.Destroy(effect.gameObject);
        }
    }
}
#endif
