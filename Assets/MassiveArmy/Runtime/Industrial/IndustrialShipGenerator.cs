using System;
using System.Collections.Generic;
using System.Globalization;

// Seeded ships. A brief goes in and an ordinary blueprint comes out, placed part by part through the
// rules a player's designer uses, so any generated ship can be edited afterwards. Pure C#.
namespace MassiveArmy.Industrial {
    public enum ShipRole {Fighter,Scout,Explorer,Freighter,Warship}
    public enum ShipSize {Small,Medium,Large}
    public enum ShipStyle {Aerospace,Industrial,Military,Frontier,Exotic}

    /// <summary>What to build. The same brief always gives the same ship for one generator version.</summary>
    public readonly struct ShipBrief {
        public readonly ShipRole role;public readonly ShipSize size;public readonly ShipStyle style;public readonly int seed;
        public ShipBrief(ShipRole role,ShipSize size,ShipStyle style,int seed){this.role=role;this.size=size;this.style=style;this.seed=seed;}
        public override string ToString()=>(role+"/"+size+"/"+style+"/"+seed.ToString(CultureInfo.InvariantCulture)).ToLowerInvariant();
        public static bool TryParse(string text,out ShipBrief brief){
            brief=default;var p=text?.Split('/');
            // Numbers would pass Enum.TryParse whether or not they name a value.
            if(p==null||p.Length!=4||!Enum.TryParse(p[0],true,out ShipRole role)||!Enum.IsDefined(typeof(ShipRole),role)||!Enum.TryParse(p[1],true,out ShipSize size)||!Enum.IsDefined(typeof(ShipSize),size)
                ||!Enum.TryParse(p[2],true,out ShipStyle style)||!Enum.IsDefined(typeof(ShipStyle),style)||!int.TryParse(p[3],NumberStyles.Integer,CultureInfo.InvariantCulture,out int seed))return false;
            brief=new ShipBrief(role,size,style,seed);return true;
        }
        /// <summary>Reads words in any order, such as "exotic fighter 12"; the filler seed picks whatever is left out.</summary>
        public static bool FromWords(string words,int filler,out ShipBrief brief,out string unknown){
            brief=default;unknown=null;uint mix=(uint)filler*2654435761u;
            var role=(ShipRole)((mix>>8)%5);var size=(ShipSize)((mix>>16)%3);var style=(ShipStyle)((mix>>24)%5);int seed=(int)((uint)filler%100000);
            foreach(var word in (words??"").Split(new[]{' ','/'},StringSplitOptions.RemoveEmptyEntries)){
                if(int.TryParse(word,NumberStyles.None,CultureInfo.InvariantCulture,out int number)){seed=number;continue;}
                if(char.IsLetter(word[0])){
                    if(Enum.TryParse(word,true,out ShipRole r)&&Enum.IsDefined(typeof(ShipRole),r)){role=r;continue;}
                    if(Enum.TryParse(word,true,out ShipSize s)&&Enum.IsDefined(typeof(ShipSize),s)){size=s;continue;}
                    if(Enum.TryParse(word,true,out ShipStyle t)&&Enum.IsDefined(typeof(ShipStyle),t)){style=t;continue;}
                }
                unknown=word;return false;
            }
            brief=new ShipBrief(role,size,style,seed);return true;
        }
    }

    public static class ShipGenerator {
        /// <summary>Raise when the same brief starts to give a different ship.</summary>
        public const int Version=1;
        /// <summary>Layouts tried for one brief before giving up.</summary>
        public const int Attempts=60;
        /// <summary>Metres from the ship's origin that flight, docking and landing allow for.</summary>
        public const double Envelope=55;

        public static ShipBlueprint Create(ShipBrief brief)=>Create(brief,out _,out _);
        public static ShipBlueprint Create(ShipBrief brief,out int attempts,out List<string> refused){
            refused=new List<string>();int tier=0;
            for(attempts=1;attempts<=Attempts;attempts++){
                var plan=new Plan(brief,new Dice(((ulong)(uint)brief.seed<<20)^((ulong)brief.role<<16)^((ulong)brief.size<<12)^((ulong)brief.style<<8)^(ulong)attempts),tier);
                string fault;
                try{fault=plan.Build();}catch(Unbuildable e){fault=e.Message;}
                if(fault==null)return plan.Finish();
                if(fault==Weak)tier++;
                refused.Add(fault);
            }
            throw new InvalidOperationException("No layout passed for "+brief+": "+string.Join("; ",refused));
        }

        internal const string Weak="too little thrust";
        sealed class Unbuildable:Exception {public Unbuildable(string why):base(why){}}

        /// <summary>SplitMix64: the same numbers on every machine and runtime.</summary>
        sealed class Dice {
            ulong state;public Dice(ulong seed){state=seed;Next();Next();}
            ulong Next(){ulong z=state+=0x9E3779B97F4A7C15UL;z=(z^(z>>30))*0xBF58476D1CE4E5B9UL;z=(z^(z>>27))*0x94D049BB133111EBUL;return z^(z>>31);}
            public int Range(int low,int high)=>low+(int)(Next()%(ulong)(high-low+1));
            public bool Chance(int percent)=>Range(0,99)<percent;
            public T Pick<T>(params T[] from)=>from[Range(0,from.Length-1)];
        }

