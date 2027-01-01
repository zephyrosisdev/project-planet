using System;

namespace MassiveArmy.Industrial {
    /// <summary>What a ship's fold core can do. The core opens a wormhole of its own ahead of the ship, so
    /// distance costs nothing; time, power and strain are the price. Pure C#, like ShipField.</summary>
    public sealed class ShipFold {
        /// <summary>Kilowatt seconds for one fold and the quickest a core can take them, whatever the supply.</summary>
        public const double Energy=9000,QuickestCharge=45;
        /// <summary>Seconds after a fold before the core takes charge again.</summary>
        public const float Cooldown=90;
        /// <summary>Longest a core can hold a wormhole open, in seconds.</summary>
        public const float HoldSeconds=600;
        /// <summary>Strain, 0 to 1, added by a fold and by losing power part way, and seconds to shed all of it.</summary>
        public const float StrainPerFold=.3f,StrainPerSpill=.35f,RestSeconds=900;
        /// <summary>Above the first the core is damaged and folds are hazardous; at the second it locks itself.</summary>
        public const float Damaged=.55f,Locked=.95f;
        /// <summary>Seconds of dead drives after a hazardous fold, and the most health it takes from the crew.
        /// It never takes the last of anyone's health, and never the ship.</summary>
        public const float OutageSeconds=12,CrewHarm=35,CrewFloor=10;

        public readonly int cores,powered;public readonly double spare,chargeSeconds;
        public bool Fitted=>cores>0;
        /// <summary>Why the core cannot take charge, or null.</summary>
        public readonly string fault;
        public ShipFold(ShipGrid grid,ShipPowerReport power){
            foreach(var part in grid.blueprint.parts){
                if(part.part!="fold-core"||grid.Part(part.id)!=part)continue;
                cores++;if(power.powered.Contains(part.id))powered++;
            }
            spare=Math.Max(0,power.supply-power.used);
            chargeSeconds=spare>0?Math.Max(QuickestCharge,Energy/spare):double.PositiveInfinity;
            fault=cores==0?"No fold core fitted":powered==0?"The fold core has no power":spare<=0?"No spare power to charge the fold core":null;
        }
        /// <summary>How far past its aim a strained core may drop the ship, as a share of the arrival distance.</summary>
        public static double Scatter(float strain)=>strain<Damaged?0:2+6*(Math.Min(1,strain)-Damaged)/(1-Damaged);
    }
}
