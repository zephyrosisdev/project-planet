using System;

// Demonstration designs built only from catalogue parts, through the same placement rules a
// player's designer will use. They are test subjects for the kit, not special cases.
namespace MassiveArmy.Industrial {
    public static class ShipDesigns {
        public const int StockVersion=10;
        public static readonly string[] Names={"explorer","fighter","freighter","cruiser","halo"};
        public static ShipBlueprint Create(string name){
            switch(name){case "explorer":return Explorer();case "fighter":return Fighter();case "freighter":return Freighter();case "cruiser":return Cruiser();case "halo":return Halo();}
            throw new ArgumentException("Unknown design "+name);
        }

        sealed class Builder {
            public readonly ShipGrid grid;
            public Builder(string name){grid=new ShipGrid(new ShipBlueprint{name=name});}
            public static readonly GridCell Up=new GridCell(0,1,0),Down=new GridCell(0,-1,0),Fore=new GridCell(0,0,1),Aft=new GridCell(0,0,-1),
                Starboard=new GridCell(1,0,0),Port=new GridCell(-1,0,0);
            public static int Facing(GridCell forward)=>GridTurn.Find(Up,forward);
            public void Put(string part,int x,int y,int z,int turn=0,int chambers=0){
                if(grid.Place(part,new GridCell(x,y,z),turn,false,out var error,chambers)==null)throw new InvalidOperationException(grid.blueprint.name+": "+part+" at "+x+","+y+","+z+": "+error);
            }
            /// <summary>The same part on both sides of the centreline.</summary>
            public void Pair(string part,int x,int y,int z,int turn=0,int chambers=0){
                grid.Mirrored(part,new GridCell(x,y,z),turn,out var error,chambers);
                if(error!=null)throw new InvalidOperationException(grid.blueprint.name+": "+part+" at "+x+","+y+","+z+": "+error);
            }
            public void Row(string part,int x,int y,int from,int to,int turn=0){for(int z=from;z<=to;z++)Put(part,x,y,z,turn);}
            public void Rows(string part,int x,int y,int from,int to,int turn=0){for(int z=from;z<=to;z++)Pair(part,x,y,z,turn);}
            /// <summary>Conduit along one axis at a time from one cell to another.</summary>
            public void Run(int x,int y,int z,int tx,int ty,int tz){
                while(true){
                    if(grid.Cable(new GridCell(x,y,z))==null)Put("cable",x,y,z);
                    if(x!=tx)x+=Math.Sign(tx-x);else if(y!=ty)y+=Math.Sign(ty-y);else if(z!=tz)z+=Math.Sign(tz-z);else return;
                }
            }
        }

