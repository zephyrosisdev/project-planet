using System;
using System.Collections.Generic;

// Fits distortion coils round a ship for a player who would rather not. Pure C#, and deterministic.
namespace MassiveArmy.Industrial {
    public sealed class ShipRing {
        /// <summary>Coils and the framing that carries them, in the order to place them.</summary>
        public readonly List<ShipPart> parts=new List<ShipPart>();
        public int hoops;
        /// <summary>Why no ring fits, or null.</summary>
        public string trouble;
        const int MostHoops=4;

        /// <summary>The hoops that widen the bubble until the whole ship is inside, added to any coils already there.
        /// Changes nothing: the caller places them.</summary>
        public static ShipRing Plan(ShipBlueprint design){
            var result=new ShipRing();var work=ShipDesigner.Copy(design);foreach(var p in work.parts)p.off=false;
            var grid=new ShipGrid(work);
            if(grid.blueprint.parts.Count==0){result.trouble="There is no ship to put a ring round yet";return result;}
            while(true){
                var field=new ShipField(grid,Everything(grid));if(field.Fitted&&field.Encloses)return result;
                if(result.hoops==MostHoops)break;
                var hoop=Best(grid,field);if(hoop==null)break;
                foreach(var p in hoop){grid.Place(p.part,p.cell,p.turn,p.mirror,out _);result.parts.Add(p);}
                result.hoops++;
            }
            result.parts.Clear();result.hoops=0;result.trouble="There is no clear space round the ship for a big enough ring. Shorten the ship, or leave a gap round its middle";return result;
        }
        /// <summary>Finishes the warp ring of a ship that has coils but cannot warp with them, wherever the ship is. Only adds
        /// parts, round the ones already there, so nobody aboard is moved. Returns what was done, or null.</summary>
        public static string Upgrade(IndustrialAuthority authority,ShipAssembly ship){
            var actor=authority.World.Actor(ship.owner);if(actor==null||!ship.Grid||ship.blueprint.stock!=ShipBlueprint.Custom)return null;
            var before=ship.Deck.field;if(!before.Fitted||before.fault==null)return null;
            var board=new ShipDesigner(ship.blueprint);var wiring=board.FitWarp(out int coils);var after=new ShipField(board.Grid,board.Grid.Power());
            if(after.fault!=null)return "Ship "+ship.id+" still cannot warp: "+string.Join("; ",wiring.troubles);
            var result=authority.Execute(actor.id,new IndustrialCommand{kind="ship-design",item=ShipDesignCode.Write(board.Design),sequence=actor.lastSequence+1});
            return result.accepted?$"Ship {ship.id} can warp: {coils} coils and {wiring.laid.Count} conduits added, bubble {after.radius:0} m round {after.reach:0} m":"Ship "+ship.id+": "+result.message;
        }
        /// <summary>A power report with every part running, to size the bubble before the wiring exists.</summary>
        static ShipPowerReport Everything(ShipGrid grid){var r=new ShipPowerReport();foreach(var p in grid.blueprint.parts)r.powered.Add(p.id);return r;}

        static List<ShipPart> Best(ShipGrid grid,ShipField field){
            var shut=new HashSet<GridCell>();var hull=new List<GridCell>();var rings=new HashSet<int>();
            int wide=0,high=0,first=int.MaxValue,last=int.MinValue,crew=int.MaxValue;
            foreach(var p in grid.blueprint.parts){
                var spec=ShipParts.Find(p.part);if(grid.Part(p.id)!=p||spec.kind==ShipPartKind.Cable)continue;
                bool coil=ShipField.Segments(p.part)>0;
                foreach(var c in ShipGrid.Cells(p)){
                    hull.Add(c);first=Math.Min(first,c.z);last=Math.Max(last,c.z);if(coil)rings.Add(c.z);else{wide=Math.Max(wide,Math.Abs(c.x));high=Math.Max(high,c.y);}
                    if(spec.thrust<=0)continue;
                    // Clear of the flame as well as of what the rules forbid.
                    var away=GridTurn.Apply(p.turn,p.mirror,spec.exhaust);var at=c;for(int i=0;i<(spec.thrust>50000?8:4);i++){at+=away;shut.Add(at);}
                }
                if(p.part=="hatch"){var aft=-GridTurn.Forward(p.turn);var at=p.cell;for(int i=0;i<3;i++){at+=aft;shut.Add(at);shut.Add(at+new GridCell(0,-1,0));}}
                // Never round the flight deck or its windows.
                if(p.part=="cockpit"||p.part=="station"||p.part=="canopy"||p.part=="panorama")foreach(var c in ShipGrid.Cells(p))crew=Math.Min(crew,c.z-1);
                if(p.part=="cockpit")for(int x=-1;x<=1;x++)for(int y=0;y<=1;y++)for(int z=1;z<=8;z++)shut.Add(p.cell+new GridCell(x,y,z));
            }
            var was=ShipDesignReview.Of(grid.blueprint,true);var found=new List<(bool closed,double score,List<ShipPart> parts)>();
            for(int z=first+1;z<Math.Min(last,crew);z++){
                bool near=false;for(int d=-2;d<=2;d++)near|=rings.Contains(z+d);if(near)continue;
                for(int half=3;half<=wide+3;half++)for(int top=2;top<=Math.Max(2,high+2);top++){
                    var hoop=Hoop(grid,shut,half,top,z);if(hoop==null)continue;
                    double weight=field.powered,x=field.x*weight,y=field.y*weight,mz=field.z*weight;int framing=0;
                    foreach(var p in hoop){
                        int size=ShipField.Segments(p.part);if(size==0){framing++;continue;}
                        int n=0;double cx=0,cy=0,cz=0;foreach(var c in ShipGrid.Cells(p)){var at=ShipDeck.Centre(c);cx+=at.x;cy+=at.y;cz+=at.z;n++;}
                        x+=cx/n*size;y+=cy/n*size;mz+=cz/n*size;weight+=size;
                    }
                    x/=weight;y/=weight;mz/=weight;double reach=0;
                    void Far(GridCell c){var at=ShipDeck.Centre(c);double dx=Math.Abs(at.x-x)+1.5,dy=Math.Abs(at.y-y)+1.5,dz=Math.Abs(at.z-mz)+1.5;reach=Math.Max(reach,dx*dx+dy*dy+dz*dz);}
                    foreach(var c in hull)Far(c);foreach(var p in hoop)foreach(var c in ShipGrid.Cells(p))Far(c);
                    double over=weight*ShipField.RadiusPerSegment-Math.Sqrt(reach);bool closed=over>=0;
                    // The lightest hoop that finishes the job, or else the one that leaves least to do.
                    found.Add((closed,closed?hoop.Count+framing*.5+Math.Abs(mz-(first+last)*1.5)*.5:-over,hoop));
                }
            }
            found.Sort((a,b)=>a.closed!=b.closed?(a.closed?-1:1):a.score!=b.score?a.score.CompareTo(b.score):a.parts[0].cell.z.CompareTo(b.parts[0].cell.z));
            for(int i=0;i<found.Count&&i<40;i++)if(Harmless(grid,was,found[i].parts))return found[i].parts;
            return null;
        }
        /// <summary>Whether a ship is no worse for a hoop: nothing newly stops it flying, and the pilot sees as well as before.</summary>
        static bool Harmless(ShipGrid grid,ShipDesignReview was,List<ShipPart> hoop){
            var trial=new ShipGrid(ShipDesigner.Copy(grid.blueprint));foreach(var p in hoop)if(trial.Place(p.part,p.cell,p.turn,p.mirror,out _)==null)return false;
            var now=ShipDesignReview.Of(trial.blueprint,true);
            foreach(var stop in now.stops)if(!was.stops.Contains(stop))return false;
            foreach(var note in now.notes)if((note.Contains("blocks")||note.Contains("reach")||note.Contains("walked"))&&!was.notes.Contains(note))return false;
            return true;
        }

