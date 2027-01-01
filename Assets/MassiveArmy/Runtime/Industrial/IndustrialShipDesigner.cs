using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

// Editing ships by hand. Pure C#: the designer screen draws this, the server re-checks what it sends,
// and the headless checks drive it.
namespace MassiveArmy.Industrial {
    /// <summary>A design as one line of text. Saved files, the clipboard, the journal and the network all carry this,
    /// so there is one reader to get right. The text comes from other players and is not trusted.</summary>
    public static class ShipDesignCode {
        public const string Prefix="SHIP1:";
        public const int MaximumLength=12000,MaximumParts=1000,MaximumName=40;
        const int MaximumBytes=64+MaximumParts*6+2048;const byte Format=1;

        public static bool Is(string text)=>text!=null&&text.StartsWith(Prefix,StringComparison.Ordinal);

        /// <summary>Letters, digits, spaces and a few marks, so a name is safe to show and to use for a file.</summary>
        public static string CleanName(string name){
            var text=new StringBuilder();
            foreach(char c in name??"")if(text.Length<MaximumName&&(char.IsLetterOrDigit(c)||c==' '||c=='-'||c=='_'||c=='\''))text.Append(c);
            string clean=text.ToString().Trim();return clean.Length==0?"Unnamed":clean;
        }

        public static string Write(ShipBlueprint design){
            if(design.parts.Count>MaximumParts)throw new InvalidOperationException("A design can have at most "+MaximumParts+" parts");
            using(var raw=new MemoryStream()){
                using(var w=new BinaryWriter(raw,Encoding.UTF8,true)){
                    w.Write(Format);w.Write(CleanName(design.name));
                    var names=new List<string>();foreach(var p in design.parts)if(!names.Contains(p.part))names.Add(p.part);
                    w.Write((byte)names.Count);foreach(var n in names)w.Write(n);
                    w.Write((ushort)design.parts.Count);
                    foreach(var p in design.parts){
                        w.Write((byte)names.IndexOf(p.part));w.Write(checked((sbyte)p.cell.x));w.Write(checked((sbyte)p.cell.y));w.Write(checked((sbyte)p.cell.z));
                        w.Write((byte)(p.turn|(p.mirror?32:0)|(p.off?64:0)));w.Write((byte)p.chambers);
                    }
                }
                using(var packed=new MemoryStream()){
                    using(var zip=new DeflateStream(packed,CompressionLevel.Optimal,true))zip.Write(raw.GetBuffer(),0,(int)raw.Length);
                    return Prefix+Convert.ToBase64String(packed.ToArray());
                }
            }
        }

        /// <summary>The design a code describes, or null with the reason. Every part it returns fits.</summary>
        public static ShipBlueprint Read(string code,out string error){
            error=null;code=code?.Trim();
            if(!Is(code)){error="That is not a ship design";return null;}
            if(code.Length>MaximumLength){error="That design is too large";return null;}
            try{
                var bytes=new byte[MaximumBytes+1];int length=0;
                using(var packed=new MemoryStream(Convert.FromBase64String(code.Substring(Prefix.Length))))
                using(var zip=new DeflateStream(packed,CompressionMode.Decompress)){
                    int read;while(length<bytes.Length&&(read=zip.Read(bytes,length,bytes.Length-length))>0)length+=read;
                }
                if(length>MaximumBytes){error="That design is too large";return null;}
                using(var r=new BinaryReader(new MemoryStream(bytes,0,length),Encoding.UTF8)){
                    if(r.ReadByte()!=Format){error="That design is from a newer version";return null;}
                    var design=new ShipBlueprint{name=CleanName(r.ReadString()),stock=ShipBlueprint.Custom};
                    var names=new string[r.ReadByte()];
                    for(int i=0;i<names.Length;i++){names[i]=r.ReadString();if(ShipParts.Find(names[i])==null){error="That design uses a part this version does not have";return null;}}
                    int count=r.ReadUInt16();if(count>MaximumParts){error="That design is too large";return null;}
                    for(int i=0;i<count;i++){
                        string part=names[r.ReadByte()];var cell=new GridCell(r.ReadSByte(),r.ReadSByte(),r.ReadSByte());int bits=r.ReadByte();
                        design.parts.Add(new ShipPart{id=design.next++,part=part,cell=cell,turn=bits&31,mirror=(bits&32)!=0,off=(bits&64)!=0,chambers=r.ReadByte()});
                    }
                    var grid=new ShipGrid(design);
                    if(grid.rejected.Count>0){error="That design is damaged: "+grid.rejected[0];return null;}
                    return design;
                }
            }catch(Exception e) when(e is FormatException||e is IOException||e is InvalidDataException||e is IndexOutOfRangeException||e is ArgumentException){error="That design is damaged";return null;}
        }
    }

