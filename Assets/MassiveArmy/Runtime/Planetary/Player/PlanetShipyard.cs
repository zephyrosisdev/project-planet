using System;
using MassiveArmy.Industrial;
namespace MassiveArmy.Planetary {
    public sealed partial class PlanetDevelopment {
        PlanetShipyard shipyard;
        internal bool ShipyardOpen=>shipyard?.Open==true;
        internal void UpdateShipyard(){if(!IsSurvival||IndustrialAuthority==null||spacecraft==null)return;shipyard??=new PlanetShipyard(this);shipyard.Tick();}
        internal void PrepareShipTool(){industry?.StopConstructionTools();CancelRespawnPlacement();if(PersonalInventory!=null)PersonalInventory.EquippedSlot=-1;}
    }
    /// <summary>The offline ship: created on first use, kept on the current starting design, and changed with the designer.</summary>
    internal sealed class PlanetShipyard:IDisposable {
        readonly PlanetDevelopment world;ShipDesignerScreen designer;
        internal bool Open=>designer?.Open==true;
        IndustrialWorld Data=>world.IndustrialAuthority.World;ShipAssembly Ship=>Data.Ship(1);
        internal PlanetShipyard(PlanetDevelopment world){this.world=world;}
        void Toggled(bool open){
            if(open){world.PrepareShipTool();world.CloseIndustryMenu();world.SetIndustryCursor(true);}
            else world.SetPersonalCursor(false);
        }
        (string error,string done) Fly(string code,ShipDeck deck){string error=world.RebuildOfflineShip(code,deck);return (error,Ship.blueprint.name+" is now your ship");}
        internal void CloseForOtherMenu(){designer?.Set(false);}
        internal void Tick(){
            if(Ship==null){
                var actor=Data.Actor(1);actor.pose=world.RespawnPose(world.PlayerForValidation.PreciseBodyPosition);
                var made=world.IndustrialAuthority.Execute(1,new IndustrialCommand{kind="ship-initialize",sequence=actor.lastSequence+1});
                if(made.accepted)world.IndustrialAuthority.Save();world.SurvivalNotice=made.accepted?"F6 ship designer · F8 quad and jeep test deployment":made.message;
                if(Ship==null)return;
            }
            Ship.Refit();world.ShipForValidation.SetAssembly(Ship);
            if(world.LocalPlayerDead)designer?.Set(false);
            bool may=!world.LocalPlayerDead&&!world.Paused&&world.IsFirstPerson&&!world.IndustrialDriving&&!world.PersonalMenuOpen;
            if(designer==null){
                if(!may||!UnityEngine.Application.isFocused||UnityEngine.InputSystem.Keyboard.current?.f6Key.wasPressedThisFrame!=true)return;
                designer=new ShipDesignerScreen(world.transform,()=>Ship?.blueprint,Fly,Toggled);designer.Set(true);return;
            }
            designer.Tick(may);
        }
        public void Dispose(){designer?.Dispose();designer=null;}
    }
}
