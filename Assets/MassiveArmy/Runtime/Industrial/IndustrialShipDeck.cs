using System;
using System.Collections.Generic;

// What a flyable grid ship is to walk in: where the decks, walls, hatch, ramp and seats are,
// in ship-local metres. Pure C#, so the server, the client and the checks collide against one shape.
namespace MassiveArmy.Industrial {
    /// <summary>An axis-aligned solid. Rooms only turn in right angles, so none needs rotating.</summary>
    public readonly struct ShipSolid {
        public readonly double x,y,z,sx,sy,sz;
        public ShipSolid(double x,double y,double z,double sx,double sy,double sz){this.x=x;this.y=y;this.z=z;this.sx=sx;this.sy=sy;this.sz=sz;}
    }

    /// <summary>The hatches and boarding ramp. The socketed ship's fixed values and the grid ship's
    /// share this shape, so boarding, pressure and EVA have one set of rules.</summary>
    public sealed class ShipAccess {
        public double hatchZ,innerZ,halfOpening,doorHeight,topY,topZ,footZ,rampHalf,footY;
        /// <summary>A grid ship's doors: rear hatch, inner airlock, bay door, stair door.</summary>
        public ShipDoor[] doors;
        public bool hasInner;
        public static readonly ShipAccess Socketed=new ShipAccess{hatchZ=-38.25,innerZ=-31,hasInner=true,halfOpening=6,doorHeight=8,topY=-4,topZ=-38,footZ=-52,rampHalf=6,footY=-8};
        public int Doors=>doors?.Length??(hasInner?2:1);
        public ShipDoor Door(int i)=>doors!=null?doors[i]:new ShipDoor{z=i==0?hatchZ:innerZ,bottom=topY,half=halfOpening,height=doorHeight};
        /// <summary>Where a door answers the interact key: outside control, inside control, doorway.</summary>
        public FramePose[] Controls(int door){
            var d=Door(door);
            if(ReferenceEquals(this,Socketed))return new[]{ShipModules.P(-6.55,-2.55,d.z-(door==0?1.2:.4)),ShipModules.P(-6.55,-2.55,d.z+.4),ShipModules.P(0,.5,d.z)};
            // A wide door carries its controls just inside the opening, a narrow one beside it.
            double side=d.half>2?d.x-d.half+.15:d.x-d.half-.15;
            return new[]{ShipModules.P(side,d.bottom+1.3,d.z-.35),ShipModules.P(side,d.bottom+1.3,d.z+.35),ShipModules.P(d.x,d.bottom+1.2,d.z)};
        }
    }

    public sealed class ShipDoor {public string name="HATCH";public double x,z,bottom,half,height;}

    public sealed class ShipDeck {
        /// <summary>Whether a point in ship space is within a couple of metres of the ship's outline.</summary>
        public bool Surrounds(double x,double y,double z)=>x>minX-2&&x<maxX+2&&y>minY-5&&y<maxY+2&&z>minZ-2&&z<maxZ+2;
        /// <summary>Height of the main deck's cell centres. It rests the landing gear on the ground
        /// with the ship origin at its usual 8 m clearance.</summary>
        public const double OriginY=-3.5,FloorY=OriginY-1.25;
        public readonly ShipGrid grid;public readonly ShipPowerReport power;
        /// <summary>What the distortion ring can do: the warp bubble, and why it cannot form.</summary>
        public readonly ShipField field;
        public readonly ShipFold fold;
        /// <summary>Deck, walls, ceilings and furniture, one list per room cell.</summary>
        public readonly List<List<ShipSolid>> rooms=new List<List<ShipSolid>>();
        /// <summary>Rough bodies of the hull and machinery, for walkers outside.</summary>
        public readonly List<ShipSolid> exterior=new List<ShipSolid>();
        public readonly ShipAccess access;
        public readonly ShipModuleRecord cockpit;
        public readonly FramePose seatFeet,seatBack,eye,pilotExit,navigationTable,hold;
        public readonly bool hasNavigationTable;
        /// <summary>The open-fronted vehicle bay under the main deck. It is never pressurized.</summary>
        public readonly bool hasBay;
        public readonly double bayMinX,bayMaxX,bayFloor,bayCeiling,bayAft,bayFront;
        /// <summary>The port edge of the space a vehicle may use: the stair ramp stands left of it.</summary>
        public readonly double vehicleMinX;
        /// <summary>The ramp from the bay up to the main deck.</summary>
        public readonly bool hasStairs;
        public readonly double stairX,stairTopZ,stairFootZ,stairTopY;
        public const double StairRise=3,StairRun=6.5,StairHalf=.9;
        public readonly List<FramePose> berths=new List<FramePose>();
        public readonly double minX,minY,minZ,maxX,maxY,maxZ;
        public readonly double mass;