        /// <summary>Everything wrong with a finished ship beyond the construction rules: whether its crew can walk it,
        /// its pilot can see, and it flies straight.</summary>
        public static List<string> Faults(ShipBlueprint blueprint){
            var deck=new ShipDeck(blueprint);var grid=deck.grid;var faults=grid.Problems();
            if(deck.cockpit==null){faults.Add("no cockpit");return faults;}
            if(!deck.cockpit.powered)faults.Add("the cockpit has no power");
            if(deck.access.doors==null||!deck.access.hasInner)faults.Add("no airlock at the rear hatch");
            if(!deck.hasNavigationTable)faults.Add("no navigation table");
            if(deck.berths.Count==0)faults.Add("nowhere for a passenger to stand");
            if(deck.ThrustScale<LeastThrust)faults.Add(Weak);
            double mass=0,mx=0;GridCell? hatch=null,seat=null;
            foreach(var part in blueprint.parts){
                var spec=ShipParts.Find(part.part);if(spec.kind==ShipPartKind.Cable)continue;
                if(part.part=="hatch")hatch=part.cell;if(part.part=="cockpit"&&seat==null)seat=part.cell;
                double x=0;int cells=0;
                foreach(var cell in ShipGrid.Cells(part)){
                    x+=ShipDeck.Centre(cell).x;cells++;
                    if(cell.y<-1)faults.Add(spec.title+" is below the landing gear");
                    if(OutsideEnvelope(cell)){faults.Add(spec.title+" is outside the flight envelope");break;}
                }
                mass+=spec.mass;mx+=spec.mass*x/cells;
            }
            if(Math.Abs(mx/mass)>.75)faults.Add("the drives push off centre");
            if(hatch.HasValue)for(int y=-1;y<=0;y++)for(int z=1;z<=3;z++)if(grid.Solid(hatch.Value+new GridCell(0,y,-z))!=null)faults.Add("the boarding ramp is blocked");
            if(seat.HasValue)for(int x=-1;x<=1;x++)for(int y=0;y<=1;y++)for(int z=3;z<=8;z++)if(grid.Solid(seat.Value+new GridCell(x,y,z))!=null)faults.Add("the pilot's view is blocked");
            faults.AddRange(Unreachable(deck));
            return faults;
        }
        static double Sq(double v)=>v*v;
        public const double LeastThrust=.55;
        /// <summary>Whether a cell reaches further from the ship's origin than the flight model allows.</summary>
        public static bool OutsideEnvelope(GridCell cell){var at=ShipDeck.Centre(cell);return Math.Sqrt(Sq(Math.Abs(at.x)+1.5)+Sq(Math.Abs(at.y)+1.5)+Sq(Math.Abs(at.z)+1.5))>Envelope;}
        /// <summary>A copy moved along its length onto its centre of mass, which the flight model turns it about.</summary>
        public static ShipBlueprint Centred(ShipBlueprint from){
            var moved=new ShipBlueprint{name=from.name,stock=ShipBlueprint.Custom};int shift=Shift(from);
            foreach(var p in from.parts)moved.parts.Add(new ShipPart{id=moved.next++,part=p.part,cell=new GridCell(p.cell.x,p.cell.y,p.cell.z-shift),turn=p.turn,mirror=p.mirror,off=p.off,chambers=p.chambers});
            return moved;
        }
        /// <summary>How many cells aft a finished design moves to sit on its balance point.</summary>
        public static int Shift(ShipBlueprint from){
            if(from.parts.Count==0)return 0;
            double mass=0,mz=0;int low=int.MaxValue,high=int.MinValue;
            foreach(var p in from.parts){
                var s=ShipParts.Find(p.part);double z=0;int n=0;foreach(var c in ShipGrid.Cells(p)){z+=c.z;n++;low=Math.Min(low,c.z);high=Math.Max(high,c.z);}
                mass+=s.mass;mz+=s.mass*z/n;
            }
            // Long ships settle between their centre of mass and their middle, to stay inside the envelope.
            double heart=mz/mass,middle=(low+high)*.5;return (int)Math.Round(high-low>24?heart*.35+middle*.65:heart);
        }

        /// <summary>Floods the main deck from the airlock with a survivor's width, doors open, and names every room that
        /// cannot be stood in. Lift shafts are visual, so they do not count.</summary>
        public static List<string> Unreachable(ShipDeck deck){
            const double step=.25,radius=.37,tall=1.8;const int per=12;
            var lost=new List<string>();var parts=deck.grid.blueprint.parts;double feet=ShipDeck.FloorY+.05;
            int x0=int.MaxValue,z0=int.MaxValue,x1=int.MinValue,z1=int.MinValue;
            foreach(var part in parts)if(part.cell.y==0&&ShipParts.Find(part.part).kind==ShipPartKind.Room){x0=Math.Min(x0,part.cell.x);x1=Math.Max(x1,part.cell.x);z0=Math.Min(z0,part.cell.z);z1=Math.Max(z1,part.cell.z);}
            int wide=(x1-x0+1)*per,deep=(z1-z0+1)*per;double left=x0*3-1.5+step*.5,back=z0*3-1.5+step*.5;
            var blocked=new bool[wide*deep];
            for(int i=0;i<blocked.Length;i++)blocked[i]=true;
            foreach(var part in parts)if(part.cell.y==0&&part.part!="stairs"&&part.part!="shaft"&&ShipParts.Find(part.part).kind==ShipPartKind.Room)
                for(int z=0;z<per;z++)for(int x=0;x<per;x++)blocked[((part.cell.z-z0)*per+z)*wide+(part.cell.x-x0)*per+x]=false;
            foreach(var room in deck.rooms)foreach(var s in room){
                if(s.y+s.sy*.5<=feet+.3||s.y-s.sy*.5>=feet+tall)continue;
                int ax=(int)Math.Ceiling((s.x-s.sx*.5-radius-left)/step),bx=(int)Math.Floor((s.x+s.sx*.5+radius-left)/step),az=(int)Math.Ceiling((s.z-s.sz*.5-radius-back)/step),bz=(int)Math.Floor((s.z+s.sz*.5+radius-back)/step);
                for(int z=Math.Max(0,az);z<=Math.Min(deep-1,bz);z++)for(int x=Math.Max(0,ax);x<=Math.Min(wide-1,bx);x++)blocked[z*wide+x]=true;
            }
            var seen=new bool[blocked.Length];var queue=new Queue<int>();
            void Visit(int x,int z){if(x<0||z<0||x>=wide||z>=deep)return;int at=z*wide+x;if(blocked[at]||seen[at])return;seen[at]=true;queue.Enqueue(at);}
            foreach(var part in parts)if(part.part=="hatch")for(int z=0;z<per;z++)for(int x=0;x<per;x++)if(queue.Count==0)Visit((part.cell.x-x0)*per+x,(part.cell.z-z0)*per+z);
            while(queue.Count>0){int at=queue.Dequeue(),x=at%wide,z=at/wide;Visit(x+1,z);Visit(x-1,z);Visit(x,z+1);Visit(x,z-1);}
            bool Reached(ShipPart part){
                for(int z=0;z<per;z++)for(int x=0;x<per;x++)if(seen[((part.cell.z-z0)*per+z)*wide+(part.cell.x-x0)*per+x])return true;return false;
            }
            foreach(var part in parts){
                if(part.cell.y!=0||part.part=="stairs"||part.part=="shaft"||ShipParts.Find(part.part).kind!=ShipPartKind.Room)continue;
                if(!Reached(part))lost.Add(ShipParts.Find(part.part).title+" at "+part.cell+" cannot be walked to");
            }
            if(deck.hasStairs){
                // The stair door opens aft, onto whichever room stands there.
                var head=deck.grid.Solid(new GridCell((int)Math.Round(deck.stairX/3),0,(int)Math.Round((deck.stairTopZ-1.5)/3)));
                if(head==null||ShipParts.Find(head.part).kind!=ShipPartKind.Room||!Reached(head))lost.Add("the bay stairs lead nowhere");
            }
            return lost;
        }

        static readonly GridCell Up=new GridCell(0,1,0),Down=new GridCell(0,-1,0),Fore=new GridCell(0,0,1),Aft=new GridCell(0,0,-1),Starboard=new GridCell(1,0,0),Port=new GridCell(-1,0,0);
        static int Facing(GridCell forward)=>GridTurn.Find(Up,forward);

