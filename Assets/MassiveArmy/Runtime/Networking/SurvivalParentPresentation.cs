using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        sealed class PlayerPresentation {internal SurvivalPlayerProxy proxy;internal FramePose local;internal bool parented;}
        readonly Dictionary<long,PlayerPresentation> clientPlayers=new Dictionary<long,PlayerPresentation>();
        readonly Dictionary<long,(long frame,int body,Double3 point)> playerLocalPositions=new Dictionary<long,(long,int,Double3)>();
        readonly Dictionary<long,(Double3 point,Quaternion rotation)> presentedShips=new Dictionary<long,(Double3,Quaternion)>();
        readonly Dictionary<long,Quaternion> shipPresentationRotations=new Dictionary<long,Quaternion>();
        void ReceivePlayers(SurvivalSnapshot snapshot){
            foreach(long id in snapshot.removed){clientPlayers.Remove(id);playerLocalPositions.Remove(id);}
            foreach(var entity in snapshot.changed)if(entity.kind=="player"){
                var proxy=JsonUtility.FromJson<SurvivalPlayerProxy>(entity.data);var entry=new PlayerPresentation{proxy=proxy};entry.parented=proxy.TryParentPose(out entry.local);entry.local.body=entity.pose.body;clientPlayers[entity.id]=entry;
            }
        }
        /// <summary>The other survivors in view and the universe each has reached, those aboard the given ship first.</summary>
        internal void Companions(long ship,List<(string name,string universe,bool aboard)> into){
            into.Clear();foreach(var entry in clientPlayers.Values)if(entry.proxy.actor!=ActorId)into.Add((entry.proxy.name,entry.proxy.universe,entry.proxy.parentKind=="ship"&&entry.proxy.parent==ship));
            into.Sort((a,b)=>a.aboard!=b.aboard?(a.aboard?-1:1):string.CompareOrdinal(a.name,b.name));
        }
        sealed class NameTag {public Transform root;public Mesh mesh;public string text;}
        readonly Dictionary<long,NameTag> nameTags=new Dictionary<long,NameTag>();Material tagMaterial;
        /// <summary>A survivor's name and universe over their head, turned to whoever is looking.</summary>
        void PresentNameTag(long id,Vector3 head,Vector3 up){
            var eye=Camera.main;if(eye==null||!clientPlayers.TryGetValue(id,out var entry))return;
            string text=ShipLettering.Plain(entry.proxy.name)+"\n"+entry.proxy.universe;
            if(!nameTags.TryGetValue(id,out var tag)){
                var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipScreen");if(shader==null)return;
                if(tagMaterial==null){tagMaterial=new Material(shader){name="Name tags"};tagMaterial.SetTexture("_Lettering",ShipLettering.Atlas);}
                var go=new GameObject("Name tag");go.transform.SetParent(clientWorld.transform,false);tag=new NameTag{root=go.transform,mesh=new Mesh{name="Name tag"}};
                go.AddComponent<MeshFilter>().sharedMesh=tag.mesh;var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=tagMaterial;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;nameTags.Add(id,tag);
            }
            if(tag.text!=text){tag.text=text;ShipLettering.NameTag(tag.mesh,text);}
            var at=head+up*.35f;var away=at-eye.transform.position;bool near=away.sqrMagnitude<60*60&&away.sqrMagnitude>.25f;
            if(tag.root.gameObject.activeSelf!=near)tag.root.gameObject.SetActive(near);
            if(near)tag.root.SetPositionAndRotation(at,Quaternion.LookRotation(away,up));
        }
        void DropNameTags(bool all){
            List<long> gone=null;foreach(var pair in nameTags)if(all||!entityViews.ContainsKey(pair.Key))(gone??=new List<long>()).Add(pair.Key);
            if(gone!=null)foreach(long id in gone){if(nameTags.Remove(id,out var tag)){Destroy(tag.mesh);if(tag.root!=null)Destroy(tag.root.gameObject);}}
            if(all&&tagMaterial!=null){Destroy(tagMaterial);tagMaterial=null;}
        }
        void PrepareShipPoses()=>PrepareShipPoses((float)(1-Math.Exp(-15*Time.unscaledDeltaTime)));
        void PrepareShipPoses(float blend){
            presentedShips.Clear();
            foreach(var entity in visible.Values)if(entity.kind=="ship"||entity.kind=="ship-proxy"){
                long id=entity.id/8;bool occupied=predicted?.ship?.entity==id;var state=occupied?(VisualMotion?.ship??predicted.ship):clientShips.GetValueOrDefault(id);if(state==null)continue;
                var point=SurvivalVehicleSimulation.Position(state.pose);var rotation=ShipRotation(state);
                // A landed ship's rendered ramp must meet the authoritative walking
                // contacts immediately. Airborne interpolation advances from the last
                // presented pose, including after proxy -> detailed model promotion.
                if(!occupied&&!state.landed&&!(entityPositions.TryGetValue(entity.id,out var was)&&(point-was).Magnitude>1e6)){if(entityPositions.TryGetValue(entity.id,out var before))point=before+(point-before)*blend;if(shipPresentationRotations.TryGetValue(id,out var previous))rotation=Quaternion.Slerp(previous,rotation,blend);}
                presentedShips[id]=(point,rotation);shipPresentationRotations[id]=rotation;entityPositions[entity.id]=point;
            }
        }
        bool ParentPlayerPose(long id,out Double3 point,out Vector3 up,out Quaternion rotation){
            point=default;up=Vector3.up;rotation=Quaternion.identity;
            if(!clientPlayers.TryGetValue(id,out var entry)||!entry.parented)return false;
            Double3 centre;Quaternion parent;long frame=entry.proxy.parent*8+(entry.proxy.parentKind=="ship"?5:2);
            if(entry.proxy.parentKind=="ship"){
                if(!presentedShips.TryGetValue(entry.proxy.parent,out var ship))return false;centre=ship.point;parent=ship.rotation;
            }else if(entry.proxy.parentKind=="vehicle"&&clientMachines.TryGetValue(entry.proxy.parent,out var vehicle)){
                centre=predicted?.vehicle?.entity==vehicle.id?SurvivalVehicleSimulation.Position(predicted.vehicle.pose):SurvivalVehicleSimulation.Position(vehicle.pose);
                parent=predicted?.vehicle?.entity==vehicle.id?SurvivalVehicleSimulation.Rotation(predicted.vehicle):Quaternion.FromToRotation(Vector3.up,PlanetPrecisionPolicy.Direction(centre))*Quaternion.Euler(0,vehicle.pose.yaw,0);
            }else return false;
            var local=SurvivalVehicleSimulation.Position(entry.local);if(playerLocalPositions.TryGetValue(id,out var before)&&before.frame==frame&&before.body==entry.local.body)local=before.point+(local-before.point)*(1-Math.Exp(-15*Time.unscaledDeltaTime));playerLocalPositions[id]=(frame,entry.local.body,local);
            point=centre+Double3.Rotate(parent,local);up=parent*Vector3.up;rotation=parent*Quaternion.Euler(0,entry.local.yaw,0);return true;
        }
        void ClearParentPresentations(){DropNameTags(true);clientPlayers.Clear();playerLocalPositions.Clear();presentedShips.Clear();shipPresentationRotations.Clear();}
    }
}
