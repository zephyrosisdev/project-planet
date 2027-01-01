using System;
using System.Collections.Generic;

// Free-form ship construction on a 3 m grid. Pure C# so the server, the designer and the
// headless checks share one set of rules. Meshes live in ShipGridMesh; nothing here draws.
namespace MassiveArmy.Industrial {
    public enum ShipPartKind {Room,Hull,System,Cable}
    /// <summary>What lies across one face of an occupied cell. The order matches the mesh catalogue.</summary>
    public enum ShipFace {Always=0,Exposed=1,Covered=2,Open=3,Doorway=4,Linked=5,Unlinked=6}

    [Serializable] public struct GridCell : IEquatable<GridCell> {
        public int x,y,z;
        public GridCell(int x,int y,int z){this.x=x;this.y=y;this.z=z;}
        public static GridCell operator +(GridCell a,GridCell b)=>new GridCell(a.x+b.x,a.y+b.y,a.z+b.z);
        public static GridCell operator -(GridCell a)=>new GridCell(-a.x,-a.y,-a.z);
        public bool Equals(GridCell o)=>x==o.x&&y==o.y&&z==o.z;
        public override bool Equals(object o)=>o is GridCell c&&Equals(c);
        public override int GetHashCode()=>unchecked((x*73856093)^(y*19349663)^(z*83492791));
        public override string ToString()=>x+","+y+","+z;
    }

    /// <summary>The 24 right-angle orientations. Turn 0-3 is yaw with the part upright.</summary>
    public static class GridTurn {
        public const int Count=24;
        static readonly GridCell[][] axes=Make();
        static GridCell[][] Make(){
            var list=new List<GridCell[]>();
            var forwards=new[]{new GridCell(0,0,1),new GridCell(1,0,0),new GridCell(0,0,-1),new GridCell(-1,0,0),new GridCell(0,1,0),new GridCell(0,-1,0)};
            var ups=new[]{new GridCell(0,1,0),new GridCell(0,-1,0),new GridCell(1,0,0),new GridCell(-1,0,0),new GridCell(0,0,1),new GridCell(0,0,-1)};
            foreach(var up in ups)foreach(var forward in forwards){
                if(up.x*forward.x+up.y*forward.y+up.z*forward.z!=0)continue;
                var right=new GridCell(up.y*forward.z-up.z*forward.y,up.z*forward.x-up.x*forward.z,up.x*forward.y-up.y*forward.x);
                list.Add(new[]{right,up,forward});
            }
            return list.ToArray();
        }
        /// <summary>Right, up and forward of an orientation.</summary>
        public static GridCell Right(int turn)=>axes[turn][0];
        public static GridCell Up(int turn)=>axes[turn][1];
        public static GridCell Forward(int turn)=>axes[turn][2];
        public static GridCell Apply(int turn,bool mirror,GridCell local){
            var a=axes[turn];int x=mirror?-local.x:local.x;
            return new GridCell(a[0].x*x+a[1].x*local.y+a[2].x*local.z,a[0].y*x+a[1].y*local.y+a[2].y*local.z,a[0].z*x+a[1].z*local.y+a[2].z*local.z);
        }
        /// <summary>Orientation whose up and forward match.</summary>
        public static int Find(GridCell up,GridCell forward){
            for(int i=0;i<Count;i++)if(axes[i][1].Equals(up)&&axes[i][2].Equals(forward))return i;
            throw new ArgumentException("Up and forward must be perpendicular axes");
        }
        /// <summary>The same orientation seen in the mirror plane x = 0; pair it with a flipped mirror flag.</summary>
        public static int Reflect(int turn){
            var up=axes[turn][1];var forward=axes[turn][2];
            return Find(new GridCell(-up.x,up.y,up.z),new GridCell(-forward.x,forward.y,forward.z));
        }
    }