        /// <summary>One attempt at one ship. The hatch room is at z = 0 and the cockpit at the last deck cell; the ship is
        /// moved onto its centre of mass at the end. Everything is placed for x of zero or more and mirrored.</summary>
        sealed class Plan {
            readonly ShipBrief brief;readonly Dice dice;readonly int tier;readonly ShipGrid grid;
            /// <summary>Cells that must stay empty: the ramp, exhausts, the pilot's view and the bay mouth.</summary>
            readonly HashSet<GridCell> clear=new HashSet<GridCell>();
            /// <summary>Devices that may be dropped if no conduit reaches them.</summary>
            readonly HashSet<int> spare=new HashSet<int>();
            int length,roof;int[] rooms,hull;bool wide,bay,chart;int bayAt;

            ShipRole Role=>brief.role;ShipStyle Style=>brief.style;int Size=>(int)brief.size;
            int Last=>length-1;
            bool Smooth=>Style==ShipStyle.Aerospace||Style==ShipStyle.Frontier||Style==ShipStyle.Exotic;

            public Plan(ShipBrief brief,Dice dice,int tier){this.brief=brief;this.dice=dice;this.tier=tier;grid=new ShipGrid(new ShipBlueprint{name=Name()});}

            string Name(){
                string first=Role==ShipRole.Fighter?dice.Pick("Kestrel","Lancet","Sabre","Hornet","Talon","Viper"):Role==ShipRole.Scout?dice.Pick("Swift","Pathfinder","Heron","Drifter","Lark","Outrider"):
                    Role==ShipRole.Explorer?dice.Pick("Meridian","Horizon","Farlight","Odyssey","Longview","Solstice"):Role==ShipRole.Freighter?dice.Pick("Mule","Caravan","Ironback","Tradewind","Stevedore","Longhaul"):dice.Pick("Bulwark","Resolute","Paladin","Rampart","Vigilant","Citadel");
                return first+" "+dice.Range(10,99)+" "+brief.role.ToString().ToLowerInvariant();
            }

            ShipPart Solid(int x,int y,int z)=>grid.Solid(new GridCell(x,y,z));
            bool Room(int x,int y,int z){var p=Solid(x,y,z);return p!=null&&ShipParts.Find(p.part).kind==ShipPartKind.Room;}
            bool Fits(string part,int x,int y,int z,int turn,bool mirror=false){
                var p=new ShipPart{id=-1,part=part,cell=new GridCell(x,y,z),turn=turn,mirror=mirror};
                if(grid.Fits(p)!=null)return false;
                foreach(var cell in ShipGrid.Cells(p))if(clear.Contains(cell)||cell.y<-1)return false;
                return true;
            }
            ShipPart Try(string part,int x,int y,int z,int turn=0,bool mirror=false,int chambers=0)=>Fits(part,x,y,z,turn,mirror)?grid.Place(part,new GridCell(x,y,z),turn,mirror,out _,chambers):null;
            ShipPart Put(string part,int x,int y,int z,int turn=0,bool mirror=false,int chambers=0)=>Try(part,x,y,z,turn,mirror,chambers)??throw new Unbuildable("no room for a "+part);
            /// <summary>Both sides or neither.</summary>
            bool Pair(string part,int x,int y,int z,int turn=0,int chambers=0,bool optional=false){
                int other=GridTurn.Reflect(turn);
                if(!Fits(part,x,y,z,turn)||!Fits(part,-x,y,z,other,true))return false;
                var a=Try(part,x,y,z,turn,false,chambers);
                // A part on the centreline is its own twin.
                var b=Try(part,-x,y,z,other,true,chambers);
                if(optional){spare.Add(a.id);if(b!=null)spare.Add(b.id);}
                return true;
            }
            void Must(string part,int x,int y,int z,int turn=0,int chambers=0){if(!Pair(part,x,y,z,turn,chambers))throw new Unbuildable("no room for a pair of "+part);}
            /// <summary>Same room both sides, laid out from the port side so furniture ends up outboard.</summary>
            void Rooms(string part,int x,int z){if(x==0){Put(part,0,0,z);return;}Put(part,-x,0,z);Put(part,x,0,z,0,true);}

            public string Build(){
                Shape();Deck();Bow();Bay();Drives();
                bool pods=Role!=ShipRole.Fighter&&Size>0&&dice.Chance(Style==ShipStyle.Exotic?75:Style==ShipStyle.Industrial?40:Style==ShipStyle.Aerospace?5:20)&&Pods();
                Jets();Gear();
                Flanks(pods);Dorsal();Belly();Ring();Fittings();Wire();
                var faults=Faults(Centred());return faults.Count==0?null:faults.Contains(Weak)?Weak:faults[0];
            }

            void Shape(){
                int[] lengths=Role==ShipRole.Fighter?new[]{4,5,7}:Role==ShipRole.Scout?new[]{5,7,9}:Role==ShipRole.Explorer?new[]{8,10,13}:Role==ShipRole.Freighter?new[]{9,12,16}:new[]{8,11,15};
                length=lengths[Size]+dice.Range(0,2);
                wide=Role!=ShipRole.Fighter&&(Size>0||Role==ShipRole.Explorer)&&dice.Chance(Role==ShipRole.Explorer?100:Role==ShipRole.Warship?45:65);
                rooms=new int[length];hull=new int[length];
                int broad=Role==ShipRole.Fighter?1:Size==2&&(Role==ShipRole.Warship||Role==ShipRole.Explorer)?2:1;
                for(int z=1;z<Last;z++){
                    int w=broad;
                    if(broad==2&&(z<3||z>Last-4))w=1;
                    if(Role==ShipRole.Fighter)w=z==1||Size==2&&z==2?1:0;
                    // A freighter is a corridor between two houses, with the load hung on it.
                    if(Role==ShipRole.Freighter&&z>3&&z<Last-2)w=0;
                    if(Role==ShipRole.Scout&&Size>0&&z==Last-1&&!wide)w=0;
                    rooms[z]=w;
                }
                if(wide){rooms[Last]=1;rooms[Last-1]=1;}
                bay=(Role==ShipRole.Explorer||Role==ShipRole.Freighter||Role==ShipRole.Scout)&&Size>0&&length>=9&&dice.Chance(Role==ShipRole.Explorer?75:45);
                chart=Role==ShipRole.Explorer&&Size>0;
                roof=Role==ShipRole.Fighter||Role==ShipRole.Scout&&Size==0?1:Size==2&&(Role==ShipRole.Warship||Style==ShipStyle.Military||dice.Chance(35))?2:1;
                for(int z=1;z<=3;z++)for(int y=-1;y<=0;y++)clear.Add(new GridCell(0,y,-z));
                for(int x=-1;x<=1;x++)for(int y=0;y<=1;y++)for(int z=3;z<=8;z++)clear.Add(new GridCell(x,y,Last+z));
            }