    /// <summary>What stands between a design and flight, and what its owner should know.</summary>
    public sealed class ShipDesignReview {
        /// <summary>The ship cannot be used until these are fixed.</summary>
        public readonly List<string> stops=new List<string>();
        /// <summary>It will work, with these shortcomings.</summary>
        public readonly List<string> notes=new List<string>();
        public ShipDeck deck;
        public bool Ready=>stops.Count==0;

        /// <param name="unfinished">Still on the board: judge its reach from where finishing will put it.</param>
        public static ShipDesignReview Of(ShipBlueprint design,bool unfinished=false){
            var reach=new GridCell(0,0,unfinished?-ShipGenerator.Shift(design):0);
            var review=new ShipDesignReview();var stops=review.stops;var notes=review.notes;
            if(design.parts.Count>ShipDesignCode.MaximumParts)stops.Add("Use at most "+ShipDesignCode.MaximumParts+" parts");
            var deck=review.deck=new ShipDeck(design);var grid=deck.grid;stops.AddRange(grid.rejected);
            ShipPart seat=null,hatch=null;int seats=0,hatches=0,gear=0;bool wide=false,low=false;double mass=0,mx=0;
            foreach(var part in design.parts){
                if(grid.Part(part.id)!=part)continue;var spec=ShipParts.Find(part.part);if(spec.kind==ShipPartKind.Cable)continue;
                if(part.part=="cockpit"){seats++;seat??=part;}if(part.part=="hatch"){hatches++;hatch??=part;}if(part.part=="gear")gear++;
                double x=0;int cells=0;
                foreach(var cell in ShipGrid.Cells(part)){var at=ShipDeck.Centre(cell);x+=at.x;cells++;low|=cell.y<-1;wide|=ShipGenerator.OutsideEnvelope(cell+reach);}
                mass+=spec.mass;mx+=spec.mass*x/cells;
            }
            if(low)stops.Add("Nothing may sit lower than one cell under the main deck: it would be in the ground");
            if(wide)stops.Add("The ship is too big: nothing may be more than "+ShipGenerator.Envelope+" m from its middle");
            if(seat==null)stops.Add("Add a cockpit");
            else if(seat.cell.y!=0||seat.turn!=0)stops.Add("The cockpit must be on the main deck, facing forward");
            else if(!deck.cockpit.powered)stops.Add("The cockpit has no power: run a conduit to it from a reactor");
            if(seats>1)notes.Add("The ship is flown from the first cockpit placed");
            if(hatch==null)stops.Add("Add a boarding hatch");
            else if(hatches>1)stops.Add("Use only one boarding hatch");
            else if(hatch.cell.x!=0||hatch.cell.y!=0||hatch.turn!=0)stops.Add("The boarding hatch must be on the centreline of the main deck, facing aft");
            else {
                for(int z=1;z<=3;z++)for(int y=-1;y<=0;y++)if(grid.Solid(hatch.cell+new GridCell(0,y,-z))!=null){stops.Add("Keep three cells clear behind the boarding hatch for its ramp");y=1;z=4;}
                if(!deck.access.hasInner)notes.Add("There is no room ahead of the hatch, so it has no airlock and opening it vents the cabin");
            }
            if(deck.berths.Count==0)stops.Add("Add a corridor, cargo bay, habitat or quarters for people to stand in");
            foreach(var problem in grid.Problems()){
                if(grid.rejected.Contains(problem)||problem=="Add a cockpit or bridge"||problem=="Add an airlock")continue;
                (problem.Contains("not attached")||problem.Contains("fires into")||problem.Contains("empty")?stops:notes).Add(problem);
            }
            if(deck.ForwardThrust<=0)stops.Add("Nothing pushes the ship forward: add a powered engine facing aft");
            else if(deck.ThrustScale<ShipGenerator.LeastThrust)notes.Add("The engines are weak for this weight");
            if(gear==0)notes.Add("There is no landing gear");
            if(!deck.hasNavigationTable)notes.Add("There is no navigation room or bridge, so no autopilot, warp courses or folds");
            if(mass>0&&Math.Abs(mx/mass)>.75)notes.Add("The weight is off centre");
            if(seat!=null){
                bool blocked=false;for(int x=-1;x<=1;x++)for(int y=0;y<=1;y++)for(int z=3;z<=8;z++)blocked|=grid.Solid(seat.cell+new GridCell(x,y,z))!=null;
                if(blocked)notes.Add("Something blocks the pilot's view");
            }
            // Walking the ship only means something once it has a way in and a way to fly it.
            if(!wide&&seat!=null&&hatch!=null&&hatch.cell.y==0&&seat.cell.y==0){
                string cockpit=ShipParts.Find("cockpit").title+" at "+seat.cell;
                foreach(var lost in ShipGenerator.Unreachable(deck))(lost.StartsWith(cockpit,StringComparison.Ordinal)?stops:notes).Add(lost);
            }
            return review;
        }
    }