    public sealed class ShipPartSpec {
        public string id,title,family;public ShipPartKind kind;
        public int sx=1,sy=1,sz=1;public double mass,supply,demand,thrust;public int priority=5;
        /// <summary>Local direction the exhaust leaves; zero for parts that are not drives.</summary>
        public GridCell exhaust;
        /// <summary>Local faces a cable may plug into. Empty means any face.</summary>
        public GridCell[] ports=new GridCell[0];
        /// <summary>Counts a drive can be built with, its usual one first. Looks only: thrust and power stay the part's.</summary>
        public int[] chambers=new int[0];
        /// <summary>A cell of the part's box it leaves free for others, as the inside of a bend does.</summary>
        public GridCell? hollow;
        public bool Device=>supply>0||demand>0;
    }

    public static class ShipParts {
        public static readonly string[] FaceNames={"+x","-x","+y","-y","+z","-z"};
        public static readonly GridCell[] Faces={new GridCell(1,0,0),new GridCell(-1,0,0),new GridCell(0,1,0),new GridCell(0,-1,0),new GridCell(0,0,1),new GridCell(0,0,-1)};
        public static readonly List<ShipPartSpec> All=Create();
        static readonly Dictionary<string,ShipPartSpec> byId=Index();
        static Dictionary<string,ShipPartSpec> Index(){var d=new Dictionary<string,ShipPartSpec>();foreach(var s in All)d.Add(s.id,s);return d;}
        public static int Chambers(ShipPart part){var options=Find(part.part).chambers;return options.Length==0?0:part.chambers==0?options[0]:part.chambers;}
        public static ShipPartSpec Find(string id)=>id!=null&&byId.TryGetValue(id,out var spec)?spec:null;