            void Deck(){
                Put("hatch",0,0,0);
                // The command end.
                Put("cockpit",0,0,Last);
                if(wide){Rooms("station",1,Last);Rooms("bridge",0,Last-1);Rooms("bridge",1,Last-1);}
                int front=wide?Last-2:Last-1,at=front;
                // Bay stairs: two cells on the port side with a room aft of them, over a four-cell bay.
                if(bay){
                    bayAt=Role==ShipRole.Freighter?2:dice.Range(2,Math.Max(2,front-4));
                    if(rooms[bayAt-1]<1)throw new Unbuildable("no deck beside the stairs");
                    Put("stairs",-1,0,bayAt);Put("stairs",-1,0,bayAt+1);
                }
                if(chart){
                    // The navigation room takes the spine and the starboard side.
                    int z=bay?bayAt:dice.Range(3,Math.Max(3,front-3));
                    foreach(int dz in new[]{0,1}){Put("navroom",0,0,z+dz);Put("navroom",1,0,z+dz);}
                }
                for(int z=1;z<=front;z++)if(Solid(0,0,z)==null)Put("corridor",0,0,z);

                // Reactors sit aft, beside the drives they feed; the rest of the sides follow the role.
                int reactors=Role==ShipRole.Fighter?1+Math.Min(2,tier):1+Size+Math.Min(3,tier)+(Role==ShipRole.Warship&&Size>0?1:0);
                bool table=wide||chart;
                var sides=new List<GridCell>();
                for(int z=1;z<=front;z++)if(rooms[z]>0)foreach(int s in new[]{1,-1})if(Solid(s,0,z)==null)sides.Add(new GridCell(s,0,z));
                if(!table){
                    // A small ship keeps its chart table in a side room, off the way to the seat.
                    for(int i=sides.Count-1;i>=0&&!table;i--){Side("bridge",sides[i]);sides.RemoveAt(i);table=true;}
                    if(!table)throw new Unbuildable("nowhere for the navigation table");
                }
                for(int i=0;i<sides.Count&&reactors>0;){
                    var c=sides[i];
                    // The room at the head of the bay stairs has to stay open to walk through.
                    if(bay&&c.x==-1&&c.z==bayAt-1){i++;continue;}
                    Side("reactor",c);sides.RemoveAt(i);reactors--;
                }
                if(reactors>0&&Role!=ShipRole.Fighter)for(;reactors>0;reactors--)extraPower++;
                string[] kinds=Role==ShipRole.Freighter?new[]{"cargo","engineering","quarters","cargo"}:Role==ShipRole.Warship?new[]{"engineering","quarters","cargo","quarters"}:Role==ShipRole.Fighter?new[]{"engineering"}:new[]{"engineering","habitat","quarters","cargo","habitat"};
                int kind=0;string last=null;int run=0;
                foreach(var c in sides){
                    if(c.x>0||last==null){if(run<=0){last=kinds[Math.Min(kind,kinds.Length-1)];if(kind>=kinds.Length)last=dice.Pick(kinds);kind++;run=dice.Range(1,Role==ShipRole.Fighter||Size==0?1:2);}run--;}
                    if(Solid(c.x,0,c.z)==null)Side(bay&&c.x==-1&&c.z==bayAt-1?"engineering":last,c);
                }
                // A second row out only ever widens the room inside it, so it needs no door of its own.
                for(int z=1;z<=front;z++)if(rooms[z]>1)foreach(int s in new[]{1,-1}){
                    var inner=Solid(s,0,z);if(inner!=null&&(inner.part=="cargo"||inner.part=="engineering"||inner.part=="habitat"))Side(inner.part,new GridCell(2*s,0,z));
                }
                // The hull keeps the planned beam where a room stopped short, so its sides run true.
                for(int z=0;z<length;z++){int w=0;while(Room(w+1,0,z)||Room(-w-1,0,z))w++;hull[z]=Math.Max(w,rooms[z]);rooms[z]=w;}
            }
            int extraPower;
            void Side(string part,GridCell c){Put(part,c.x,0,c.z,0,c.x>0);}

            void Bow(){
                if(wide){Put("panorama",-1,0,Last+1);}
                else{Put("canopy",0,0,Last+1);if(Style!=ShipStyle.Industrial)Pair("bow-side",1,0,Last);}
                Put("bow-crest",0,1,Last-2);
                if(wide&&(Smooth||dice.Chance(50)))Pair("bow-shoulder",1,1,Last-2);
            }

            void Bay(){
                if(!bay)return;
                for(int z=bayAt-1;z<=bayAt+2;z++)for(int x=-1;x<=1;x++)Put("garage",x,-1,z);
                for(int x=-1;x<=1;x++)for(int z=bayAt+3;z<=Last+8;z++)clear.Add(new GridCell(x,-1,z));
            }

            /// <summary>Drive layouts from weakest to strongest. A ship that comes out too heavy moves one along.</summary>
            void Drives(){
                int step=tier+(Role==ShipRole.Fighter?0:Size)+(Role==ShipRole.Warship&&Size>0?1:0);
                if(Role==ShipRole.Fighter)step=Math.Min(step,1);
                // Small ships have few places to differ, so some carry a second pair of drives anyway.
                if(Size==0&&step==0&&dice.Chance(40))step=1;
                bool fusion=Style==ShipStyle.Exotic||Style==ShipStyle.Military||dice.Chance(30);
                int chambers=dice.Pick(1,2,3);
                Must("truss",1,0,0);
                if(step<=0)Must("engine",1,0,-2,0,chambers);
                else if(step==1){
                    Must("engine",1,0,-2,0,chambers);
                    bool high=dice.Chance(Role==ShipRole.Fighter?35:55);
                    if(high){Must("truss",1,1,0);Must("engine",1,1,-2,0,chambers);}
                    else {Must("truss",2,0,0);Must("engine",2,0,-2,0,chambers);}
                } else {
                    Must("truss",1,1,0);
                    if(step==2||!fusion)Must("engine-heavy",1,0,-3,0,dice.Pick(4,1,3,5));else Must("fusion",1,0,-4,0,dice.Pick(6,5,7));
                    if(step>=3&&!fusion||step>=4){Must("truss",2,0,0);Must("truss",3,0,0);Must("engine",3,0,-2,0,chambers);}
                }
                // Ion grids for the long haul, outboard of the main drives.
                if((Role==ShipRole.Explorer||Role==ShipRole.Scout||Style==ShipStyle.Exotic)&&Size>0&&step!=1&&dice.Chance(60)&&Pair("truss",2,0,0)|Solid(2,0,0)?.part=="truss"&&Solid(3,0,0)==null){
                    if(Pair("truss",3,0,0))Pair("ion",3,0,-1,0,dice.Pick(4,1,7),true);
                }
                foreach(var part in grid.blueprint.parts){
                    var spec=ShipParts.Find(part.part);if(spec.thrust<=0)continue;
                    foreach(var cell in ShipGrid.Cells(part))for(int i=1;i<=6;i++)clear.Add(cell+new GridCell(0,0,-i));
                }
                foreach(var part in grid.blueprint.parts)if(ShipParts.Find(part.part).thrust>0)foreach(var cell in ShipGrid.Cells(part))clear.Remove(cell);
            }

