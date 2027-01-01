using System;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;
namespace MassiveArmy.Networking {
    public sealed partial class SurvivalNetworkSession {
        static FramePose VehicleSeatLocal(SurvivalVehicleState vehicle){var pose=vehicle.pose;var offset=Double3.Rotate(SurvivalVehicleSimulation.Rotation(vehicle),new Double3(0,1.3,1.1));pose.x+=offset.x;pose.y+=offset.y;pose.z+=offset.z;return pose;}
        /// <summary>Moves a driven vehicle between the ground and a landed ship's vehicle bay. Aboard, it
        /// lives in the ship's frame, so it is carried wherever the ship flies.</summary>
        void CrossVehicleBay(Peer peer,SurvivalVehicleState state){
            foreach(var ship in authority.World.multiplayer.ships){
                if(!ship.landed||ship.pose.body!=state.pose.body||state.pose.frame!=0&&state.pose.frame!=ship.entity)continue;
                var layout=authority.World.Ship(ship.owner);if(layout==null||!layout.Grid||!layout.Deck.hasBay)continue;var deck=layout.Deck;bool open=deck.access.Doors<3||ship.bayOpen;
                bool aboard=state.pose.frame==ship.entity;
                // Climbing into a parked vehicle attaches the driver to the ship carrying it.
                if(aboard){peer.record.attachedShip=ship.entity;peer.motion.ship=ship;}if(!aboard&&state.pose.Distance(ship.pose)>60)continue;
                var rotation=SurvivalShipInteriorModel.Rotation(ship);var local=aboard?state.pose:SurvivalShipInteriorModel.Local(ship,state.pose);
                if(aboard){if(local.z<=deck.bayFront+.6)continue;}
                else if(!open||local.x<=deck.vehicleMinX+.5||local.x>=deck.bayMaxX-.5||local.z>deck.bayFront+.2||local.z<deck.bayFront-3||Math.Abs(local.y-deck.bayFloor)>1||SurvivalShipAuthority.BoardingPermission(authority.World,peer.record.actor,ship)!=null)continue;
                var turn=aboard?rotation:Quaternion.Inverse(rotation);
                var facing=turn*SurvivalVehicleSimulation.Rotation(state);var velocity=Double3.Rotate(turn,new Double3(state.velocityX,state.velocityY,state.velocityZ));
                FramePose pose;
                if(aboard){pose=SurvivalShipInteriorModel.World(ship,local);pose.frame=0;}
                else {pose=local;pose.y=deck.bayFloor+.05;}
                var forward=facing*Vector3.forward;pose.yaw=Mathf.Atan2(forward.x,forward.z)*Mathf.Rad2Deg;
                state.pose=pose;state.rotationX=facing.x;state.rotationY=facing.y;state.rotationZ=facing.z;state.rotationW=facing.w;
                state.velocityX=velocity.x;state.velocityY=velocity.y;state.velocityZ=velocity.z;
                peer.record.attachedShip=aboard?0:ship.entity;peer.motion.ship=aboard?null:ship;peer.motion.epoch++;peer.input.Clear();return;
            }
        }
        bool FindShipDriverExit(SurvivalVehicleState vehicle,long actor,out FramePose exit){
            exit=default;var ship=authority.World.multiplayer.ships.Find(s=>s.entity==vehicle.pose.frame&&s.pose.body==vehicle.pose.body);if(ship==null)return false;
            // A grid ship's bay is narrow, so try beside the vehicle before the wider offsets.
            var near=authority.World.Ship(ship.owner)?.Grid==true?new[]{Vector3.right*2.2f,Vector3.left*2.2f,Vector3.back*3.5f}:Array.Empty<Vector3>();
            foreach(var offset in near)if(Try(offset,out exit))return true;
            foreach(var offset in new[]{Vector3.right*4,Vector3.left*4,Vector3.back*6,Vector3.right*6,Vector3.left*6})if(Try(offset,out exit))return true;
            return false;
            bool Try(Vector3 offset,out FramePose found){
                found=default;var point=SurvivalVehicleSimulation.Position(vehicle.pose)+Double3.Rotate(SurvivalVehicleSimulation.Rotation(vehicle),new Double3(offset));var preferred=new FramePose{body=vehicle.pose.body,frame=ship.entity,x=point.x,y=point.y,z=point.z};
                return ChooseInteriorFeet(ship,actor,preferred,out found)&&found.Distance(vehicle.pose)<=12;
            }
        }
    }
}