        static ShipBlueprint Explorer(){
            var b=new Builder("Wayfarer explorer");
            int outboard=Builder.Facing(Builder.Starboard),forward=0,thrust=Builder.Facing(Builder.Port);
            // Deck.
            b.Put("cockpit",0,0,4);b.Pair("station",1,0,4);b.Put("bridge",0,0,3);b.Pair("bridge",1,0,3);b.Row("navroom",0,0,0,1);b.Put("corridor",0,0,2);
            b.Put("habitat",-1,0,2);b.Put("quarters",1,0,2);b.Put("stairs",-1,0,1);
            b.Put("stairs",-1,0,0);
            // The navigation room: the corridor's two middle cells and the two beside them.
            b.Put("navroom",1,0,0);b.Put("navroom",1,0,1);
            b.Put("engineering",0,0,-1);b.Pair("engineering",1,0,-1);
            b.Put("corridor",0,0,-2);b.Put("reactor",1,0,-2);b.Put("cargo",-1,0,-2);
            // The hatch room is the airlock chamber; open framing beside it keeps its one way forward.
            b.Put("hatch",0,0,-3);b.Pair("truss",1,0,-3);
            for(int z=-1;z<=2;z++){b.Put("garage",0,-1,z);b.Pair("garage",1,-1,z);}
            // Drives, attitude jets and wings.
            b.Pair("engine",1,0,-5);
            b.Pair("thruster",2,0,3,thrust);b.Pair("thruster",2,0,-2,thrust);
            b.Pair("wing",2,0,-1);
            // Distortion ring: a hoop round the drives, open below for the boarding ramp. Trusses carry it and
            // its power, and the radiators stand on them.
            b.Pair("truss",2,0,-3);b.Pair("truss",3,0,-3);
            b.Row("coil",0,2,-4,-4);b.Pair("coil",1,2,-4);
            b.Pair("coil-corner",3,2,-4,GridTurn.Find(Builder.Down,Builder.Fore));b.Pair("coil-corner",-3,-1,-4);
            b.Pair("radiator",2,1,-3,GridTurn.Find(Builder.Fore,Builder.Up));
            // Dorsal hull: a humped spine falling away to rounded shoulders.
            b.Put("battery",0,1,-2);b.Put("battery",0,1,-1);b.Row("shaft",0,1,0,1);// The riser turns to the port aft corner, clear of the navigation table.
            b.Put("cable",0,0,0,Builder.Facing(Builder.Aft));b.Put("cable",0,1,0,Builder.Facing(Builder.Aft));b.Run(0,0,0,0,1,1);b.Put("bow-crest",0,1,2,forward);b.Put("slope",0,1,-3,Builder.Facing(Builder.Aft));
            b.Rows("round",1,1,-2,1,outboard);
            b.Pair("bow-shoulder",1,1,2,forward);b.Pair("slope",1,1,-3,Builder.Facing(Builder.Aft));
            // The fold core sits aft on the spine over its own conduit, framed by twin fins and the ring behind it.
            b.Put("fold-core",-1,2,-2);b.Pair("fin",3,1,-3);b.Put("antenna",0,2,1);
            // Bow cheeks and ventral gear.
            b.Put("panorama",-1,0,5);
            b.Pair("gear",2,-1,2);b.Pair("gear",1,-1,-3);
            int belly=GridTurn.Find(Builder.Down,Builder.Starboard);
            b.Put("armour",0,-1,-2);b.Pair("round",1,-1,-2,belly);b.Rows("round",2,-1,-1,0,belly);
            // Lift jets fore and aft of the balance point. The front pair is fed through the bay walls.
            b.Pair("lift",2,-1,1);b.Pair("lift",2,-1,-3);
            // Power: one trunk down the keel with spurs to each drive.
            b.Run(0,0,-3,0,0,4);b.Run(0,0,-3,3,0,-3);b.Run(0,0,-3,-3,0,-3);
            b.Run(0,0,-2,1,0,-2);b.Run(0,0,-2,-1,0,-2);
            b.Run(0,0,2,1,0,2);b.Run(0,0,2,-1,0,2);
            b.Run(0,0,3,1,0,4);b.Run(0,0,3,-1,0,4);
            // Outboard feeds to the front gear, which takes power from above.
            b.Run(1,0,2,2,0,2);b.Run(-1,0,2,-2,0,2);
            b.Run(1,0,2,1,-1,1);b.Run(-1,0,2,-1,-1,1);
            return b.grid.blueprint;
        }

        static ShipBlueprint Fighter(){
            var b=new Builder("Needle fighter");
            b.Put("cockpit",0,0,1);b.Put("airlock",0,0,0);b.Put("reactor",0,0,-1);
            b.Put("canopy",0,0,2);
            b.Pair("truss",1,0,-1);b.Pair("engine",1,0,-3,0,2);
            b.Pair("slope",1,0,0,Builder.Facing(Builder.Starboard));b.Pair("wing",2,0,-3);
            b.Pair("thruster",1,0,1,Builder.Facing(Builder.Port));
            b.Put("round",0,1,0);b.Put("slope",0,1,1);b.Put("fin",0,1,-2);b.Put("armour",0,0,-2);
            b.Put("gear",0,-1,0);
            b.Run(0,0,-1,1,0,-1);b.Run(0,0,-1,-1,0,-1);b.Run(0,0,-1,0,0,1);
            
            return b.grid.blueprint;
        }