            int Edge(int z){int x=0;while(Solid(x+1,0,z)!=null)x++;return x;}

            void Jets(){
                int turn=Facing(Port);int placed=0;
                var places=new List<int>();for(int z=Last-1;z>length/2;z--)places.Add(z);places.Reverse(0,Math.Min(2,wide?0:places.Count));for(int z=1;z<=length/2;z++)places.Add(z);
                foreach(int z in places){
                    if(placed==1&&z>length/2||placed==2)continue;
                    if(z<1||z>Last||!Room(Edge(z),0,z)||!Room(-Edge(z),0,z))continue;
                    int x=Edge(z)+1;bool free=true;
                    for(int i=1;i<=4;i++)free&=Solid(x+i,0,z)==null&&Solid(-x-i,0,z)==null;
                    if(!free||!Pair("thruster",x,0,z,turn))continue;
                    placed++;for(int i=1;i<=4;i++){clear.Add(new GridCell(x+i,0,z));clear.Add(new GridCell(-x-i,0,z));}
                }
                if(placed<2)throw new Unbuildable("no room for attitude jets");
            }

            void Gear(){
                // Legs stand under rooms or framing, which carry their conduit.
                int placed=0;
                foreach(var span in new[]{(low:Math.Max(length/2,1),high:Last),(low:0,high:Math.Max(0,length/2-1))}){
                    bool done=false;
                    for(int i=0;i<=span.high-span.low&&!done;i++){
                        int z=placed==0?span.high-i:span.low+i;
                        // Beside a vehicle bay the legs stand out on framing of their own.
                        if(bay&&Edge(z)==1&&Room(1,0,z)&&Room(-1,0,z)&&Fits("truss",2,0,z,0)&&Fits("truss",-2,0,z,0)&&Fits("gear",2,-1,z,0)&&Fits("gear",-2,-1,z,0)){Must("truss",2,0,z);done=Pair("gear",2,-1,z);}
                        for(int x=3;x>=1&&!done;x--){
                            var over=Solid(x,0,z);var twin=Solid(-x,0,z);
                            if(over==null||twin==null||!Carries(over)||!Carries(twin))continue;
                            done=Pair("gear",x,-1,z);
                        }
                    }
                    // A narrow bow stands on one leg.
                    if(!done&&placed==0)for(int z=span.high;z>=span.low&&!done;z--)done=Carries(Solid(0,0,z))&&Try("gear",0,-1,z)!=null;
                    if(done)placed++;
                }
                if(placed<2)throw new Unbuildable("no room for landing gear");
            }
            static bool Carries(ShipPart p)=>p!=null&&p.part!="stairs"&&(p.part=="truss"||ShipParts.Find(p.part).kind==ShipPartKind.Room);

            void Flanks(bool pods){
                for(int z=1;z<Last;z++)for(int x=rooms[z]+1;x<=hull[z];x++)Pair("armour",x,0,z);
                if(Role==ShipRole.Freighter)Load();
                // Wings at the widest free stretch, aft for a fighter and near the middle for the rest.
                int wings=Style==ShipStyle.Aerospace?100:Style==ShipStyle.Frontier?65:Style==ShipStyle.Military?Role==ShipRole.Fighter?100:35:Style==ShipStyle.Exotic?45:Role==ShipRole.Fighter?100:15;
                if(Role==ShipRole.Freighter)wings/=3;
                bool winged=false;
                if(!pods&&dice.Chance(wings)){
                    int aim=Role==ShipRole.Fighter?dice.Range(-1,Math.Max(0,length-5)):length/3+dice.Range(-1,1);
                    for(int d=0;d<length&&!winged;d++)foreach(int s in new[]{1,-1}){
                        int z=aim+d*s;if(winged||z<-2||z+2>=Last)continue;
                        int x=Math.Max(Edge(Math.Max(0,z)),Math.Max(Edge(Math.Max(0,z+1)),Edge(z+2)))+1;
                        if(Solid(x-1,0,z+1)==null&&Solid(x-1,0,z+2)==null)continue;
                        winged=Pair("wing",x,0,z);
                    }
                }
                // Faired sides, which carry the slope of the roof down past the deck.
                if(Style==ShipStyle.Military||Style==ShipStyle.Aerospace||Style==ShipStyle.Exotic&&dice.Chance(60)||dice.Chance(20)){
                    int from=dice.Range(1,2),to=(wide?Last-2:Last-1)-dice.Range(0,1);
                    if(Role!=ShipRole.Freighter){
                        var cells=new HashSet<(int,int)>();
                        // Short lengths would be all corners and no side.
                        for(int z=from,start=from;z<=to+1;z++){
                            int x=z<=to?hull[z]+1:0;bool open=z<=to&&Solid(x-1,0,z)!=null&&Solid(1-x,0,z)!=null&&Fits("armour",x,0,z,0)&&Fits("armour",-x,0,z,0);
                            if(open&&(z==start||hull[z]==hull[z-1]))continue;
                            if(z-start>=3)for(int i=start;i<z;i++)cells.Add((hull[i]+1,i));
                            start=open?z:z+1;
                        }
                        Skin(0,cells,Up,null);
                    }
                }
            }

            void Load(){
                // Containers in two-cell bays along the corridor, stacked and sometimes with a gap.
                int from=4,to=Last-3,wideLoad=Size==0?1:dice.Range(1,2);bool stacked=dice.Chance(70);
                for(int z=from;z+1<=to;z+=2){
                    if(Room(1,0,z)||Room(1,0,z+1)||Room(-1,0,z)||Room(-1,0,z+1))continue;
                    if(dice.Chance(12)){Pair("truss",1,0,z);Pair("truss",1,0,z+1);continue;}
                    for(int x=1;x<=wideLoad;x++)Pair("container",x,0,z);
                    if(stacked&&dice.Chance(80)){Pair("container",1,1,z);if(dice.Chance(60))Try("container",0,1,z);}
                }
            }

