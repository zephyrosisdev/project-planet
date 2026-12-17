using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace MassiveArmy.Planetary
{
    internal struct TowerFloorSelection
    {
        ulong tower;
        int floor, selected;
        bool chosen;

        internal bool Read(Keyboard keys,SettlementPlot plot,int current,out int destination,out bool confirm)
        {
            confirm=keys.fKey.wasPressedThisFrame;
            bool up=keys.pageUpKey.wasPressedThisFrame,down=keys.pageDownKey.wasPressedThisFrame;
            bool ground=keys.homeKey.wasPressedThisFrame,roof=keys.endKey.wasPressedThisFrame;
            destination=current;
            if(!confirm&&!up&&!down&&!ground&&!roof)return false;
            int highest=SurvivalTowerInterior.LevelCount(plot)-1;
            if(tower!=plot.BuildingId||floor!=current)
            {
                tower=plot.BuildingId;
                floor=current;
                selected=current;
                chosen=false;
            }
            if(up||down||ground||roof)
            {
                selected=ground?0:roof?highest:Mathf.Clamp(selected+(up?1:-1),0,highest);
                chosen=true;
            }
            destination=chosen?selected:Mathf.Clamp(current+(keys.shiftKey.isPressed||current==highest?-1:1),0,highest);
            return true;
        }

        internal static bool Input(Keyboard keys)=>keys!=null&&
            (keys.fKey.wasPressedThisFrame||keys.pageUpKey.wasPressedThisFrame||keys.pageDownKey.wasPressedThisFrame||
                keys.homeKey.wasPressedThisFrame||keys.endKey.wasPressedThisFrame);
        internal static string Prompt(int current,int target)=>$"Lift · floor {current} → {target} · PgUp / PgDn select · F ride";
    }

    public sealed partial class PlanetFirstPersonController
    {
        internal SurvivalTowerRide TowerLift {get;private set;}
        internal bool RidingTowerLift=>TowerLift.tower!=0;
        internal void StartTowerLift(SurvivalTowerRide lift)
        {
            TowerLift=lift;
            verticalSpeed=0;
            grounded=true;
        }

        bool StepTowerLift(float dt)
        {
            if(!RidingTowerLift)return false;
            var lift=TowerLift;
            lift.elapsed+=dt;
            position=lift.Position;
            TowerLift=lift.Arrived?default:lift;
            verticalSpeed=0;
            grounded=true;
            Environment.Step(surface.Definition,(float)(position.Magnitude-surface.Definition.radius),dt);
            PresentPlanet();
            return true;
        }
    }

    public sealed partial class PlanetDevelopment
    {
        TowerFloorSelection towerSelection;
        SurvivalTowerRide networkTowerLift;
        Material towerLiftMaterial;
        Mesh towerLiftMesh;
        internal SurvivalTowerRide PresentedTowerLift=>NetworkPresentation?networkTowerLift:player?.TowerLift??default;

        bool OfflineTowerLiftInput(Keyboard keys)
        {
            if(!IsFirstPerson||player==null||player.AttachedToShip||player.RidingTowerLift||PersonalMenuOpen||
                !TowerFloorSelection.Input(keys)||settlementGeneration==null)return false;
            var point=player.PreciseBodyPosition;
            if(!settlementGeneration.TryTowerPanel(point,out var plot,out int floor)||
                !towerSelection.Read(keys,plot,floor,out int target,out bool confirm))return false;
            SurvivalNotice=TowerFloorSelection.Prompt(floor,target);
            if(confirm&&target!=floor)player.StartTowerLift(SurvivalTowerRide.Start(plot,point,floor,target));
            return confirm;
        }

        void DrawTowerLift(CommandBuffer commands)
        {
            var lift=PresentedTowerLift;
            if(lift.tower==0)return;
            if(towerLiftMesh==null)
            {
                towerLiftMaterial=new Material(Resources.Load<Material>("MassiveArmy/ColonyPrototypes/SettlementInstanced"))
                    { name="Tower lift cabin" };
                towerLiftMaterial.SetFloat("_SettlementNightEmission",.85f);
                var geometry=new ModularGeometry();
                var panel=new Color(.35f,.42f,.42f,.22f);
                geometry.Box(new Vector3(0,-.08f,0),new Vector3(2.04f,.16f,2.15f),new Color(.31f,.34f,.31f));
                geometry.Box(new Vector3(0,2.46f,0),new Vector3(2.04f,.13f,2.15f),panel);
                geometry.Box(new Vector3(0,2.37f,0),new Vector3(1.48f,.045f,1.36f),new Color(.96f,.91f,.73f,.64f));
                geometry.Box(new Vector3(0,1.2f,-1.06f),new Vector3(2.04f,2.4f,.075f),panel);
                for(int side=-1;side<=1;side+=2)
                    geometry.Box(new Vector3(side*1.01f,1.2f,0),new Vector3(.075f,2.4f,2.15f),panel);
                towerLiftMesh=geometry.Build("Tower lift car");
                towerLiftMesh.UploadMeshData(true);
            }
            commands.DrawMesh(towerLiftMesh,Matrix4x4.TRS(RenderBodyPosition(lift.Car),lift.rotation,Vector3.one),towerLiftMaterial,0,0);
        }

        void ReleaseTowerLift()
        {
            ArmyLifetime.Destroy(towerLiftMesh);
            ArmyLifetime.Destroy(towerLiftMaterial);
        }
    }
}

