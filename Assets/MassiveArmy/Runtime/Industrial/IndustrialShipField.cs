using System;

namespace MassiveArmy.Industrial {
    /// <summary>The warp bubble a ship's distortion coils can make, in ship-local metres. Every powered
    /// segment widens the bubble, which is centred on the coils, and the whole ship has to fit inside.
    /// Pure C#, so the server, the client and the future designer answer from one rule.</summary>
    public sealed class ShipField {
        /// <summary>Bubble radius gained per powered straight segment; a corner counts twice.</summary>
        public const double RadiusPerSegment=3;
        /// <summary>Charge, in kilowatt seconds, each segment holds, and the quickest a ring can fill.</summary>
        public const double EnergyPerSegment=12,QuickestCharge=3;
        /// <summary>Segments fitted and segments with power.</summary>
        public readonly int segments,powered;
        public readonly double x,y,z,radius;
        /// <summary>Distance from the bubble's centre to the farthest corner of the ship, and that corner's part.</summary>
        public readonly double reach;public readonly int farthest;
        /// <summary>Kilowatts left over to charge the ring, and how long a full charge takes with them.</summary>
        public readonly double spare,chargeSeconds;
        public bool Fitted=>segments>0;
        public bool Encloses=>radius>=reach;
        /// <summary>Why this ship cannot warp, or null when it can once charged.</summary>
        public readonly string fault;

        public static int Segments(string part)=>part=="coil"?1:part=="coil-corner"?2:0;

        public ShipField(ShipGrid grid,ShipPowerReport power){
            foreach(var part in grid.blueprint.parts){
                int size=Segments(part.part);if(size==0||grid.Part(part.id)!=part)continue;
                segments+=size;if(!power.powered.Contains(part.id))continue;
                powered+=size;int cells=0;double cx=0,cy=0,cz=0;
                foreach(var cell in ShipGrid.Cells(part)){var at=ShipDeck.Centre(cell);cx+=at.x;cy+=at.y;cz+=at.z;cells++;}
                x+=cx/cells*size;y+=cy/cells*size;z+=cz/cells*size;
            }
            if(powered>0){x/=powered;y/=powered;z/=powered;}
            radius=powered*RadiusPerSegment;farthest=-1;
            foreach(var part in grid.blueprint.parts){
                if(powered==0||grid.Part(part.id)!=part||ShipParts.Find(part.part).kind==ShipPartKind.Cable)continue;
                foreach(var cell in ShipGrid.Cells(part)){
                    var at=ShipDeck.Centre(cell);double dx=Math.Abs(at.x-x)+1.5,dy=Math.Abs(at.y-y)+1.5,dz=Math.Abs(at.z-z)+1.5,distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                    if(distance>reach){reach=distance;farthest=part.id;}
                }
            }
            spare=Math.Max(0,power.supply-power.used);
            chargeSeconds=spare>0?Math.Max(QuickestCharge,powered*EnergyPerSegment/spare):double.PositiveInfinity;
            fault=segments==0?"No distortion ring fitted":powered==0?"The distortion ring has no power":
                !Encloses?ShipParts.Find(grid.Part(farthest).part).title+" sticks "+Math.Ceiling(reach-radius).ToString("0")+" m out of the warp bubble":
                spare<=0?"No spare power to charge the distortion ring":null;
        }
    }
}