            /// <summary>Pods on framing: a second and third hull.</summary>
            bool Pods(){
                int px=0;for(int z=0;z<length;z++)px=Math.Max(px,Edge(z));px+=dice.Range(2,3);
                int body=dice.Range(2,2+Size*2);
                for(int start=1;start<=Math.Max(1,length-body-4);start++){
                    // Drive, then framing where the boom joins, then the body and a nose.
                    int z=start+2;if(Edge(z)==0||!Carries(Solid(Edge(z),0,z))||!Carries(Solid(-Edge(z),0,z)))continue;
                    bool free=Fits("engine",px,0,z-2,0)&&Fits("nose",px,0,z+1+body,0);
                    for(int i=0;i<=body&&free;i++)free&=Fits("truss",px,0,z+i,0)&&Fits("truss",-px,0,z+i,0);
                    for(int x=Edge(z)+1;x<px&&free;x++)free&=Fits("truss",x,0,z,0)&&Fits("truss",-x,0,z,0);
                    if(!free)continue;
                    for(int x=Edge(z)+1;x<=px;x++)Must("truss",x,0,z);
                    if(!Pair(Style==ShipStyle.Industrial||tier>0?"engine":"ion",px,0,Style==ShipStyle.Industrial||tier>0?z-2:z-1,0,0))throw new Unbuildable("no room for pod drives");
                    for(int i=1;i<=body;i++)Must(Style==ShipStyle.Industrial&&i%2==0?"truss":"cylinder",px,0,z+i);
                    if(!Pair("nose",px,0,z+1+body))throw new Unbuildable("no room for pod noses");
                    int far=z+body;int inner=Edge(far);
                    if(body>2&&Solid(inner+1,0,far)==null){bool braced=true;for(int x=inner+1;x<px;x++)braced&=Fits("truss",x,0,far,0)&&Fits("truss",-x,0,far,0);if(braced)for(int x=inner+1;x<px;x++)Must("truss",x,0,far);}
                    foreach(int i in new[]{1,2,3,4,5,6}){clear.Add(new GridCell(px,0,z-2-i));clear.Add(new GridCell(-px,0,z-2-i));}
                    return true;
                }
                return false;
            }

            /// <summary>Clads a set of cells on one layer: flat inside, then edges and corners chosen by which sides are open.</summary>
            void Skin(int y,HashSet<(int x,int z)> cells,GridCell up,string fill){
                bool round=Smooth;string edge=round?"round":"slope",corner=round?"round-corner":"corner";
                if(Style==ShipStyle.Industrial&&up.y>0&&dice.Chance(35)){edge="slope";corner="corner";}
                bool Filled(int x,int z)=>cells.Contains((Math.Abs(x),z))||Solid(x,y,z)!=null&&ShipParts.Find(Solid(x,y,z).part).kind!=ShipPartKind.System&&Solid(x,y,z).part!="wing";
                var order=new List<(int x,int z)>(cells);order.Sort((a,b)=>a.x!=b.x?a.x-b.x:a.z-b.z);
                foreach(var (x,z) in order){
                    if(Solid(x,y,z)!=null)continue;
                    bool outward=!Filled(x+1,z),inward=!Filled(x-1,z),fore=!Filled(x,z+1),aft=!Filled(x,z-1);
                    string part=fill??"armour";int turn=0;
                    if(outward&&(x==0||!inward)&&(fore^aft)&&x>0){part=corner;turn=CornerTurn(up,Starboard,fore?Fore:Aft);}
                    else if(fore^aft&&(x==0||!outward||inward)){part=edge;turn=GridTurn.Find(up,fore?Fore:Aft);}
                    else if(outward&&x>0){part=edge;turn=GridTurn.Find(up,Starboard);}
                    else if(x==0&&outward&&up.y>0&&fill==null)part=Style==ShipStyle.Military?"armour":"cylinder";
                    Pair(part,x,y,z,turn);
                }
            }
            static int CornerTurn(GridCell up,GridCell a,GridCell b){
                for(int i=0;i<GridTurn.Count;i++){var r=GridTurn.Right(i);var f=GridTurn.Forward(i);if(GridTurn.Up(i).Equals(up)&&(r.Equals(a)&&f.Equals(b)||r.Equals(b)&&f.Equals(a)))return i;}
                throw new ArgumentException("No such corner");
            }

            void Dorsal(){
                int aft=Size==0||Role==ShipRole.Fighter?dice.Range(0,1):0,fore=Last-3;
                var top=new HashSet<(int,int)>();
                for(int z=aft;z<=fore;z++){
                    int half=hull[z];
                    if(Role==ShipRole.Freighter&&rooms[z]==0)continue;
                    if(Role==ShipRole.Fighter)half=0;
                    if(z==0)half=Math.Min(1,hull[1]);
                    for(int x=0;x<=half;x++)if(Solid(x,1,z)==null)top.Add((x,z));
                }
                // An industrial roof is left open in places, with the framing showing.
                if(Style==ShipStyle.Industrial&&length>8)for(int z=fore;z>=aft;z--)if(z%4==2){for(int x=0;x<3;x++)if(top.Remove((x,z)))Pair("truss",x,1,z);}
                Skin(1,top,Up,null);
                if(roof>1){
                    int from=dice.Range(1,3),to=fore-dice.Range(1,3);var second=new HashSet<(int,int)>();
                    for(int z=from;z<=to;z++)for(int x=0;x<=Math.Max(0,hull[z]-1);x++){var below=Solid(x,1,z);if(below!=null&&below.part=="armour")second.Add((x,z));}
                    if(second.Count>1)Skin(2,second,Up,null);
                }
            }

            void Belly(){
                if(Size==0||Role==ShipRole.Fighter||Role==ShipRole.Freighter&&!bay&&dice.Chance(60))return;
                var under=new HashSet<(int,int)>();
                for(int z=1;z<=Last-1;z++){
                    if(bay&&z>bayAt+2)break;
                    for(int x=0;x<=hull[z];x++)if(Solid(x,-1,z)==null&&Solid(-x,-1,z)==null&&Solid(x,0,z)!=null&&Solid(-x,0,z)!=null)under.Add((x,z));
                    // Bilges either side of the vehicle bay.
                    if(bay&&z>=bayAt-1&&Solid(2,-1,z)==null&&dice.Chance(100))under.Add((2,z));
                }
                Skin(-1,under,Down,null);
            }