        static ShipBlueprint Freighter(){
            var b=new Builder("Atlas freighter");
            int outboard=Builder.Facing(Builder.Starboard),aft=Builder.Facing(Builder.Aft),keelFore=GridTurn.Find(Builder.Down,Builder.Fore);
            // Offset command tower on the port side of a truss spine, faired into a hull of its own.
            b.Row("truss",0,0,-7,5);
            b.Put("airlock",-1,0,4);b.Put("corridor",-1,1,4);b.Put("shaft",-1,0,5);b.Put("shaft",-1,1,5);
            b.Put("cockpit",-1,1,6);b.Put("quarters",-2,1,4);b.Put("habitat",-2,1,5);
            b.Put("canopy",-1,1,7);b.Put("slope-long",-2,1,6);b.Put("round",-1,1,3,aft);b.Put("round",-2,1,3,aft);
            b.Put("slope-long",-1,0,6,keelFore);for(int z=4;z<=5;z++)b.Put("round",-2,0,z,GridTurn.Find(Builder.Down,Builder.Port));
            // Engine house: rounded shoulders over the reactors.
            b.Put("reactor",0,1,-7);b.Put("reactor",0,0,-8);b.Put("engineering",0,1,-6);
            b.Rows("round",1,1,-7,-6,outboard);b.Pair("round-corner",1,1,-8,outboard);b.Put("round",0,1,-8,aft);
            // Cargo hangs along the spine, lopsided at the front to clear the tower.
            foreach(int z in new[]{-5,-3,-1,1}){b.Pair("container",1,0,z);b.Pair("container",2,0,z);b.Put("container",1,1,z);if(z<1)b.Put("container",-1,1,z);}
            b.Pair("engine-heavy",1,-1,-11);
            b.Put("truss",0,-1,-8);b.Put("truss",0,-1,-7);b.Pair("truss",1,0,-8);
            b.Put("nose",0,0,6);b.Put("antenna",-1,2,4);b.Put("sensor",-1,2,5);b.Put("docking",1,0,5,outboard);
            b.Pair("thruster",1,0,-7,Builder.Facing(Builder.Port));b.Put("thruster",1,0,4,Builder.Facing(Builder.Port));
            b.Pair("solar",2,1,-7);
            b.Run(0,0,-8,0,0,5);b.Run(0,0,-7,0,1,-7);b.Run(0,0,-8,0,-1,-8);b.Run(0,-1,-8,0,-1,-8);
            b.Run(0,0,4,-1,0,4);b.Run(-1,0,4,-1,1,4);b.Run(-1,1,4,-1,1,6);b.Run(0,0,-8,1,0,-8);b.Run(0,0,-8,-1,0,-8);
            return b.grid.blueprint;
        }

        static ShipBlueprint Cruiser(){
            var b=new Builder("Bastion cruiser");
            int outboard=Builder.Facing(Builder.Starboard);
            b.Row("corridor",0,0,-6,4);b.Put("airlock",0,0,5);b.Put("cockpit",0,0,6);
            b.Pair("armour",1,0,-6);b.Rows("engineering",1,0,-5,-4);b.Rows("armour",1,0,-3,-2);b.Rows("quarters",1,0,-1,0);b.Rows("cargo",1,0,1,3);
            b.Put("reactor",0,0,-7);b.Pair("reactor",1,0,-7);
            // An arrowhead in three steps, each edged like a knife: a slope above meets its reflection below.
            int keel=GridTurn.Find(Builder.Down,Builder.Starboard),keelAft=GridTurn.Find(Builder.Down,Builder.Aft),keelFore=GridTurn.Find(Builder.Down,Builder.Fore),aft=Builder.Facing(Builder.Aft);
            b.Rows("slope",1,0,4,6,outboard);b.Pair("corner",1,0,7);b.Rows("slope",1,-1,3,6,keel);b.Pair("corner-in",1,-1,2,keel);b.Pair("corner",1,-1,7,keel);
            b.Rows("slope",2,0,-2,1,outboard);b.Pair("corner",2,0,2);b.Rows("slope",2,-1,-2,1,keel);b.Pair("corner",2,-1,2,keel);
            // The last step runs on past the stern as cheeks round the main drives.
            b.Rows("armour",2,0,-8,-5);b.Pair("cargo",2,0,-4);b.Pair("corner-in",2,0,-3);b.Rows("armour",2,-1,-8,-4);b.Pair("corner-in",2,-1,-3,keel);
            b.Rows("slope",3,0,-10,-4,outboard);b.Pair("corner",3,0,-3);b.Pair("corner",3,0,-11,outboard);
            b.Rows("slope",3,-1,-10,-4,keel);b.Pair("corner",3,-1,-3,keel);b.Pair("corner",3,-1,-11,keelAft);
            // Belly, and a chisel prow in line with the flanks.
            b.Row("armour",0,-1,-8,6);b.Rows("armour",1,-1,-8,1);b.Put("armour",0,0,7);b.Put("armour",0,-1,7);b.Put("prow",0,0,8);b.Put("prow",0,-1,8,keelFore);
            // Citadel: sloped sides closing on a glazed command deck.
            b.Put("reactor",0,1,-6);b.Row("engineering",0,1,-5,-4);b.Put("shaft",0,1,-3);b.Put("bridge",0,1,-2);b.Put("cockpit",0,1,-1);b.Put("canopy",0,1,0);
            b.Rows("slope",1,1,-6,-1,outboard);b.Pair("corner",1,1,0);
            b.Put("fin",0,2,-6);b.Put("antenna",0,2,-3);b.Put("sensor",0,2,-2);b.Pair("fin",2,-2,-7,keelFore);
            b.Pair("turret",2,1,-4);b.Pair("turret",1,1,1);b.Put("shield",0,1,3);
            // Stern: the deck falls away over the drives, with the cruise engine between them.
            b.Put("truss",0,1,-7);b.Pair("engineering",1,1,-7);b.Pair("slope",1,1,-8,aft);b.Pair("slope",2,1,-8,aft);
            b.Pair("fusion",1,-1,-12);b.Put("engine",0,1,-9);b.Pair("truss",1,0,-8);b.Put("armour",0,0,-8);
            b.Pair("thruster",2,1,-7,Builder.Facing(Builder.Port));b.Pair("thruster",2,0,3,Builder.Facing(Builder.Port));
            b.Run(0,0,-4,2,0,-4);b.Run(0,0,-4,-2,0,-4);b.Run(0,1,-7,1,1,-7);b.Run(0,1,-7,-1,1,-7);
            b.Run(0,0,-7,0,0,6);b.Run(0,0,-7,1,0,-7);b.Run(0,0,-7,-1,0,-7);b.Run(0,0,-7,0,1,-7);b.Run(1,0,-7,1,0,-8);b.Run(-1,0,-7,-1,0,-8);
            b.Run(0,0,-5,1,0,-5);b.Run(0,0,-5,-1,0,-5);b.Run(0,0,-3,0,1,-3);b.Run(0,1,-3,0,1,-1);
            b.Run(0,0,1,1,0,1);b.Run(0,0,1,-1,0,1);b.Run(0,0,3,1,0,3);b.Run(0,0,3,-1,0,3);
            return b.grid.blueprint;
        }