        static readonly GridCell Down=new GridCell(0,-1,0),Fore=new GridCell(0,0,1),Starboard=new GridCell(1,0,0);
        /// <summary>One hoop in the plane across the ship at z, with framing to the hull, or null if something is in the way.</summary>
        static List<ShipPart> Hoop(ShipGrid grid,HashSet<GridCell> shut,int half,int top,int z){
            var list=new List<ShipPart>();var own=new HashSet<GridCell>();
            bool Free(GridCell c)=>grid.Solid(c)==null&&!shut.Contains(c)&&!own.Contains(c);
            bool Add(string part,int x,int y,int turn,bool mirror){
                var p=new ShipPart{part=part,cell=new GridCell(x,y,z),turn=turn,mirror=mirror};
                foreach(var c in ShipGrid.Cells(p))if(!Free(c))return false;
                if(grid.Fits(p)!=null)return false;
                foreach(var c in ShipGrid.Cells(p))own.Add(c);list.Add(p);return true;
            }
            int over=GridTurn.Find(Down,Fore),side=GridTurn.Find(Starboard,Fore);
            if(!Add("coil-corner",half,top,over,false)||!Add("coil-corner",-half,top,GridTurn.Reflect(over),true)||!Add("coil-corner",-half,-1,0,false)||!Add("coil-corner",half,-1,0,true))return null;
            for(int x=0;x<=half-2;x++)if(!Add("coil",x,top,0,false)||x>0&&!Add("coil",-x,top,0,false))return null;
            for(int y=1;y<=top-2;y++)if(!Add("coil",half,y,side,false)||!Add("coil",-half,y,side,false))return null;
            // Below, a hoop may stop short of the keel, the ramp or the landing gear: the coils join over the top.
            for(int x=half-2;x>=0;x--){
                if(!Free(new GridCell(x,-1,z))||!Free(new GridCell(-x,-1,z)))break;
                if(!Add("coil",x,-1,0,false)||x>0&&!Add("coil",-x,-1,0,false))return null;
            }
            // Framing: along the shortest clear row to both flanks, or straight down from the top.
            List<GridCell> best=null;
            for(int y=0;y<top;y++){
                var row=new List<GridCell>();bool met=false;
                for(int x=half-1;x>=0&&!met;x--){
                    var a=new GridCell(x,y,z);var b=new GridCell(-x,y,z);if(own.Contains(a))continue;
                    var one=grid.Solid(a);var two=grid.Solid(b);if(one!=null&&two!=null){met=Holds(one)&&Holds(two);break;}
                    if(!Free(a)||!Free(b))break;row.Add(a);if(x>0)row.Add(b);
                }
                if(met&&(best==null||row.Count<best.Count))best=row;
            }
            var post=new List<GridCell>();
            for(int y=top-1;y>=-1;y--){var c=new GridCell(0,y,z);var under=grid.Solid(c);if(under!=null){if(Holds(under)&&(best==null||post.Count<best.Count))best=post;break;}if(!Free(c))break;post.Add(c);}
            if(best==null)return null;
            foreach(var c in best)if(!Add("truss",c.x,c.y,0,false))return null;
            return list;
        }
        static bool Holds(ShipPart p)=>ShipGrid.Carries(p.part);
    }
}