        static List<ShipPartSpec> Create(){
            var list=new List<ShipPartSpec>();
            ShipPartSpec Add(string id,string title,string family,ShipPartKind kind,double mass,int sx=1,int sy=1,int sz=1){
                var s=new ShipPartSpec{id=id,title=title,family=family,kind=kind,mass=mass,sx=sx,sy=sy,sz=sz};list.Add(s);return s;
            }
            void Room(string id,string title,double mass,double demand=0,double supply=0){var s=Add(id,title,"Interiors",ShipPartKind.Room,mass);s.demand=demand;s.supply=supply;}
            Room("corridor","Corridor",2500);
            Room("habitat","Habitat",3000,2);
            Room("quarters","Crew quarters",3200,2);
            Room("cockpit","Cockpit",3200,4);
            Room("bridge","Bridge",3500,8);
            Room("engineering","Engineering",4500,3);
            Room("cargo","Cargo bay",2800);
            Room("airlock","Airlock",3600,1);
            Room("shaft","Lift shaft",2600,1);
            Room("hatch","Boarding hatch",3600);
            Room("garage","Vehicle bay",2600);
            Room("stairs","Bay stairwell",2200);
            Room("navroom","Navigation room",2400);
            Room("station","Crew station",2600,4);
            Room("reactor","Reactor",9000,0,240);

            void Hull(string id,string title,double mass,int sx=1,int sy=1,int sz=1)=>Add(id,title,"Hull and shape",ShipPartKind.Hull,mass,sx,sy,sz);
            Hull("armour","Armour block",2400);
            Hull("slope","Slope 45",1300);
            Hull("slope-long","Slope 26",2300,1,1,2);
            Hull("prow","Prow wedge",2000,1,1,2);
            Hull("corner","Outer corner",700);
            Hull("corner-in","Inner corner",1900);
            Hull("round","Rounded edge",1800);
            Hull("round-corner","Rounded corner",1300);
            Hull("dome","Dome",1200);
            Hull("cylinder","Cylinder",1800);
            Hull("taper","Taper",2600,1,1,2);
            Hull("nose","Nose cone",2200,1,1,2);
            Hull("canopy","Glazed nose",1500,1,1,2);
            Hull("bow-side","Bow chine",2100,1,1,3);
            Hull("bow-crest","Bow crest",2300,1,1,3);
            Hull("bow-shoulder","Bow shoulder",1500,1,1,3);
            Hull("panorama","Panoramic nose",4500,3,1,2);
            Hull("wing","Swept wing",2600,3,1,3);
            Hull("fin","Tail fin",800,1,2,2);
            Hull("truss","Support truss",600);
            Hull("container","Cargo container",3000,1,1,2);

            ShipPartSpec Device(string id,string title,double mass,double demand,int priority,int sx=1,int sy=1,int sz=1){
                var s=Add(id,title,"Functional",ShipPartKind.System,mass,sx,sy,sz);s.demand=demand;s.priority=priority;return s;
            }
            var back=new GridCell(0,0,-1);var front=new[]{new GridCell(0,0,1)};var below=new[]{new GridCell(0,-1,0)};
            var engine=Device("engine","Main engine",5000,60,1,1,1,2);engine.thrust=420000;engine.exhaust=back;engine.ports=front;engine.chambers=new[]{1,2,3};
            var heavy=Device("engine-heavy","Heavy engine",22000,200,1,2,2,3);heavy.thrust=2100000;heavy.exhaust=back;heavy.ports=front;heavy.chambers=new[]{4,1,3,5};
            var ion=Device("ion","Ion drive",900,45,1);ion.thrust=70000;ion.exhaust=back;ion.ports=front;ion.chambers=new[]{4,1,7};
            var fusion=Device("fusion","Fusion torch",34000,260,1,2,2,4);fusion.thrust=3600000;fusion.exhaust=back;fusion.ports=front;fusion.chambers=new[]{6,5,7};
            var jet=Device("thruster","Manoeuvring thruster",600,6,0);jet.thrust=40000;jet.exhaust=back;jet.ports=front;
            // Vertical thrusters hang under the hull and take power from any side but the one they fire from. See ShipLift.
            var down=new GridCell(0,-1,0);var hung=Array.FindAll(ShipParts.Faces,f=>!f.Equals(down));
            // They burn fuel. What they draw is for pumps, and comes out of what charges the warp ring and the fold core.
            var lift=Device("lift","Lift jet",1200,2,1);lift.thrust=260000;lift.exhaust=down;lift.ports=hung;
            var pod=Device("lift-heavy","Heavy lift jet",5200,6,1,2,1,2);pod.thrust=1300000;pod.exhaust=down;pod.ports=hung;
            // Distortion ring: straight segments along the part's X axis and bends of one and a half cells' radius.
            // The chamber count is the number of windings. See ShipField for what a ring can carry.
            var coil=Device("coil","Distortion coil",1500,2,1);coil.chambers=new[]{4,3,6};
            var bend=Device("coil-corner","Distortion coil bend",3200,4,1,2,2);bend.chambers=new[]{7,5,10};bend.hollow=new GridCell(1,1,0);
            // Demand holds the core shut in its cage. Charging it takes whatever is left over; see ShipFold.
            var core=Device("fold-core","Fold core",14000,20,2,3,3,3);core.chambers=new[]{3,4,5};
            Device("gear","Landing gear",900,2,2).ports=new[]{new GridCell(0,1,0)};
            Device("antenna","Antenna dish",500,3,6).ports=below;
            Device("turret","Turret mount",1800,12,3).ports=below;
            Device("sensor","Sensor array",500,4,4).ports=below;
            Device("shield","Shield emitter",2000,35,3).ports=below;
            Device("docking","Docking port",1600,2,4).ports=new[]{back};
            var radiator=Add("radiator","Radiator","Functional",ShipPartKind.System,500,1,1,2);radiator.ports=front;
            var solar=Add("solar","Solar array","Functional",ShipPartKind.System,400,2,1,2);solar.supply=12;

            var cable=Add("cable","Power conduit","Power",ShipPartKind.Cable,20);cable.priority=9;
            Add("switch","Power switch","Power",ShipPartKind.Cable,40);
            var battery=Add("battery","Battery bank","Power",ShipPartKind.System,2000);battery.supply=40;
            return list;
        }
    }

    [Serializable] public sealed class ShipPart {
        public int id;public string part;public GridCell cell;public int turn;public bool mirror;
        /// <summary>A switch that breaks the circuit, or a device turned off.</summary>
        public bool off;
        /// <summary>Chambers, grids or field rings of a drive. Zero means the usual number, and is not written to saves.</summary>
        [System.ComponentModel.DefaultValue(0)] public int chambers;
    }

