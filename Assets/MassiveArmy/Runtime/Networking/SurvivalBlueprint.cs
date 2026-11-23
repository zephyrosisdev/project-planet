using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace MassiveArmy.Networking
{
    public sealed partial class SurvivalNetworkSession
    {
        BlueprintWheel blueprintWheel;
        internal bool blueprintWheelOpen;
        PlayerModuleKind blueprintKind;
        int blueprintPage, blueprintSelection, blueprintTurn, blueprintCancelFrame = -1;
        Mesh blueprintMesh;
        Material blueprintMaterial;
        PlayerModuleKind meshKind;
        PlayerBuildCommand blueprintTarget;
        Double3 blueprintPoint;
        Quaternion blueprintRotation;
        double nextBlueprintProbe;

        bool BlueprintEquipped => latest?.self?.inventory?.AtSlot(latest.self.inventory.activeSlot)?.item == "building-blueprint";

        void BlueprintInput()
        {
            var mouse = Mouse.current;
            var keys = Keyboard.current;
            if (!BlueprintEquipped || ClientMenuOpen || ChatInputCaptured || !Application.isFocused ||
                predicted?.ship != null || predicted?.vehicle != null || predicted?.eva == true || mouse == null)
            {
                CloseBlueprintWheel();
                blueprintTarget = null;
                return;
            }

            if (mouse.rightButton.wasPressedThisFrame)
            {
                blueprintWheelOpen = true;
                blueprintPage = BlueprintWheel.Page((int)blueprintKind);
                blueprintSelection = (int)blueprintKind;
                blueprintWheel ??= new BlueprintWheel(transform, BuildingProfiles);
                UpdateNetworkCursor();
            }
            if (blueprintWheelOpen)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll != 0)
                {
                    blueprintPage = (blueprintPage + (scroll > 0 ? 1 : 2)) % 3;
                    blueprintSelection = BlueprintWheel.Start(blueprintPage);
                }
                var cursor = mouse.position.ReadValue() - new Vector2(Screen.width * .5f, Screen.height * .5f);
                if (cursor.sqrMagnitude > 45 * 45)
                    blueprintSelection = BlueprintWheel.Start(blueprintPage) + PlayerBuildingProfiles.Radial(cursor, BlueprintWheel.Count(blueprintPage));
                blueprintWheel.Show(blueprintPage, blueprintSelection);
                if (keys?.escapeKey.wasPressedThisFrame == true)
                {
                    blueprintCancelFrame = Time.frameCount;
                    CloseBlueprintWheel();
                }
                else if (mouse.rightButton.wasReleasedThisFrame)
                {
                    blueprintKind = (PlayerModuleKind)blueprintSelection;
                    blueprintTurn = 0;
                    CloseBlueprintWheel();
                }
                nextBlueprintProbe = 0;
                return;
            }

            if (keys?.rKey.wasPressedThisFrame == true)
            {
                blueprintTurn = (blueprintTurn + 1) % 4;
                nextBlueprintProbe = 0;
            }
            bool place = mouse.leftButton.wasPressedThisFrame;
            if (place || Time.unscaledTimeAsDouble >= nextBlueprintProbe)
            {
                nextBlueprintProbe = Time.unscaledTimeAsDouble + .07;
                blueprintTarget = AimBlueprint();
            }
            if (place && blueprintTarget != null)
            {
                if (latest.self.inventory.Has(IndustrialCatalog.ModuleCost(blueprintKind.ToString())))
                    Submit(new SurvivalAction { kind = "building", building = blueprintTarget });
                else Status = "Construction materials unavailable";
            }
        }

        PlayerBuildCommand AimBlueprint()
        {
            var camera = clientWorld.View;
            var eye = clientWorld.RenderToBody(camera.transform.position);
            var view = new Double3(camera.transform.forward);
            var profile = BuildingProfiles[(int)blueprintKind];
            int body = clientWorld.definition.bodyId;
            var surface = new PlanetSurface(clientWorld.definition);
            var feet = latest.self.pose;
            double best = 1.8;
            PlayerBuildCommand command = null;

            foreach (var pair in clientBuildings)
            {
                var part = pair.Value;
                if (part.owner != ActorId || clientBuildingBodies[pair.Key] != body) continue;
                var site = part.Site();
                if (PlayerBuildAuthority.Pose(body, site, part.position).Distance(feet) > 18) continue;
                var outputs = BuildingProfiles[(int)part.kind].outputs;
                var parentRotation = Quaternion.Euler(0, part.yaw, 0);
                for (int socket = 0; socket < outputs.Length; socket++)
                {
                    var output = outputs[socket];
                    var socketLocal = part.position + parentRotation * output.point;
                    var point = PlayerBuildAuthority.Point(site, socketLocal);
                    var offset = point - eye;
                    double depth = offset.x * view.x + offset.y * view.y + offset.z * view.z;
                    if (depth <= 0 || depth > PlayerBuildingProfiles.Reach) continue;
                    double score = (offset - view * depth).Magnitude + depth * .02;
                    if (score >= best) continue;
                    bool occupied = false;
                    foreach (var child in clientBuildings.Values)
                    {
                        if (child.site != part.site || child.parent != part.id || child.parentSocket != socket) continue;
                        occupied = true;
                        break;
                    }
                    if (occupied) continue;
                    for (int input = 0; input < profile.inputs.Length; input++)
                    {
                        var connector = profile.inputs[input];
                        if (connector.kind != output.kind) continue;
                        float yaw = PlayerBuildAuthority.SocketYaw(part.yaw, output, connector, profile, blueprintTurn);
                        var localRotation = Quaternion.Euler(0, yaw, 0);
                        blueprintPoint = PlayerBuildAuthority.Point(site, socketLocal - localRotation * connector.point);
                        blueprintRotation = site.rotation * localRotation;
                        command = new PlayerBuildCommand { operation = "place", kind = blueprintKind, site = part.site,
                            parent = part.id, socket = socket, input = input, turn = blueprintTurn };
                        best = score;
                        break;
                    }
                }
            }
            if (command != null || (!profile.Foundation && !profile.Room)) return command;

            // Sample the canonical ray without converting a planetary radius to float.
            double Gap(double distance)
            {
                var point = eye + view * distance;
                return point.Magnitude - surface.Definition.radius - surface.SampleHeight(point);
            }

            double before = 0;
            double previous = Gap(0);
            for (double at = .5; at <= PlayerBuildingProfiles.Reach; at += .5)
            {
                double gap = Gap(at);
                if (previous >= 0 && gap <= 0)
                {
                    double after = at;
                    for (int step = 0; step < 10; step++)
                    {
                        double middle = (before + after) * .5;
                        if (Gap(middle) > 0) before = middle;
                        else after = middle;
                    }
                    var ground = eye + view * ((before + after) * .5);
                    var pose = new FramePose { body = body, x = ground.x, y = ground.y, z = ground.z };
                    if (pose.Distance(feet) > PlayerBuildingProfiles.Reach) return null;
                    var up = PlanetPrecisionPolicy.Direction(ground);
                    var tangent = Quaternion.FromToRotation(Vector3.up, up);
                    var heading = SurvivalMovement.Tangent(SurvivalMovement.Forward(predicted), up);
                    pose.yaw = (Quaternion.Inverse(tangent) * Quaternion.LookRotation(heading, up)).eulerAngles.y + blueprintTurn * 90;
                    blueprintRotation = tangent * Quaternion.Euler(0, pose.yaw, 0);
                    blueprintPoint = profile.Room ? ConstructionPlacement.FitRoomSurface(surface, ground, blueprintRotation, profile.bounds)
                        : ground - new Double3(up) * 2.5;
                    return new PlayerBuildCommand { operation = "place", kind = blueprintKind, pose = pose };
                }
                before = at;
                previous = gap;
            }
            return null;
        }

        string BlueprintHint()
        {
            string cost = "";
            foreach (var item in IndustrialCatalog.ModuleCost(blueprintKind.ToString()))
                cost += "  " + item.count + " " + IndustrialCatalog.DisplayItem(item.item);
            return BuildingProfiles[(int)blueprintKind].name.Replace('\n',' ') + "  ·  Hold RMB for modules  ·  R rotate  ·  LMB place\n" +
                (blueprintTarget == null ? "Aim at dry ground or a compatible socket" : "Cost:" + cost);
        }

        void RenderBlueprint()
        {
            if (blueprintTarget == null || blueprintWheelOpen || !BlueprintEquipped || ClientMenuOpen || ChatInputCaptured) return;
            if (blueprintMesh == null || meshKind != blueprintKind)
            {
                if (blueprintMesh != null) Destroy(blueprintMesh);
                var geometry = new ModularGeometry();
                PlayerBuildingWorld.Append(BuildingProfiles[(int)blueprintKind], false, false, Vector3.zero, Quaternion.identity, geometry);
                blueprintMesh = geometry.Build("Blueprint preview");
                meshKind = blueprintKind;
            }
            if (blueprintMaterial == null)
            {
                blueprintMaterial = ColonyPrototypeLibrary.Material("Blueprint preview");
                blueprintMaterial.SetFloat("_Preview", 1);
                blueprintMaterial.SetFloat("_ZWrite", 0);
                blueprintMaterial.renderQueue = 3000;
            }
            var affordable = latest.self.inventory.Has(IndustrialCatalog.ModuleCost(blueprintKind.ToString()));
            blueprintMaterial.SetColor("_PreviewTint", affordable ? new Color(.25f, .85f, 1, .45f) : new Color(1, .25f, .2f, .45f));
            var transform = Matrix4x4.TRS(clientWorld.RenderBodyPosition(blueprintPoint), blueprintRotation, Vector3.one);
            Graphics.DrawMesh(blueprintMesh, transform, blueprintMaterial, 0, clientWorld.View, 0, null, ShadowCastingMode.Off, false);
        }

        void CloseBlueprintWheel()
        {
            if (!blueprintWheelOpen) return;
            blueprintWheelOpen = false;
            blueprintWheel?.Hide();
            UpdateNetworkCursor();
        }

        void DisposeBlueprint()
        {
            CloseBlueprintWheel();
            blueprintWheel?.Dispose();
            blueprintWheel = null;
            blueprintTarget = null;
            if (blueprintMesh != null) Destroy(blueprintMesh);
            if (blueprintMaterial != null) Destroy(blueprintMaterial);
            blueprintMesh = null;
            blueprintMaterial = null;
        }
    }
}