        public ShipDeck(ShipBlueprint blueprint){
            grid=new ShipGrid(blueprint);power=grid.Power();mass=grid.Mass();field=new ShipField(grid,power);fold=new ShipFold(grid,power);
            minX=minY=minZ=double.MaxValue;maxX=maxY=maxZ=double.MinValue;
            ShipPart pilot=null,hatch=null,table=null,chart=null,cargo=null,stairs=null;
            foreach(var part in blueprint.parts){
                if(grid.Part(part.id)!=part)continue;
                var spec=ShipParts.Find(part.part);
                if(spec.kind==ShipPartKind.Cable)continue;
                if(spec.kind!=ShipPartKind.Room){Exterior(part,spec);continue;}
                var centre=Centre(part.cell);
                minX=Math.Min(minX,centre.x-1.5);maxX=Math.Max(maxX,centre.x+1.5);
                minY=Math.Min(minY,centre.y-1.5);maxY=Math.Max(maxY,centre.y+1.5);
                minZ=Math.Min(minZ,centre.z-1.5);maxZ=Math.Max(maxZ,centre.z+1.5);
                Room(part);
                if(part.part=="garage"){
                    if(!hasBay){hasBay=true;bayMinX=bayAft=double.MaxValue;bayMaxX=bayFront=double.MinValue;bayFloor=centre.y-1.25;bayCeiling=centre.y+1.5;}
                    bayMinX=Math.Min(bayMinX,centre.x-1.25);bayMaxX=Math.Max(bayMaxX,centre.x+1.25);bayAft=Math.Min(bayAft,centre.z-1.25);bayFront=Math.Max(bayFront,centre.z+1.5);
                }
                if(part.part=="cockpit"&&pilot==null)pilot=part;
                if(part.part=="hatch"&&hatch==null)hatch=part;
                if(part.part=="cargo"&&cargo==null)cargo=part;
                if(part.part=="stairs"&&(stairs==null||part.cell.z<stairs.cell.z))stairs=part;
                if(part.part=="bridge"&&(table==null||part.cell.x<table.cell.x))table=part;
                if(part.part=="navroom"&&chart==null)chart=part;
            }
            if(minX>maxX){minX=minY=minZ=maxX=maxY=maxZ=0;}

            access=new ShipAccess{halfOpening=1.2,doorHeight=2.3,topY=FloorY,rampHalf=1.2,footY=-8,hatchZ=1e9,topZ=1e9,footZ=1e9};
            if(hatch!=null){
                access.hatchZ=Centre(hatch.cell).z-1.5;access.topZ=access.hatchZ+.1;access.footZ=access.hatchZ-7.5;
                // The hatch frame faces aft; its sill sits on that cell's own deck.
                access.topY=Centre(hatch.cell).y-1.25;
                hold=Feet(Centre(hatch.cell),0,.8);
            }

            // The inner airlock door stands where the hatch room opens forward, if that is a doorway.
            if(hatch!=null){
                var ahead=GridTurn.Apply(hatch.turn,hatch.mirror,new GridCell(0,0,1));
                if(ahead.z==1&&grid.Face(hatch,hatch.cell,ahead)==ShipFace.Doorway){access.hasInner=true;access.innerZ=Centre(hatch.cell).z+1.5;}
            }
            vehicleMinX=bayMinX;
            if(stairs!=null&&hasBay){
                var at=Centre(stairs.cell);hasStairs=true;stairX=at.x;stairTopZ=at.z-1.5;stairFootZ=stairTopZ+StairRun;stairTopY=at.y-1.25;vehicleMinX=stairX+StairHalf+.1;
            }
            if(hatch!=null){
                var list=new List<ShipDoor>{new ShipDoor{name="REAR HATCH",z=access.hatchZ,bottom=access.topY,half=access.halfOpening,height=access.doorHeight}};
                if(access.hasInner){
                    list.Add(new ShipDoor{name="INNER AIRLOCK",z=access.innerZ,bottom=access.topY,half=.8,height=2.16});
                    if(hasBay){
                        list.Add(new ShipDoor{name="BAY DOOR",x=(bayMinX+bayMaxX)*.5,z=bayFront,bottom=bayFloor,half=(bayMaxX-bayMinX)*.5,height=bayCeiling-bayFloor});
                        if(hasStairs)list.Add(new ShipDoor{name="STAIR DOOR",x=stairX,z=stairTopZ,bottom=stairTopY,half=.8,height=2.16});
                    }
                }
                access.doors=list.ToArray();
            }
            if(pilot!=null){
                var at=Centre(pilot.cell);float yaw=Yaw(pilot.turn);
                cockpit=new ShipModuleRecord{id=-1,definition="cockpit",pose=ShipModules.P(at.x,at.y,at.z,yaw),powered=power.powered.Contains(pilot.id)};
                seatFeet=Local(pilot,0,-1.2,-.1,yaw);
                seatBack=Local(pilot,0,-.35,-.4,yaw);
                eye=Local(pilot,0,.2,-.2,yaw);
                pilotExit=Local(pilot,0,-1.2,-1.05,yaw);
            }
            if(chart!=null){
                // A navigation room holds the table in the middle of however many cells it was built from.
                double x=0,y=0,z=0;int cells=0;var first=Centre(chart.cell);
                foreach(var part in blueprint.parts)if(part.part=="navroom"&&grid.Part(part.id)==part){var c=Centre(part.cell);if(Math.Abs(c.y-first.y)>.1||Math.Abs(c.x-first.x)>3.1||Math.Abs(c.z-first.z)>3.1)continue;x+=c.x;y+=c.y;z+=c.z;cells++;}
                navigationTable=ShipModules.P(x/cells,y/cells-.25,z/cells);hasNavigationTable=true;Furnish(navigationTable);
            } else if(table!=null){var at=Centre(table.cell);navigationTable=ShipModules.P(at.x,at.y-.25,at.z);hasNavigationTable=true;Furnish(navigationTable);}

            // Passengers stand in the living spaces first, then anywhere with floor to spare.
            foreach(var kinds in new[]{new[]{"quarters","habitat"},new[]{"navroom","cargo","corridor"}})
                foreach(var part in blueprint.parts)if(grid.Part(part.id)==part&&Array.IndexOf(kinds,part.part)>=0){
                    var at=Centre(part.cell);
                    for(int side=-1;side<=1&&berths.Count<SurvivalShipAuthority.PassengerCapacity;side+=2)berths.Add(Local(part,.1+side*.35,-1.2,.2,Yaw(part.turn)));
                }
        }