            void Ring(){
                bool wanted=Role==ShipRole.Explorer||Role==ShipRole.Scout||Style==ShipStyle.Exotic||Size>0&&dice.Chance(Role==ShipRole.Freighter?40:50);
                if(Role==ShipRole.Fighter&&Style!=ShipStyle.Exotic)wanted=false;
                if(!wanted)return;
                int over=GridTurn.Find(Down,Fore);
                // The smallest hoop, as near amidships as the hull allows, whose bubble holds the ship.
                for(int half=3;half<=8;half++)for(int top=2;top<=4;top++)foreach(int z in Nearest()){
                    double radius=3*(4*half+2*top-5);
                    if(radius<ReachFrom(z,(top-1)*.5)+2.5)continue;
                    var parts=new List<(string part,int x,int y,int turn,bool mirror)>();
                    for(int x=0;x<=half-2;x++){parts.Add(("coil",x,top,0,false));if(x>0)parts.Add(("coil",-x,top,0,false));}
                    parts.Add(("coil-corner",half,top,over,false));parts.Add(("coil-corner",-half,top,GridTurn.Reflect(over),true));
                    parts.Add(("coil-corner",-half,-1,0,false));parts.Add(("coil-corner",half,-1,0,true));
                    int side=GridTurn.Find(Starboard,Fore);
                    for(int y=1;y<=top-2;y++){parts.Add(("coil",half,y,side,false));parts.Add(("coil",-half,y,side,false));}
                    for(int x=2;x<=half-2;x++){parts.Add(("coil",x,-1,0,false));parts.Add(("coil",-x,-1,0,false));}
                    bool free=true;foreach(var p in parts)if(!Fits(p.part,p.x,p.y,z,p.turn,p.mirror)){free=false;break;}
                    if(!free)continue;
                    int from=Edge(z);
                    if(from==0&&Solid(0,0,z)==null||!Carries(Solid(from,0,z))||!Carries(Solid(-from,0,z)))continue;
                    for(int x=from+1;x<half&&free;x++)free&=Fits("truss",x,0,z,0)&&Fits("truss",-x,0,z,0);
                    if(!free)continue;
                    foreach(var p in parts)Put(p.part,p.x,p.y,z,p.turn,p.mirror);
                    for(int x=from+1;x<half;x++)Must("truss",x,0,z);
                    ringAt=z;ringHalf=half;return;
                }
                // Only an explorer has to be able to warp.
                if(Role==ShipRole.Explorer)throw new Unbuildable("no place for a distortion ring");
            }
            int ringAt=int.MinValue,ringHalf;
            IEnumerable<int> Nearest(){
                var middle=length/2-1;for(int d=0;d<length;d++){if(middle-d>=0)yield return middle-d;if(d>0&&middle+d<Last-1)yield return middle+d;}
            }
            double ReachFrom(int z,double y){
                double far=0;foreach(var part in grid.blueprint.parts)foreach(var c in ShipGrid.Cells(part))
                    far=Math.Max(far,Math.Sqrt(Sq(Math.Abs(c.x)*3+1.5)+Sq(Math.Abs(c.y-y)*3+1.5)+Sq(Math.Abs(c.z-z)*3+1.5)));
                return far;
            }

            /// <summary>The first free layer over a cell, if what is under it can carry a conduit. Plain armour gives way to framing.</summary>
            int Top(int x,int z,bool change){
                int y=1;while(Solid(x,y,z)!=null)y++;
                var below=Solid(x,y-1,z);if(below==null)return -1;
                if(Carries(below))return y;
                if(below.part!="armour")return -1;
                for(int v=y-1;v>=1;v--){var p=Solid(x,v,z);if(Carries(p))break;if(p.part!="armour")return -1;}
                if(change)for(int v=y-1;v>=1;v--){var p=Solid(x,v,z);if(Carries(p))break;grid.Remove(p.id);grid.Place("truss",new GridCell(x,v,z),0,false,out _);}
                return y;
            }
            bool Mount(string part,int x,int z,bool pair){
                int y=Top(x,z,false);if(y<1||pair&&Top(-x,z,false)!=y||!Fits(part,x,y,z,0)||pair&&!Fits(part,-x,y,z,0,true))return false;
                Top(x,z,true);if(pair)Top(-x,z,true);
                if(pair)return Pair(part,x,y,z,0,0,true);
                var placed=Try(part,x,y,z);spare.Add(placed.id);return true;
            }
            bool Somewhere(string part,bool pair,bool forward){
                for(int i=0;i<=Last-3;i++){int z=forward?Last-3-i:i;for(int x=pair?Math.Max(1,rooms[z]):0;x>=(pair?1:0);x--)if(Mount(part,x,z,pair))return true;}
                return false;
            }

            void Fittings(){
                // Batteries stand in for reactors that found no room.
                for(int n=0;n<extraPower*3;n++){bool done=false;for(int z=1;z<=Last-3&&!done;z++){var p=Solid(0,1,z);if(p!=null&&p.part=="armour"){grid.Remove(p.id);done=Try("battery",0,1,z)!=null;}}if(!done)break;}
                bool core=Size==2&&(Style==ShipStyle.Exotic&&dice.Chance(60)||Role==ShipRole.Explorer&&dice.Chance(30));
                if(core)Core();
                // Fins: one tall tail, or a pair on the shoulders.
                int fins=Style==ShipStyle.Aerospace||Role==ShipRole.Fighter?100:Style==ShipStyle.Military?60:Style==ShipStyle.Industrial?15:40;
                if(dice.Chance(fins)){
                    bool pair=dice.Chance(45);bool done=false;
                    for(int z=0;z<=3&&!done;z++)for(int x=pair?Math.Max(1,rooms[Math.Max(1,z)]):0;x>=(pair?1:0)&&!done;x--){
                        int y=1;while(Solid(x,y,z)!=null)y++;var below=Solid(x,y-1,z);var ahead=Solid(x,y-1,z+1);
                        if(below==null||ahead==null||Slants(below)||Slants(ahead)||x>0&&(Solid(-x,y-1,z)==null||Slants(Solid(-x,y-1,z))))continue;
                        if(!Fits("fin",x,y,z,0)||!WithinRing(x,y+1,z+1))continue;
                        done=pair?Pair("fin",x,y,z):Try("fin",x,y,z)!=null;
                    }
                }
                if(Style==ShipStyle.Exotic&&dice.Chance(60))for(int z=Last-4;z>=1;z--){int y=1;while(Solid(0,y,z)!=null)y++;var below=Solid(0,y-1,z);if(below!=null&&below.part=="armour"&&WithinRing(0,y,z)&&Try("dome",0,y,z)!=null)break;}
                if(Role==ShipRole.Warship)for(int i=0;i<=Size+1;i++)Somewhere("turret",true,i%2==0);
                if(Role==ShipRole.Fighter&&dice.Chance(50))Somewhere("turret",false,true);
                if(Role==ShipRole.Warship&&dice.Chance(70))Somewhere("shield",false,false);
                if(Role==ShipRole.Explorer||Role==ShipRole.Scout||dice.Chance(50))Somewhere("antenna",false,dice.Chance(50));
                Somewhere("sensor",false,true);
                if(Role!=ShipRole.Fighter&&(Style==ShipStyle.Industrial||Style==ShipStyle.Frontier||Role==ShipRole.Explorer)){
                    // Radiators stand on the framing beside the drives.
                    int up=GridTurn.Find(Fore,Up);
                    for(int x=3;x>=1;x--){int y=1;while(Solid(x,y,0)!=null)y++;var below=Solid(x,y-1,0);if(below!=null&&below.part=="truss"&&Fits("radiator",x,y,0,up)&&WithinRing(x,y+1,0)&&Pair("radiator",x,y,0,up))break;}
                }
                if(Role==ShipRole.Freighter||Role==ShipRole.Explorer&&dice.Chance(40))for(int z=1;z<=Last-2;z++){
                    int x=Edge(z);if(Room(x,0,z)&&Fits("docking",x+1,0,z,Facing(Starboard))&&!clear.Contains(new GridCell(x+2,0,z))&&Solid(x+2,0,z)==null){spare.Add(Put("docking",x+1,0,z,Facing(Starboard)).id);break;}
                }
            }
            static bool Slants(ShipPart p)=>p.part!="armour"&&p.part!="truss"&&p.part!="container"&&p.part!="cylinder"&&p.part!="battery"&&ShipParts.Find(p.part).kind!=ShipPartKind.Room;
            bool WithinRing(int x,int y,int z){
                if(ringAt==int.MinValue)return true;
                var field=new ShipField(grid,Everything());double dx=Math.Abs(x*3-field.x)+1.5,dy=Math.Abs(ShipDeck.OriginY+y*3-field.y)+1.5,dz=Math.Abs(z*3-field.z)+1.5;
                return Math.Sqrt(dx*dx+dy*dy+dz*dz)<field.radius;
            }
            /// <summary>A power report with every part running, to size the bubble before the wiring exists.</summary>
            ShipPowerReport Everything(){var r=new ShipPowerReport();foreach(var p in grid.blueprint.parts)r.powered.Add(p.id);return r;}