    /// <summary>A player's design: the only ship data that is saved.</summary>
    [Serializable] public sealed class ShipBlueprint {
        public const int CurrentVersion=1,MaximumParts=4000,Reach=200;
        /// <summary>Stock number of a ship that is not a stock design, so updates to those never replace it.</summary>
        public const int Custom=int.MaxValue;
        public const float CellSize=3;
        public int version=CurrentVersion,next=1,stock;public string name="Unnamed";
        public List<ShipPart> parts=new List<ShipPart>();
    }

    public sealed class ShipPowerReport {
        public double supply,demand,used;public int networks;
        public readonly HashSet<int> powered=new HashSet<int>(),starved=new HashSet<int>(),unwired=new HashSet<int>(),live=new HashSet<int>();
        /// <summary>Which network each working part is on. Parts with the same number share power.</summary>
        public readonly Dictionary<int,int> network=new Dictionary<int,int>();
        /// <summary>Powered thrust in newtons along each ship face, indexed like ShipParts.Faces.</summary>
        public readonly double[] thrust=new double[6];
    }

    /// <summary>Occupancy index over a blueprint. Edit through it and it stays current.</summary>
    public sealed class ShipGrid {
        public readonly ShipBlueprint blueprint;
        readonly Dictionary<GridCell,ShipPart> solids=new Dictionary<GridCell,ShipPart>(),cables=new Dictionary<GridCell,ShipPart>();
        readonly Dictionary<int,ShipPart> ids=new Dictionary<int,ShipPart>();
        public readonly List<string> rejected=new List<string>();

        public ShipGrid(ShipBlueprint blueprint){
            this.blueprint=blueprint??throw new ArgumentNullException(nameof(blueprint));
            if(blueprint.version!=ShipBlueprint.CurrentVersion)throw new NotSupportedException("Unsupported ship blueprint version "+blueprint.version);
            foreach(var part in blueprint.parts){
                string error=ids.ContainsKey(part.id)?"Duplicate part id "+part.id:Fits(part);
                if(error!=null){rejected.Add(error);continue;}
                Occupy(part);if(part.id>=blueprint.next)blueprint.next=part.id+1;
            }
        }

        public static IEnumerable<GridCell> Cells(ShipPart part){
            var spec=ShipParts.Find(part.part);
            for(int x=0;x<spec.sx;x++)for(int y=0;y<spec.sy;y++)for(int z=0;z<spec.sz;z++)
                if(!spec.hollow.HasValue||!spec.hollow.Value.Equals(new GridCell(x,y,z)))yield return part.cell+GridTurn.Apply(part.turn,part.mirror,new GridCell(x,y,z));
        }
        public ShipPart Solid(GridCell cell)=>solids.TryGetValue(cell,out var p)?p:null;
        public ShipPart Cable(GridCell cell)=>cables.TryGetValue(cell,out var p)?p:null;
        public ShipPart Part(int id)=>ids.TryGetValue(id,out var p)?p:null;

        /// <summary>Whether a conduit may run through a part: rooms and hull pieces carry them, but glass and machinery do not.
        /// A switch has to stay in reach, so it only goes where <paramref name="switched"/> allows.</summary>
        public static bool Carries(string part,bool switched=false){
            var s=ShipParts.Find(part);if(s==null)return false;
            return s.kind==ShipPartKind.Room||s.id=="truss"||!switched&&s.kind==ShipPartKind.Hull&&s.id!="canopy"&&s.id!="panorama";
        }
        /// <summary>A conduit buried in a closed hull piece. It works but cannot be seen from outside.</summary>
        public bool Buried(GridCell cell){var s=Solid(cell);return s!=null&&s.part!="truss"&&ShipParts.Find(s.part).kind==ShipPartKind.Hull;}