        static FramePose Feet(FramePose centre,double x,double z)=>ShipModules.P(centre.x+x,centre.y-1.2,centre.z+z);
        /// <summary>The grid cell holding a point in the ship's frame.</summary>
        public static GridCell CellAt(double x,double y,double z)=>new GridCell((int)Math.Round(x/3),(int)Math.Round((y+3.5)/3),(int)Math.Round(z/3));
        public static FramePose Centre(GridCell cell)=>ShipModules.P(cell.x*ShipBlueprint.CellSize,OriginY+cell.y*ShipBlueprint.CellSize,cell.z*ShipBlueprint.CellSize);
        static float Yaw(int turn){var forward=GridTurn.Forward(turn);return (float)(Math.Atan2(forward.x,forward.z)*180/Math.PI);}
        static void Offset(ShipPart part,double x,double y,double z,out double ox,out double oy,out double oz){
            var right=GridTurn.Right(part.turn);var up=GridTurn.Up(part.turn);var forward=GridTurn.Forward(part.turn);if(part.mirror)x=-x;
            ox=right.x*x+up.x*y+forward.x*z;oy=right.y*x+up.y*y+forward.y*z;oz=right.z*x+up.z*y+forward.z*z;
        }
        static FramePose Local(ShipPart part,double x,double y,double z,float yaw){
            var centre=Centre(part.cell);Offset(part,x,y,z,out var ox,out var oy,out var oz);return ShipModules.P(centre.x+ox,centre.y+oy,centre.z+oz,yaw);
        }
        void Furnish(FramePose top){
            rooms.Add(new List<ShipSolid>{new ShipSolid(top.x,top.y-.07,top.z,1.3,.14,1.3),new ShipSolid(top.x,top.y-.57,top.z,.4,.86,.4)});
        }