            void Core(){
                for(int i=0;i<length;i++){
                    int z=Math.Max(1,length/2-2)+(i%2==0?i/2:-(i+1)/2);if(z<1||z+2>Last-3)continue;
                    int y=Top(0,z+1,false);if(y<1)continue;bool flat=true;
                    for(int x=-1;x<=1;x++)for(int d=0;d<3;d++)for(int v=y;v<y+3;v++)flat&=Solid(x,v,z+d)==null&&!clear.Contains(new GridCell(x,v,z+d));
                    if(!flat||!WithinRing(1,y+2,z)||!WithinRing(1,y+2,z+2))continue;
                    Top(0,z+1,true);var placed=Try("fold-core",-1,y,z);if(placed!=null)spare.Add(placed.id);return;
                }
            }

            /// <summary>Runs conduit to every system, each by the cheapest way from what is already live.</summary>
            void Wire(){
                var first=grid.blueprint.parts.Find(p=>p.part=="reactor")??throw new Unbuildable("no reactor");
                Lay(first.cell);
                var wanting=new List<ShipPart>();bool coil=false;
                foreach(var p in grid.blueprint.parts){
                    var spec=ShipParts.Find(p.part);if(!spec.Device||p==first||p.part=="solar")continue;
                    if(ShipField.Segments(p.part)>0){if(coil||p.part!="coil-corner")continue;coil=true;}
                    wanting.Add(p);
                }
                wanting.Sort((a,b)=>{int order=Order(a).CompareTo(Order(b));return order!=0?order:a.id.CompareTo(b.id);});
                foreach(var p in wanting){
                    var goals=Goals(p);bool live=false;foreach(var g in goals)live|=grid.Cable(g)!=null;
                    if(live||Route(goals))continue;
                    if(!spare.Contains(p.id))throw new Unbuildable("no way to run power to the "+ShipParts.Find(p.part).title.ToLowerInvariant());
                    grid.Remove(p.id);
                }
                // Drop luxuries rather than starve anything that matters.
                for(int guard=0;guard<12;guard++){
                    var report=grid.Power();if(report.starved.Count==0&&(ringAt==int.MinValue||report.supply-report.used>5))break;
                    ShipPart drop=null;foreach(int id in spare){var p=grid.Part(id);if(p!=null&&(drop==null||ShipParts.Find(p.part).demand>ShipParts.Find(drop.part).demand||ShipParts.Find(p.part).demand==ShipParts.Find(drop.part).demand&&p.id>drop.id))drop=p;}
                    if(drop==null)throw new Unbuildable("short of power");
                    var twin=grid.Part(drop.id+1);if(twin==null||twin.part!=drop.part||twin.mirror==drop.mirror)twin=grid.Part(drop.id-1);
                    if(twin!=null&&twin.part==drop.part&&twin.mirror!=drop.mirror)grid.Remove(twin.id);
                    grid.Remove(drop.id);
                }
            }
            static int Order(ShipPart p){var s=ShipParts.Find(p.part);return s.supply>0?0:s.thrust>50000?1:s.kind==ShipPartKind.Room?2:s.thrust>0?3:4;}
            ShipPart Lay(GridCell cell){
                // In a navigation room a riser keeps to the aft corner, clear of the table.
                var host=grid.Solid(cell);return grid.Place("cable",cell,host?.part=="navroom"?Facing(Aft):0,false,out _);
            }
            List<GridCell> Goals(ShipPart p){
                var goals=new List<GridCell>();var spec=ShipParts.Find(p.part);var own=new HashSet<GridCell>(ShipGrid.Cells(p));
                if(spec.kind==ShipPartKind.Room)goals.Add(p.cell);
                foreach(var cell in own){
                    if(spec.ports.Length==0){foreach(var d in ShipParts.Faces)if(!own.Contains(cell+d))goals.Add(cell+d);}
                    else foreach(var port in spec.ports){var at=cell+GridTurn.Apply(p.turn,p.mirror,port);if(!own.Contains(at))goals.Add(at);}
                }
                return goals;
            }
            int Cost(GridCell cell){
                var p=grid.Solid(cell);
                if(p==null)return clear.Contains(cell)||cell.y<-1?-1:14;
                if(p.part=="truss")return 2;
                if(ShipParts.Find(p.part).kind!=ShipPartKind.Room||p.part=="stairs")return -1;
                return p.part=="garage"?9:p.part=="cockpit"||p.part=="hatch"?4:p.part=="corridor"?2:3;
            }
            bool Route(List<GridCell> goals){
                var want=new HashSet<GridCell>();foreach(var g in goals)if(Cost(g)>0)want.Add(g);if(want.Count==0)return false;
                var best=new Dictionary<GridCell,int>();var from=new Dictionary<GridCell,GridCell>();var buckets=new List<List<GridCell>>();
                void Push(GridCell c,int cost,GridCell? parent){if(best.TryGetValue(c,out int have)&&have<=cost)return;best[c]=cost;if(parent.HasValue)from[c]=parent.Value;while(buckets.Count<=cost)buckets.Add(new List<GridCell>());buckets[cost].Add(c);}
                foreach(var p in grid.blueprint.parts)if(p.part=="cable")Push(p.cell,0,null);
                for(int cost=0;cost<buckets.Count&&cost<400;cost++)for(int i=0;i<buckets[cost].Count;i++){
                    var c=buckets[cost][i];if(best[c]!=cost)continue;
                    if(want.Contains(c)){
                        while(true){if(grid.Cable(c)==null&&Lay(c)==null)return false;if(!from.TryGetValue(c,out var before))return true;c=before;}
                    }
                    foreach(var d in ShipParts.Faces){var next=c+d;int step=Cost(next);if(step<0)continue;Push(next,cost+step+(d.y!=0?2:0),c);}
                }
                return false;
            }

            /// <summary>The finished parts, moved so the centre of mass is at the ship's origin.</summary>
            ShipBlueprint Centred()=>ShipGenerator.Centred(grid.blueprint);
            public ShipBlueprint Finish()=>Centred();
        }
    }
}
