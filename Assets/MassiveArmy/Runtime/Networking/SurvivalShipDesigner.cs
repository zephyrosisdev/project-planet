using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using MassiveArmy.Planetary;
using UnityEngine;

namespace MassiveArmy.Networking {
    // The ship designer online. The client only ever sends a design code; the server reads it, checks it and
    // applies the same landed-and-empty rules as the console.
    public sealed partial class SurvivalNetworkSession {
        ShipDesignerScreen shipDesigner;long refitRequest;

        void MakeShipDesigner()=>shipDesigner??=new ShipDesignerScreen(transform,
            ()=>latest!=null&&clientShipAssemblies.TryGetValue(latest.ownedShip,out var mine)?mine.blueprint:null,SendRefit,
            _=>{if(shipDesigner?.Open==true){inventoryOpen=industryOpen=networkMenu=campMenuOpen=droidMenuOpen=false;}UpdateNetworkCursor();});
        void OpenShipDesigner(){MakeShipDesigner();shipDesigner.Set(true);}
        void TickShipDesigner(){
            if(!Online||closing||HeadlessProbeClient||clientWorld?.Ready!=true)return;
            bool alive=latest?.self!=null&&latest.self.health>0;if(!alive)shipDesigner?.Set(false);
            var keys=UnityEngine.InputSystem.Keyboard.current;const UnityEngine.InputSystem.Key open=UnityEngine.InputSystem.Key.F6;
            bool may=alive&&latest.ownedShip!=0&&!ClientMenuOpen&&!ChatInputCaptured&&!clientWorld.PersonalMenuOpen&&!blueprintWheelOpen&&Bindings.pushToTalk!=open&&Bindings.pilotAssist!=open;
            // Nothing is built until the player first asks for it.
            if(shipDesigner==null){if(may&&Application.isFocused&&keys?.f6Key.wasPressedThisFrame==true)OpenShipDesigner();return;}
            shipDesigner.Tick(may);
        }
        (string error,string done) SendRefit(string code,ShipDeck deck){
            if(refitRequest!=0)return ("Waiting for the server",null);
            var action=new SurvivalAction{kind="ship-refit",item=code};Submit(action);
            if(action.sequence==0)return ("Server unavailable",null);
            refitRequest=action.sequence;return (null,"Asking the server");
        }
        void ReceiveRefitReply(SurvivalActionReply reply){if(refitRequest==0||reply.sequence!=refitRequest)return;refitRequest=0;shipDesigner?.Tell(reply.message,!reply.accepted);}

        /// <summary>An owner's request to rebuild their own ship.</summary>
        string RefitShip(Peer peer,string code,out string feedback){
            feedback=null;
            if(clock.Tick<peer.nextRefit)return "Wait a few seconds before changing the ship again";
            peer.nextRefit=clock.Tick+Config.tickRate*3L;
            string policy=authority.World.ConstructionPolicyError(peer.record.actor);if(policy!=null)return policy;
            var design=ShipDesignCode.Read(code,out var error);if(design==null)return error;
            var review=ShipDesignReview.Of(design);if(!review.Ready)return "Not ready to fly: "+review.stops[0];
            error=RebuildShip(peer,code,review.deck);if(error!=null)return error;
            feedback=design.name+" is now your ship";return null;
        }

        static bool ShipsOverlap(SurvivalShipState ship,ShipDeck deck,SurvivalShipState other,ShipDeck standing){
            var gap=SurvivalVehicleSimulation.Position(other.pose)-SurvivalVehicleSimulation.Position(ship.pose);
            if(standing==null||gap.Magnitude>2*ShipGenerator.Envelope)return false;
            var into=Quaternion.Inverse(ShipRotation(ship));
            foreach(var part in standing.grid.blueprint.parts){
                if(ShipParts.Find(part.part)?.kind==ShipPartKind.Cable)continue;
                foreach(var cell in ShipGrid.Cells(part)){var at=ShipDeck.Centre(cell);var local=Double3.Rotate(into,gap+Double3.Rotate(ShipRotation(other),new Double3(at.x,at.y,at.z)));if(deck.grid.Solid(ShipDeck.CellAt(local.x,local.y,local.z))!=null)return true;}
            }
            return false;
        }
        bool BuildingInTheWay(SurvivalShipState ship,ShipDeck deck){
            var boxes=new List<BuildSolid>();double reach=0;const float half=1.25f;
            foreach(var part in deck.grid.blueprint.parts){
                if(ShipParts.Find(part.part).kind==ShipPartKind.Cable)continue;
                foreach(var cell in ShipGrid.Cells(part)){var at=ShipDeck.Centre(cell);float x=(float)at.x,y=(float)at.y,z=(float)at.z;boxes.Add(BuildSolid.Box(x-half,x+half,z-half,z+half,y-half,y+half));reach=Math.Max(reach,Math.Sqrt(x*x+y*y+z*z)+2);}
            }
            return BuildingAuthority.Overlaps(ship.pose.body,SurvivalVehicleSimulation.Position(ship.pose),ShipRotation(ship),boxes.ToArray(),reach);
        }
    }
}