        /// <summary>A habitat ring on four spokes: no conventional aerospace shape at all.</summary>
        static ShipBlueprint Halo(){
            var b=new Builder("Halo explorer");
            const int radius=7;int px=radius,pz=0;
            // Walk one quadrant in single axis steps and reflect it into the other three.
            while(px>=0){
                foreach(var point in new[]{new GridCell(px,0,pz),new GridCell(-px,0,pz),new GridCell(px,0,-pz),new GridCell(-px,0,-pz)})
                    if(b.grid.Solid(point)==null){b.Put((point.x+point.z)%3==0?"habitat":"corridor",point.x,0,point.z);b.Put("cable",point.x,0,point.z);}
                if(px==0&&pz==radius)break;
                if(pz<radius&&Math.Abs(Math.Sqrt(px*px+(pz+1)*(pz+1))-radius)<=Math.Abs(Math.Sqrt((px-1)*(px-1)+pz*pz)-radius))pz++;else px--;
            }
            for(int i=1;i<radius;i++){
                b.Put(i==radius-1?"airlock":i==1?"reactor":"corridor",0,0,i);
                if(i>1)b.Put("corridor",0,0,-i);
                b.Pair("corridor",i,0,0);
            }
            b.Put("engineering",0,0,0);b.Put("reactor",0,0,-1);b.Put("bridge",0,1,0);b.Put("dome",0,2,0);
            b.Put("shaft",0,-1,0);b.Put("sensor",0,-2,0,GridTurn.Find(Builder.Down,Builder.Fore));
            b.Put("cockpit",0,0,radius+1);
            b.Pair("ion",2,0,-radius-1);b.Put("engine",0,0,-radius-2,0,3);
            b.Pair("radiator",radius+1,0,-1,Builder.Facing(Builder.Starboard));
            b.Pair("thruster",radius+1,0,2,Builder.Facing(Builder.Port));
            b.Put("antenna",0,1,radius);b.Put("antenna",0,1,-radius);
            // Power runs out along the spokes and round the rim.
            b.Run(0,0,-radius,0,0,radius+1);b.Run(-radius,0,0,radius,0,0);b.Run(0,0,0,0,1,0);b.Run(0,0,0,0,-1,0);
            b.Run(0,0,-radius,2,0,-radius);b.Run(0,0,-radius,-2,0,-radius);
            b.Run(radius,0,0,radius,0,2);b.Run(-radius,0,0,-radius,0,2);
            return b.grid.blueprint;
        }
    }
}
