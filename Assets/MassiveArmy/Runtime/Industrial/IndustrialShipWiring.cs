using System;
using System.Collections.Generic;

// Runs conduits for a player who would rather not. Pure C#, and deterministic.
namespace MassiveArmy.Industrial {
    public sealed class ShipWiring {
        public readonly List<GridCell> laid=new List<GridCell>();
        /// <summary>Why something is still without power, one line each.</summary>
        public readonly List<string> troubles=new List<string>();

        /// <summary>Works out the conduits that put every device on one network, keeping those already there.
        /// Changes nothing: the caller lays them.</summary>
        public static ShipWiring Plan(ShipBlueprint design)=>new Router(design).Run();

        /// <summary>In a navigation room a riser keeps to the aft corner, clear of the table.</summary>
        public static int Turn(ShipGrid grid,GridCell cell)=>grid.Solid(cell)?.part=="navroom"?GridTurn.Find(new GridCell(0,1,0),new GridCell(0,0,-1)):0;

        sealed class Router {
            readonly ShipGrid grid;readonly ShipWiring result=new ShipWiring();
            readonly HashSet<GridCell> ramp=new HashSet<GridCell>(),exhaust=new HashSet<GridCell>();GridCell low,high;

            public Router(ShipBlueprint design){
                // Switched off parts and open switches count as working, so a route never bypasses a switch.
                var copy=ShipDesigner.Copy(design);foreach(var p in copy.parts)p.off=false;grid=new ShipGrid(copy);
                bool first=true;
                foreach(var p in copy.parts){
                    if(grid.Part(p.id)!=p)continue;var spec=ShipParts.Find(p.part);
                    foreach(var c in ShipGrid.Cells(p)){
                        if(first){low=high=c;first=false;}
                        low=new GridCell(Math.Min(low.x,c.x),Math.Min(low.y,c.y),Math.Min(low.z,c.z));high=new GridCell(Math.Max(high.x,c.x),Math.Max(high.y,c.y),Math.Max(high.z,c.z));
                        if(spec.thrust>0){var away=GridTurn.Apply(p.turn,p.mirror,spec.exhaust);var at=c;for(int i=0;i<4;i++){at+=away;exhaust.Add(at);}}
                    }
                    if(p.part=="hatch"){var aft=-GridTurn.Forward(p.turn);var at=p.cell;for(int i=0;i<3;i++){at+=aft;ramp.Add(at);ramp.Add(at+new GridCell(0,-1,0));}}
                }
            }

            static bool Wants(ShipPart p)=>ShipParts.Find(p.part).Device;
            static int Order(ShipPart p){var s=ShipParts.Find(p.part);return p.part=="reactor"?0:s.supply>0?1:p.part=="cockpit"?2:s.thrust>50000?3:s.kind==ShipPartKind.Room?4:s.thrust>0?5:6;}
            static string Name(ShipPart p)=>ShipParts.Find(p.part).title+" at "+p.cell;

            public ShipWiring Run(){
                var devices=new List<ShipPart>();foreach(var p in grid.blueprint.parts)if(grid.Part(p.id)==p&&Wants(p))devices.Add(p);
                devices.Sort((a,b)=>{int order=Order(a).CompareTo(Order(b));return order!=0?order:a.id.CompareTo(b.id);});
                if(devices.Count==0){result.troubles.Add("There is nothing to wire yet");return result;}
                var source=devices[0];
                if(ShipParts.Find(source.part).supply<=0){result.troubles.Add("Add a reactor first: there is no power source to wire to");return result;}
                var power=grid.Power();var stuck=new Dictionary<string,int>();var why=new Dictionary<string,string>();var kinds=new List<string>();
                foreach(var device in devices){
                    if(device==source||power.network[device.id]==power.network[source.id])continue;
                    if(Route(power,source,device))power=grid.Power();
                    else{
                        // One line for each kind of part, however many are stuck.
                        string kind=ShipParts.Find(device.part).title;if(!stuck.TryGetValue(kind,out int n)){kinds.Add(kind);why[kind]=Name(device)+Blocked(device);}
                        stuck[kind]=n+1;
                    }
                }
                if(power.starved.Count>0){
                    double each=ShipParts.Find("reactor").supply;int more=Math.Max(1,(int)Math.Ceiling((power.demand-power.supply)/each));
                    result.troubles.Add($"Not enough power: {power.supply:0} kW made, {power.demand:0} kW needed. Add {more} more reactor{(more==1?"":"s")}, then auto-wire again");
                }
                foreach(var kind in kinds)result.troubles.Add(why[kind]+(stuck[kind]>1?$" ({stuck[kind]-1} more like it)":""));
                return result;
            }
            string Blocked(ShipPart device){
                foreach(var goal in Goals(device))if(Cost(goal)>=0)return ": no way through to it. Leave a gap or use open framing on the way";
                foreach(var goal in Goals(device)){var solid=grid.Solid(goal);if(solid!=null)return ": its plug faces "+ShipParts.Find(solid.part).title.ToLowerInvariant()+" at "+goal+". Put a room, hull or open framing there";}
                return ": its plug has no room for a conduit";
            }