        void Exterior(ShipPart part,ShipPartSpec spec){
            if(spec.id=="canopy"||spec.id=="gear")return;
            foreach(var cell in ShipGrid.Cells(part)){
                if(ShipField.Segments(spec.id)>0){var c=Centre(cell);exterior.Add(new ShipSolid(c.x,c.y,c.z,1.9,1.9,1.9));continue;}
                var at=Centre(cell);double wide=spec.id=="wing"||spec.id=="solar"?3:2.6,tall=spec.id=="wing"||spec.id=="solar"||spec.id=="radiator"?.3:2.6;
                exterior.Add(new ShipSolid(at.x,at.y,at.z,wide,tall,wide));
            }
        }

        void Room(ShipPart part){
            var solids=new List<ShipSolid>();rooms.Add(solids);var centre=Centre(part.cell);
            // Offsets below are in the room's own axes and turn with it.
            void Box(double x,double y,double z,double sx,double sy,double sz){
                Offset(part,x,y,z,out var ox,out var oy,out var oz);Offset(part,sx,sy,sz,out var wx,out var wy,out var wz);
                solids.Add(new ShipSolid(centre.x+ox,centre.y+oy,centre.z+oz,Math.Abs(wx),Math.Abs(wy),Math.Abs(wz)));
            }
            // A slab against one face of the cell: across and height within it, then its depth band.
            void Face(GridCell d,double across,double width,double bottom,double top,double near){
                double depth=1.5-near,middle=near+depth*.5,y=centre.y+(bottom+top)*.5;
                if(d.x!=0)solids.Add(new ShipSolid(centre.x+d.x*middle,y,centre.z+across,depth,top-bottom,width));
                else solids.Add(new ShipSolid(centre.x+across,y,centre.z+d.z*middle,width,top-bottom,depth));
            }
            var aft=GridTurn.Apply(part.turn,part.mirror,new GridCell(0,0,-1));
            foreach(var direction in ShipParts.Faces){
                var state=grid.Face(part,part.cell,direction);
                if(direction.y!=0){
                    // The vehicle bay borrows the deck above as its ceiling, for the headroom a jeep needs.
                    if(state!=ShipFace.Open&&!(part.part=="garage"&&direction.y>0&&state==ShipFace.Covered))solids.Add(new ShipSolid(centre.x,centre.y+direction.y*1.375,centre.z,3,.25,3));
                    continue;
                }
                if(part.part=="garage"&&state==ShipFace.Exposed&&direction.Equals(-aft)){
                    // The mouth: no wall, and a lip so a walker has floor to step off.
                    solids.Add(new ShipSolid(centre.x,centre.y-1.375,centre.z+2,3,.25,1));
                } else if(part.part=="hatch"&&state==ShipFace.Exposed&&direction.Equals(aft)){
                    foreach(int side in new[]{-1,1})Face(direction,side*1.35,.3,-1.5,1.5,1.3);
                    Face(direction,0,2.4,1.05,1.5,1.3);
                } else if(state==ShipFace.Doorway){
                    foreach(int side in new[]{-1,1})Face(direction,side*1.15,.7,-1.5,1.5,1.32);
                    Face(direction,0,1.6,.91,1.5,1.32);
                } else if(state!=ShipFace.Open)Face(direction,0,3,-1.5,1.5,1.24);
                // The panoramic nose is for looking out of, not walking into.
                else if(grid.Solid(part.cell+direction)?.part=="panorama")Face(direction,0,3,-1.5,1.5,1.36);
            }
            const double floor=-1.25;
            switch(part.part){
                case "cockpit":
                    Box(0,floor+.3,-.1,.66,.6,.66);Box(0,floor+1.02,-.44,.66,.9,.14);Box(0,floor+.42,.92,1.7,.84,.4);
                    // The glazed nose ahead is for looking through, not walking into.
                    Box(0,0,1.36,3,3,.2);break;
                case "bridge":foreach(int s in new[]{-1,1})Box(s*1.02,floor+.45,-1.02,.34,.9,.34);break;
                case "station":Box(0,floor+.45,.9,1.9,.9,.45);break;
                case "habitat":Box(-1,floor+.2,-.98,.42,.4,.42);Box(1.02,floor+.4,1.02,.4,.8,.4);break;
                case "quarters":Box(-.98,floor+.85,0,.5,1.7,2);Box(1.06,floor+.9,-1.02,.36,1.8,.36);break;
                case "engineering":Box(-1.02,floor+.75,-1.02,.4,1.5,.4);Box(1.02,floor+.75,-1.02,.4,1.5,.4);Box(1.02,floor+.75,1.02,.4,1.5,.4);break;
                case "reactor":Box(0,0,0,1,2.5,1);break;
                case "cargo":Box(-.95,floor+.31,-.95,.62,.62,.62);Box(-.95,floor+.84,-.95,.44,.44,.44);Box(.98,floor+.28,.98,.56,.56,.56);break;
                case "airlock":foreach(int s in new[]{-1,1}){Box(s*1.04,floor+.9,-1.04,.32,1.8,.32);Box(s*1.04,floor+1.2,1.04,.3,.5,.3);}break;
            }
        }