namespace MassiveArmy.Networking
{
    using MassiveArmy.Planetary;

    public sealed partial class SurvivalNetworkSession
    {
        TowerFloorSelection clientTowerSelection;

        bool ClientTowerLiftInput(Keyboard keys)
        {
            if(predicted==null||predicted.ship!=null||predicted.vehicle!=null||predicted.eva||ClientMenuOpen||
                !TowerFloorSelection.Input(keys))return false;
            if(predicted.ActiveTowerLift.tower!=0)return true;
            var point=SurvivalVehicleSimulation.Position(predicted.pose);
            if(clientWorld?.SettlementGeneration?.TryTowerPanel(point,out var plot,out int floor)!=true||
                !clientTowerSelection.Read(keys,plot,floor,out int target,out bool confirm))return false;
            Status=TowerFloorSelection.Prompt(floor,target);
            if(confirm&&target!=floor)Submit(new SurvivalAction{kind="tower-lift",slot=target});
            return confirm;
        }

        string BeginTowerLift(Peer peer,int target)
        {
            var motion=peer.motion;
            if(motion.pose.frame!=0||motion.eva||peer.record.attachedShip!=0||peer.record.controlledEntity!=0||
                motion.ActiveTowerLift.tower!=0||!surfaces.TryGetValue(motion.pose.body,out var surface))
                return "The lift requires a player at a tower landing";
            var source=AuthoritySettlements(surface.Definition);
            var point=SurvivalVehicleSimulation.Position(motion.pose);
            if(source?.TryTowerPanel(point,out var plot,out int level)!=true||target<0||
                target>=SurvivalTowerInterior.LevelCount(plot)||target==level)
                return "Choose another floor at a tower lift panel";
            foreach(var other in peers.Values)
                if(other.motion.pose.body==motion.pose.body&&other.motion.ActiveTowerLift.tower==plot.BuildingId)
                    return "The lift is carrying another passenger";
            motion.towerLift=new List<SurvivalTowerRide>{SurvivalTowerRide.Start(plot,point,level,target)};
            SurvivalMovement.ResetWalkingVelocity(motion);
            motion.verticalSpeed=0;
            motion.epoch++;
            peer.input.Clear();
            return null;
        }

        internal static bool StepTowerLift(SurvivalMotion motion,SurvivalInput input,float dt)
        {
            var lift=motion.ActiveTowerLift;
            if(lift.tower==0)return false;
            lift.elapsed+=dt;
            var point=lift.Position;
            var up=PlanetPrecisionPolicy.Direction(point);
            var forward=SurvivalMovement.WalkForward(motion,input,up);
            motion.forwardX=forward.x; motion.forwardY=forward.y; motion.forwardZ=forward.z;
            motion.pitch=Mathf.Clamp(motion.pitch-input.lookY,-85,85);
            motion.pose.x=point.x;motion.pose.y=point.y;motion.pose.z=point.z;
            motion.sequence=input.sequence;
            motion.grounded=true;
            motion.verticalSpeed=0;
            if(lift.Arrived)motion.towerLift.Clear();
            else motion.towerLift[0]=lift;
            return true;
        }
    }
}