    /// <summary>One ship on the drawing board: edits, symmetry and undo. Every edit either happens whole or not at all.</summary>
    public sealed class ShipDesigner {
        const int Memory=100;
        readonly List<ShipBlueprint> past=new List<ShipBlueprint>(),future=new List<ShipBlueprint>();
        public ShipGrid Grid {get;private set;}
        public ShipBlueprint Design=>Grid.blueprint;
        /// <summary>Repeats every edit on the other side of the centreline.</summary>
        public bool symmetric=true;
        /// <summary>Changes whenever the design does.</summary>
        public int Revision {get;private set;}
        public bool CanUndo=>past.Count>0;public bool CanRedo=>future.Count>0;

        public ShipDesigner(ShipBlueprint design){Grid=new ShipGrid(Copy(design));}

        public static ShipBlueprint Copy(ShipBlueprint from){
            var copy=new ShipBlueprint{name=from.name,stock=ShipBlueprint.Custom};
            foreach(var p in from.parts)copy.parts.Add(new ShipPart{id=copy.next++,part=p.part,cell=p.cell,turn=p.turn,mirror=p.mirror,off=p.off,chambers=p.chambers});
            return copy;
        }
        void Show(ShipBlueprint design){Grid=new ShipGrid(design);Revision++;}
        string Edit(Func<string> change){
            var before=Copy(Design);string error=change();
            if(error!=null){Grid=new ShipGrid(before);return error;}
            past.Add(before);if(past.Count>Memory)past.RemoveAt(0);future.Clear();Revision++;return null;
        }
        public bool Undo(){if(!CanUndo)return false;future.Add(Copy(Design));var back=past[past.Count-1];past.RemoveAt(past.Count-1);Show(back);return true;}
        public bool Redo(){if(!CanRedo)return false;past.Add(Copy(Design));var on=future[future.Count-1];future.RemoveAt(future.Count-1);Show(on);return true;}
        /// <summary>Puts another ship on the board. Undo brings the last one back.</summary>
        public void Open(ShipBlueprint design){Edit(()=>{Grid=new ShipGrid(Copy(design));return null;});}
        public void Rename(string name){Design.name=ShipDesignCode.CleanName(name);}