        /// <summary>Why a part cannot go here, or null.</summary>
        public string Fits(ShipPart part){
            var spec=ShipParts.Find(part.part);
            if(spec==null)return "Unknown part "+part.part;
            if(part.turn<0||part.turn>=GridTurn.Count)return "Unknown orientation";
            if(part.chambers!=0&&Array.IndexOf(spec.chambers,part.chambers)<0)return spec.title+" cannot have "+part.chambers+" chambers";
            if(ids.Count>=ShipBlueprint.MaximumParts)return "Part limit reached";
            foreach(var cell in Cells(part)){
                if(Math.Abs(cell.x)>ShipBlueprint.Reach||Math.Abs(cell.y)>ShipBlueprint.Reach||Math.Abs(cell.z)>ShipBlueprint.Reach)return "Outside the build area";
                if(spec.kind==ShipPartKind.Cable){
                    if(cables.ContainsKey(cell))return "A conduit already runs through "+cell;
                    if(solids.TryGetValue(cell,out var around)&&!Carries(around.part,spec.id=="switch"))return spec.id=="switch"?"Switches go in rooms, trusses or open space":"Conduits cannot run through glass or machinery";
                } else {
                    if(solids.ContainsKey(cell))return "Cell "+cell+" is occupied";
                    if(cables.TryGetValue(cell,out var run)&&!Carries(spec.id,run.part=="switch"))return "A conduit runs through "+cell;
                }
            }
            return null;
        }
        void Occupy(ShipPart part){
            ids.Add(part.id,part);var layer=ShipParts.Find(part.part).kind==ShipPartKind.Cable?cables:solids;
            foreach(var cell in Cells(part))layer.Add(cell,part);
        }
        public ShipPart Place(string id,GridCell cell,int turn,bool mirror,out string error,int chambers=0){
            var part=new ShipPart{id=blueprint.next,part=id,cell=cell,turn=turn,mirror=mirror,chambers=chambers};
            error=Fits(part);if(error!=null)return null;
            blueprint.next++;blueprint.parts.Add(part);Occupy(part);return part;
        }
        public bool Remove(int id){
            if(!ids.TryGetValue(id,out var part))return false;
            var layer=ShipParts.Find(part.part).kind==ShipPartKind.Cable?cables:solids;
            foreach(var cell in Cells(part))layer.Remove(cell);
            ids.Remove(id);blueprint.parts.Remove(part);return true;
        }

        /// <summary>Rooms that make up one open flight deck when they touch.</summary>
        static bool Command(string part)=>part=="cockpit"||part=="bridge"||part=="station";

        /// <summary>State of one face of a cell occupied by <paramref name="part"/>, in ship axes.</summary>
        public ShipFace Face(ShipPart part,GridCell cell,GridCell direction){
            var spec=ShipParts.Find(part.part);var across=cell+direction;
            if(spec.kind==ShipPartKind.Cable)return Links(cell,direction)?ShipFace.Linked:ShipFace.Unlinked;
            var other=Solid(across);
            if(other==null)return ShipFace.Exposed;
            // A glazed nose ahead of a cockpit is one space with it, so the pilot looks out through the glass.
            if(part.part=="cockpit"&&other.part=="canopy"&&direction.Equals(GridTurn.Forward(part.turn))&&direction.Equals(GridTurn.Forward(other.turn)))return ShipFace.Open;
            if(Command(part.part)&&other.part=="panorama"&&direction.Equals(GridTurn.Forward(other.turn)))return ShipFace.Open;
            if(spec.kind!=ShipPartKind.Room||ShipParts.Find(other.part).kind!=ShipPartKind.Room)return ShipFace.Covered;
            // A stairwell opens down into the bay and aft onto the deck at its head, nowhere else.
            if(part.part!=other.part&&(part.part=="stairs"||other.part=="stairs")){
                if(direction.y!=0)return part.part=="garage"||other.part=="garage"?ShipFace.Open:ShipFace.Covered;
                var well=part.part=="stairs"?part:other;var aft=GridTurn.Apply(well.turn,well.mirror,new GridCell(0,0,-1));
                return (part.part=="stairs"?direction:-direction).Equals(aft)?ShipFace.Doorway:ShipFace.Covered;
            }
            // Decks separate rooms vertically; only two lift shafts open into each other.
            if(direction.y!=0)return part.part=="shaft"&&other.part=="shaft"?ShipFace.Open:ShipFace.Covered;
            return part.part==other.part||Command(part.part)&&Command(other.part)||part.part=="corridor"&&other.part=="cargo"||part.part=="cargo"&&other.part=="corridor"?ShipFace.Open:ShipFace.Doorway;
        }