        /// <summary>The room at a point, or null. The padding widens or narrows the test.</summary>
        public ShipPart RoomAt(double x,double y,double z,double padding=0){
            double reach=Math.Max(0,padding);
            for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)for(int k=-1;k<=1;k++){
                if(reach==0&&(i|j|k)!=0)continue;
                var cell=new GridCell((int)Math.Floor((x+i*reach)/3+.5),(int)Math.Floor((y+j*reach-OriginY)/3+.5),(int)Math.Floor((z+k*reach)/3+.5));
                var part=grid.Solid(cell);
                if(part!=null&&ShipParts.Find(part.part).kind==ShipPartKind.Room)return part;
            }
            return null;
        }

        /// <summary>Whether air is held at a point. The airlock chamber, the cabin and the bay with its
        /// stairs are three spaces; an open door joins two, and the hatch or bay door vents one.</summary>
        public bool Pressurized(double x,double y,double z,bool rear,bool inner,bool bay,bool stair){
            var room=RoomAt(x,y,z);if(room==null)return false;
            int doors=access.Doors;
            bool lower=hasBay&&(room.part=="stairs"||room.part=="garage"&&y<bayCeiling);
            int zone=lower?2:access.hasInner&&z<access.innerZ?0:1;
            var vented=new[]{rear,false,hasBay&&(doors<3||bay)};
            bool chamberJoined=!access.hasInner||inner,lowerJoined=hasStairs&&(doors<4||stair);
            for(int pass=0;pass<2;pass++){
                if(chamberJoined)vented[0]=vented[1]=vented[0]||vented[1];
                if(lowerJoined)vented[1]=vented[2]=vented[1]||vented[2];
            }
            return !vented[zone];
        }

        /// <summary>Newtons of powered thrust pushing the ship forward.</summary>
        public double ForwardThrust=>power.thrust[4];
        static double reference;
        /// <summary>Extra upward acceleration from lift jets, on the scale of ThrustScale.</summary>
        public double LiftScale{get{_=ThrustScale;return power.thrust[2]/Math.Max(1000,mass)/reference;}}
        /// <summary>Forward acceleration against the starting explorer's, which flies as the old ship did.</summary>
        public double ThrustScale{get{
            if(reference==0){var grid=new ShipGrid(ShipDesigns.Create("explorer"));reference=grid.Power().thrust[4]/grid.Mass();}
            return ForwardThrust/Math.Max(1000,mass)/reference;
        }}
    }
}