        /// <summary>The same part on the other side of the centreline.</summary>
        public static ShipPart Twin(ShipPart part)=>new ShipPart{part=part.part,cell=new GridCell(-part.cell.x,part.cell.y,part.cell.z),turn=GridTurn.Reflect(part.turn),mirror=!part.mirror,off=part.off,chambers=part.chambers};
        static bool Share(ShipPart a,ShipPart b){var cells=new HashSet<GridCell>(ShipGrid.Cells(a));foreach(var c in ShipGrid.Cells(b))if(cells.Contains(c))return true;return false;}
        /// <summary>The part standing where this one's twin would be, if it is the same kind of part.</summary>
        ShipPart Opposite(ShipPart part){
            var twin=Twin(part);bool cable=ShipParts.Find(part.part).kind==ShipPartKind.Cable;var cell=twin.cell;
            var found=cable?Grid.Cable(cell):Grid.Solid(cell);return found!=null&&found!=part&&found.part==part.part&&new HashSet<GridCell>(ShipGrid.Cells(found)).SetEquals(ShipGrid.Cells(twin))?found:null;
        }

        /// <summary>Where a part would go, and its twin when symmetry is on and it has one.</summary>
        public List<ShipPart> Plan(string id,GridCell cell,int turn,bool mirror,int chambers=0){
            var part=new ShipPart{part=id,cell=cell,turn=turn,mirror=mirror,chambers=chambers};var list=new List<ShipPart>{part};
            // A part on the centreline is its own twin.
            if(symmetric){var twin=Twin(part);if(!Share(part,twin))list.Add(twin);}
            return list;
        }
        /// <summary>Why a planned part cannot go in, or null.</summary>
        public string Refusal(List<ShipPart> plan){
            if(Design.parts.Count+plan.Count>ShipDesignCode.MaximumParts)return "A design can have at most "+ShipDesignCode.MaximumParts+" parts";
            for(int i=0;i<plan.Count;i++){
                foreach(var cell in ShipGrid.Cells(plan[i]))if(Math.Abs(cell.x)>100||Math.Abs(cell.y)>100||Math.Abs(cell.z)>100)return "Outside the build area";
                string error=Grid.Fits(plan[i]);if(error!=null)return i==0?error:"On the other side: "+error;
            }
            return null;
        }
        /// <summary>Slides a part so one of its cells fills the wanted cell and it fits, trying its own origin first.</summary>
        public GridCell Settle(string id,GridCell wanted,int turn,bool mirror,int chambers=0){
            foreach(var cell in ShipGrid.Cells(new ShipPart{part=id,turn=turn,mirror=mirror})){
                var at=wanted+-cell;if(Refusal(Plan(id,at,turn,mirror,chambers))==null)return at;
            }
            return wanted;
        }
        public string Place(string id,GridCell cell,int turn,bool mirror,int chambers=0)=>Edit(()=>{
            var plan=Plan(id,cell,turn,mirror,chambers);string error=Refusal(plan);if(error!=null)return error;
            foreach(var part in plan)if(Grid.Place(part.part,part.cell,part.turn,part.mirror,out error,part.chambers)==null)return error;
            return null;
        });
        /// <summary>A part, and the matching one across the centreline when symmetry is on.</summary>
        public IEnumerable<ShipPart> WithTwin(ShipPart part){var other=symmetric?Opposite(part):null;yield return part;if(other!=null)yield return other;}
        string Each(int id,Action<ShipPart> change){
            var part=Grid.Part(id);if(part==null)return "Point at a part";
            return Edit(()=>{foreach(var p in new List<ShipPart>(WithTwin(Grid.Part(id))))change(p);return null;});
        }
        public string Remove(int id)=>Each(id,p=>Grid.Remove(p.id));
        /// <summary>Lays the conduits that are missing, as one edit. Nothing already on the board is moved or removed.</summary>
        public ShipWiring Wire(){
            var wiring=ShipWiring.Plan(Design);if(wiring.laid.Count==0)return wiring;
            string error=Design.parts.Count+wiring.laid.Count>ShipDesignCode.MaximumParts?"There is no room for the conduits: a design can have at most "+ShipDesignCode.MaximumParts+" parts":Edit(()=>{
                foreach(var cell in wiring.laid)if(Grid.Place("cable",cell,ShipWiring.Turn(Grid,cell),false,out var refused)==null)return refused;
                return null;
            });
            if(error!=null){wiring.laid.Clear();wiring.troubles.Clear();wiring.troubles.Add(error);}
            return wiring;
        }
        /// <summary>Fits enough distortion coils to hold the whole ship, then wires everything, as one edit.
        /// Nothing already on the board is moved or removed.</summary>
        public ShipWiring FitWarp(out int coils){
            coils=0;var ring=ShipRing.Plan(Design);int depth=past.Count;
            if(ring.parts.Count>0){
                string error=Design.parts.Count+ring.parts.Count>ShipDesignCode.MaximumParts?"There is no room for a ring: a design can have at most "+ShipDesignCode.MaximumParts+" parts":Edit(()=>{
                    foreach(var p in ring.parts)if(Grid.Place(p.part,p.cell,p.turn,p.mirror,out var refused)==null)return refused;
                    return null;
                });
                if(error!=null)ring.trouble=error;else foreach(var p in ring.parts)if(ShipField.Segments(p.part)>0)coils++;
            }
            var wiring=Wire();
            // The ring and its conduits are one step to undo.
            if(coils>0&&past.Count==depth+2)past.RemoveAt(past.Count-1);
            if(ring.trouble!=null)wiring.troubles.Insert(0,ring.trouble);
            else{var fault=new ShipField(Grid,Grid.Power()).fault;if(fault!=null)wiring.troubles.Add(fault);}
            return wiring;
        }
        internal int Depth=>past.Count;
        internal string Change(Func<string> edit)=>Edit(edit);
        /// <summary>Hangs lift jets under the ship and wires them, as one edit.</summary>
        public void FitLift(out int jets,out string trouble){
            int depth=past.Count;jets=ShipLift.Fit(this,out trouble);
            if(past.Count>depth+1)past.RemoveRange(depth+1,past.Count-depth-1);
            future.Clear();
        }
        /// <summary>Turns a device or switch on or off.</summary>
        public string Toggle(int id){
            var part=Grid.Part(id);if(part==null)return "Point at a part";
            var spec=ShipParts.Find(part.part);if(part.part!="switch"&&!spec.Device)return spec.title+" cannot be switched";
            bool off=!part.off;return Each(id,p=>p.off=off);
        }
        /// <summary>An orientation turned a quarter about one of the ship's axes: 0 is across, 1 is up, 2 is along.</summary>
        public static int Turned(int turn,int axis){
            GridCell Spin(GridCell c)=>axis==0?new GridCell(c.x,-c.z,c.y):axis==1?new GridCell(c.z,c.y,-c.x):new GridCell(-c.y,c.x,c.z);
            return GridTurn.Find(Spin(GridTurn.Up(turn)),Spin(GridTurn.Forward(turn)));
        }
        /// <summary>The orientation nearest to this one that puts a fitting's mount against a surface. Main drives and parts
        /// with no mount keep theirs.</summary>
        public static int Mounted(string id,int turn,bool mirror,GridCell towards){
            var spec=ShipParts.Find(id);if(!spec.Device||spec.ports.Length==0||spec.thrust>0&&id!="thruster")return turn;
            bool Meets(int t){foreach(var port in spec.ports)if(GridTurn.Apply(t,mirror,port).Equals(towards))return true;return false;}
            if(Meets(turn))return turn;
            for(int pass=0;pass<2;pass++)for(int t=0;t<GridTurn.Count;t++)if(Meets(t)&&(pass==1||GridTurn.Up(t).Equals(GridTurn.Up(turn))))return t;
            return turn;
        }
        /// <summary>Moves the finished ship onto its balance point, as the flight model turns it about its origin.</summary>
        public ShipBlueprint Finished()=>ShipGenerator.Centred(Design);
    }
}