        bool Plugs(ShipPart device,GridCell deviceCell,GridCell towardCable){
            var spec=ShipParts.Find(device.part);if(!spec.Device&&spec.ports.Length==0)return false;
            if(spec.ports.Length==0)return true;
            foreach(var port in spec.ports)if(GridTurn.Apply(device.turn,device.mirror,port).Equals(towardCable))return true;
            return false;
        }
        /// <summary>Whether the conduit in a cell reaches across one of its faces.</summary>
        public bool Links(GridCell cell,GridCell direction){
            var across=cell+direction;
            if(cables.ContainsKey(across))return true;
            var device=Solid(across);
            return device!=null&&Plugs(device,across,-direction);
        }

        /// <summary>Conduits carry power between everything they touch, as redstone does. Sources
        /// fill their network and devices draw in priority order, so a shortage sheds weapons
        /// and sensors before drives.</summary>
        public ShipPowerReport Power(){
            var report=new ShipPowerReport();
            var parent=new Dictionary<int,int>();
            int Root(int a){while(parent[a]!=a){parent[a]=parent[parent[a]];a=parent[a];}return a;}
            void Join(int a,int b){a=Root(a);b=Root(b);if(a!=b)parent[Math.Max(a,b)]=Math.Min(a,b);}
            foreach(var part in blueprint.parts)if(!part.off&&ids.ContainsKey(part.id))parent[part.id]=part.id;
            var wired=new HashSet<int>();
            foreach(var pair in cables){
                var cable=pair.Value;if(cable.off)continue;
                foreach(var direction in ShipParts.Faces){
                    var across=pair.Key+direction;
                    if(cables.TryGetValue(across,out var next)&&!next.off){Join(cable.id,next.id);}
                    var device=Solid(across);
                    if(device!=null&&!device.off&&Plugs(device,across,-direction)){Join(cable.id,device.id);wired.Add(device.id);}
                }
                // A conduit inside a room reaches that room's own machinery.
                var host=Solid(pair.Key);
                if(host!=null&&!host.off&&ShipParts.Find(host.part).Device){Join(cable.id,host.id);wired.Add(host.id);}
            }
            // Coils that touch share one bus, so a single conduit feeds a whole ring.
            foreach(var part in blueprint.parts){
                if(ShipField.Segments(part.part)==0||!parent.ContainsKey(part.id))continue;
                foreach(var cell in Cells(part))foreach(var direction in ShipParts.Faces){
                    var next=Solid(cell+direction);
                    if(next!=null&&next!=part&&!next.off&&ShipField.Segments(next.part)>0)Join(part.id,next.id);
                }
            }
            foreach(var part in blueprint.parts)if(parent.ContainsKey(part.id))report.network[part.id]=Root(part.id);
            var supply=new SortedDictionary<int,double>();var loads=new List<ShipPart>();
            foreach(var part in blueprint.parts){
                if(!parent.ContainsKey(part.id))continue;var spec=ShipParts.Find(part.part);
                report.supply+=spec.supply;report.demand+=spec.demand;
                if(spec.supply>0){int root=Root(part.id);supply.TryGetValue(root,out var have);supply[root]=have+spec.supply;}
                if(spec.demand>0)loads.Add(part);
            }
            report.networks=supply.Count;
            foreach(var part in blueprint.parts)if(parent.ContainsKey(part.id)&&supply.ContainsKey(Root(part.id))&&(ShipParts.Find(part.part).kind==ShipPartKind.Cable||ShipParts.Find(part.part).supply>0))report.live.Add(part.id);
            loads.Sort((a,b)=>{int order=ShipParts.Find(a.part).priority.CompareTo(ShipParts.Find(b.part).priority);return order!=0?order:a.id.CompareTo(b.id);});
            foreach(var part in loads){
                var spec=ShipParts.Find(part.part);int root=Root(part.id);
                if(!wired.Contains(part.id)&&ShipField.Segments(part.part)==0||!supply.TryGetValue(root,out var have)){report.unwired.Add(part.id);continue;}
                if(have+1e-6<spec.demand){report.starved.Add(part.id);continue;}
                supply[root]=have-spec.demand;report.used+=spec.demand;report.powered.Add(part.id);
                if(spec.thrust>0){
                    var push=-GridTurn.Apply(part.turn,part.mirror,spec.exhaust);
                    report.thrust[Array.IndexOf(ShipParts.Faces,push)]+=spec.thrust;
                }
            }
            return report;
        }