            /// <summary>Cells where a conduit joins a device.</summary>
            List<GridCell> Goals(ShipPart p){
                var goals=new List<GridCell>();var spec=ShipParts.Find(p.part);var own=new HashSet<GridCell>(ShipGrid.Cells(p));
                if(spec.kind==ShipPartKind.Room){if(p.part=="navroom")goals.Add(p.cell);else goals.AddRange(own);}
                foreach(var cell in own){
                    if(spec.ports.Length==0){foreach(var d in ShipParts.Faces)if(!own.Contains(cell+d))goals.Add(cell+d);}
                    else foreach(var port in spec.ports){var at=cell+GridTurn.Apply(p.turn,p.mirror,port);if(!own.Contains(at))goals.Add(at);}
                }
                return goals;
            }
            /// <summary>What a conduit costs in a cell: rooms, framing and hull hide it, open space shows it. Below zero is forbidden.</summary>
            int Cost(GridCell c){
                if(grid.Cable(c)!=null)return 0;
                if(c.x<low.x-1||c.y<low.y-1||c.z<low.z-1||c.x>high.x+1||c.y>high.y+1||c.z>high.z+1)return -1;
                var p=grid.Solid(c);
                if(p==null)return ramp.Contains(c)||c.y<-1?-1:exhaust.Contains(c)?60:14;
                if(p.part=="truss")return 2;
                if(grid.Buried(c))return ShipGrid.Carries(p.part)?4:-1;
                if(ShipParts.Find(p.part).kind!=ShipPartKind.Room||p.part=="stairs")return -1;
                return p.part=="garage"?9:p.part=="cockpit"||p.part=="hatch"?4:p.part=="corridor"?2:3;
            }
            /// <summary>Every cell where a conduit would be on this network, by the cells it already has and its devices' plugs.</summary>
            HashSet<GridCell> Cells(ShipPowerReport power,int network){
                var cells=new HashSet<GridCell>();
                foreach(var p in grid.blueprint.parts){
                    if(!power.network.TryGetValue(p.id,out int on)||on!=network)continue;
                    if(ShipParts.Find(p.part).kind==ShipPartKind.Cable)cells.Add(p.cell);else if(Wants(p))foreach(var g in Goals(p))if(Cost(g)>=0)cells.Add(g);
                }
                return cells;
            }
            bool Route(ShipPowerReport power,ShipPart source,ShipPart device){
                var want=Cells(power,power.network[device.id]);if(want.Count==0)return false;
                var best=new Dictionary<GridCell,int>();var from=new Dictionary<GridCell,GridCell>();var buckets=new List<List<GridCell>>();
                void Push(GridCell c,int cost,GridCell? parent){
                    if(best.TryGetValue(c,out int have)&&have<=cost)return;best[c]=cost;if(parent.HasValue)from[c]=parent.Value;
                    while(buckets.Count<=cost)buckets.Add(new List<GridCell>());buckets[cost].Add(c);
                }
                foreach(var c in Cells(power,power.network[source.id]))Push(c,Cost(c),null);
                for(int cost=0;cost<buckets.Count;cost++)for(int i=0;i<buckets[cost].Count;i++){
                    var c=buckets[cost][i];if(best[c]!=cost)continue;
                    if(want.Contains(c)){
                        while(true){
                            if(grid.Cable(c)==null){if(grid.Place("cable",c,Turn(grid,c),false,out _)==null)return false;result.laid.Add(c);}
                            if(!from.TryGetValue(c,out var before))return true;c=before;
                        }
                    }
                    foreach(var d in ShipParts.Faces){var next=c+d;int step=Cost(next);if(step>=0)Push(next,cost+step+(d.y!=0?2:0),c);}
                }
                return false;
            }
        }
    }
}
