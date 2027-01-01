using System;
using System.Collections.Generic;

// Hangs lift jets under a ship for a player who would rather not place them. Pure C#, and deterministic.
namespace MassiveArmy.Industrial {
    public static class ShipLift {
        /// <summary>Extra climb worth having, as a share of the starting ship's forward acceleration.</summary>
        public const double Wanted=.6;
        const int MostSets=3,Trials=24;
        public static bool Jet(string part)=>part=="lift"||part=="lift-heavy";

        /// <summary>Adds sets of four, a pair ahead of the balance point and a pair behind it, until the ship climbs well
        /// or runs out of room or power. Wires them too. Returns how many jets were added and why it stopped short.</summary>
        internal static int Fit(ShipDesigner board,out string trouble){
            int added=0;trouble=null;
            for(int set=0;set<MostSets;set++){
                var deck=new ShipDeck(board.Design);if(deck.LiftScale>=Wanted)return added;
                int n=0;foreach(string part in deck.mass>260000?new[]{"lift-heavy","lift"}:new[]{"lift"})if((n=Set(board,part))>0)break;
                if(n==0){if(added==0)trouble="There is no clear place under the hull for lift jets, or no power to spare for them";break;}
                added+=n;
            }
            return added;
        }
        static int Set(ShipDesigner board,string id){
            var grid=board.Grid;var spec=ShipParts.Find(id);var was=ShipDesignReview.Of(board.Design,true);var before=grid.Power();
            if(before.supply-before.demand<spec.demand*4)return 0;
            var shut=new HashSet<GridCell>();double mass=0,balance=0;
            foreach(var p in board.Design.parts){
                if(grid.Part(p.id)!=p)continue;var s=ShipParts.Find(p.part);int count=0;double z=0;
                foreach(var c in ShipGrid.Cells(p)){
                    z+=c.z;count++;
                    if(s.thrust>0){var away=GridTurn.Apply(p.turn,p.mirror,s.exhaust);var at=c;for(int i=0;i<(s.thrust>50000?8:4);i++){at+=away;shut.Add(at);}}
                    // The boarding ramp, and the way out of the vehicle bay.
                    if(p.part=="hatch")for(int i=1;i<=4;i++)for(int x=-1;x<=1;x++)shut.Add(c+new GridCell(x,-1,-i));
                    if(p.part=="garage")for(int i=1;i<=4;i++)shut.Add(c+new GridCell(0,0,i));
                }
                mass+=s.mass;balance+=s.mass*z/count;
            }
            balance/=Math.Max(1,mass);
            var fore=new List<(GridCell cell,double arm)>();var aft=new List<(GridCell cell,double arm)>();
            foreach(var p in board.Design.parts){
                var kind=ShipParts.Find(p.part).kind;if(grid.Solid(p.cell)!=p||kind==ShipPartKind.Cable)continue;
                foreach(var c in ShipGrid.Cells(p)){
                    var at=c+new GridCell(0,-1,0);if(at.x<1||at.y<-1||!Clear(grid,shut,at,spec))continue;
                    double arm=at.z+(spec.sz-1)*.5-balance;(arm>0?fore:aft).Add((at,Math.Abs(arm)));
                }
            }
            var found=new List<(double score,GridCell a,GridCell b)>();
            foreach(var a in fore)foreach(var b in aft)found.Add((Math.Abs(a.arm-b.arm)*3-Math.Min(8,a.arm+b.arm)*.5-Math.Min(4,Math.Min(a.cell.x,b.cell.x))*.4+Math.Abs(a.cell.x-b.cell.x)*.3,a.cell,b.cell));
            found.Sort((p,q)=>p.score!=q.score?p.score.CompareTo(q.score):Order(p.a,q.a)!=0?Order(p.a,q.a):Order(p.b,q.b));
            for(int i=0;i<found.Count&&i<Trials;i++){
                if(found[i].score>4)break;
                string error=board.Change(()=>{
                    foreach(var cell in new[]{found[i].a,found[i].b}){board.Grid.Mirrored(id,cell,0,out var refused);if(refused!=null)return refused;}
                    return null;
                });
                if(error!=null)continue;
                int depth=board.Depth;board.Wire();var power=board.Grid.Power();var now=ShipDesignReview.Of(board.Design,true);
                bool good=now.stops.TrueForAll(was.stops.Contains)&&now.notes.TrueForAll(was.notes.Contains);
                foreach(var p in board.Design.parts)if(Jet(p.part))good&=p.off||power.powered.Contains(p.id);
                foreach(int lit in before.powered)good&=power.powered.Contains(lit);
                if(good)return 4;
                while(board.Depth>=depth)board.Undo();
            }
            return 0;
        }
        static int Order(GridCell a,GridCell b)=>a.z!=b.z?a.z.CompareTo(b.z):a.x!=b.x?a.x.CompareTo(b.x):a.y.CompareTo(b.y);
        /// <summary>Free space for the jet and its mirror twin, something to hang from, and open air under both.</summary>
        static bool Clear(ShipGrid grid,HashSet<GridCell> shut,GridCell at,ShipPartSpec spec){
            for(int side=-1;side<=1;side+=2){
                int held=0;
                for(int x=0;x<spec.sx;x++)for(int z=0;z<spec.sz;z++){
                    var c=new GridCell((at.x+x)*side,at.y,at.z+z);
                    if(grid.Solid(c)!=null||grid.Cable(c)!=null||shut.Contains(c))return false;
                    for(int i=1;i<=8;i++)if(grid.Solid(c+new GridCell(0,-i,0))!=null)return false;
                    var over=grid.Solid(c+new GridCell(0,1,0));if(over!=null&&(ShipGrid.Carries(over.part)||over.part=="wing"))held++;
                }
                if(held*2<spec.sx*spec.sz)return false;
            }
            return true;
        }
        /// <summary>Gives a player's own ship lift jets where it is. Only adds parts, so nobody aboard is moved. Returns what was done, or null.</summary>
        public static string Upgrade(IndustrialAuthority authority,ShipAssembly ship){
            var actor=authority.World.Actor(ship.owner);if(actor==null||!ship.Grid||ship.blueprint.stock!=ShipBlueprint.Custom||ship.blueprint.parts.Exists(p=>Jet(p.part)))return null;
            var board=new ShipDesigner(ship.blueprint);board.FitLift(out int jets,out var trouble);
            if(jets==0)return "Ship "+ship.id+" has no lift jets: "+trouble;
            var result=authority.Execute(actor.id,new IndustrialCommand{kind="ship-design",item=ShipDesignCode.Write(board.Design),sequence=actor.lastSequence+1});
            return result.accepted?$"Ship {ship.id} was given {jets} lift jets":"Ship "+ship.id+": "+result.message;
        }
    }
}