        public double Mass(){double mass=0;foreach(var part in ids.Values)mass+=ShipParts.Find(part.part).mass;return mass;}

        /// <summary>Problems a designer should show. An empty list means the ship is fit to fly.</summary>
        public List<string> Problems(){
            var problems=new List<string>(rejected);
            if(solids.Count==0){problems.Add("The design is empty");return problems;}
            var seen=new HashSet<int>();var queue=new Queue<ShipPart>();
            foreach(var part in blueprint.parts)if(solids.TryGetValue(part.cell,out var first)&&first==part){seen.Add(part.id);queue.Enqueue(part);break;}
            while(queue.Count>0){
                foreach(var cell in Cells(queue.Dequeue()))foreach(var direction in ShipParts.Faces){
                    var next=Solid(cell+direction);if(next!=null&&seen.Add(next.id))queue.Enqueue(next);
                }
            }
            int loose=0;var solidIds=new HashSet<int>();foreach(var part in solids.Values)solidIds.Add(part.id);
            foreach(int id in solidIds)if(!seen.Contains(id))loose++;
            if(loose>0)problems.Add(loose==1?"1 part is not attached to the ship":loose+" parts are not attached to the ship");
            bool command=false,entry=false;
            foreach(var part in blueprint.parts){
                var spec=ShipParts.Find(part.part);if(spec==null)continue;
                command|=part.part=="cockpit"||part.part=="bridge";entry|=part.part=="airlock"||part.part=="hatch";
                if(spec.thrust<=0)continue;
                var exhaust=GridTurn.Apply(part.turn,part.mirror,spec.exhaust);var own=new HashSet<GridCell>(Cells(part));
                foreach(var cell in own){
                    var behind=cell+exhaust;if(own.Contains(behind))continue;
                    for(int step=0;step<4;step++,behind=behind+exhaust)if(solids.ContainsKey(behind)){problems.Add(spec.title+" at "+part.cell+" fires into the ship");goto next;}
                }
                next:;
            }
            if(!command)problems.Add("Add a cockpit or bridge");
            if(!entry)problems.Add("Add an airlock");
            var power=Power();
            if(power.unwired.Count>0)problems.Add(power.unwired.Count+" systems have no conduit to a power source");
            if(power.starved.Count>0)problems.Add(power.starved.Count+" systems are short of power");
            var field=new ShipField(this,power);if(field.Fitted&&field.fault!=null)problems.Add(field.fault);
            return problems;
        }

        /// <summary>Places a part and its twin across the centreline, for symmetric building.</summary>
        public void Mirrored(string id,GridCell cell,int turn,out string error,int chambers=0){
            var part=Place(id,cell,turn,false,out error,chambers);if(part==null)return;
            var twin=new ShipPart{id=blueprint.next,part=id,cell=new GridCell(-cell.x,cell.y,cell.z),turn=GridTurn.Reflect(turn),mirror=true,chambers=chambers};
            // A part that straddles the centreline is its own twin.
            foreach(var occupied in Cells(twin))if(solids.TryGetValue(occupied,out var at)&&at==part||cables.TryGetValue(occupied,out at)&&at==part)return;
            error=Fits(twin);if(error!=null)return;
            blueprint.next++;blueprint.parts.Add(twin);Occupy(twin);
        }
    }
}
