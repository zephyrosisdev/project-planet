using System;
using System.IO;
using System.Xml.Serialization;
using MassiveArmy.Industrial;

static class ShipGridChecks {
    public static void Run(Action<bool,string> check){
        var grid=new ShipGrid(new ShipBlueprint());string error;
        GridCell At(int x,int y,int z)=>new GridCell(x,y,z);
        var reactor=grid.Place("reactor",At(0,0,0),0,false,out error);
        check(reactor!=null&&grid.Place("armour",At(0,0,0),0,false,out error)==null,"Two parts cannot share a cell");
        check(grid.Place("engine",At(0,0,-3),0,false,out error)!=null&&grid.Solid(At(0,0,-2))!=null,"A two-cell engine occupies both cells");
        var engine=grid.Solid(At(0,0,-2));
        check(grid.Power().unwired.Contains(engine.id),"A drive with no conduit gets no power");
        var link=grid.Place("cable",At(0,0,-1),0,false,out error);
        var power=grid.Power();
        check(link!=null&&power.powered.Contains(engine.id)&&power.live.Contains(link.id),"A conduit from the reactor powers the drive and lights up");
        check(power.thrust[4]==ShipParts.Find("engine").thrust,"A powered aft engine pushes the ship forward");
        grid.Remove(link.id);var breaker=grid.Place("switch",At(0,0,-1),0,false,out error);breaker.off=true;
        check(!grid.Power().powered.Contains(engine.id),"An open switch breaks the circuit");
        breaker.off=false;check(grid.Power().powered.Contains(engine.id),"Closing the switch restores it");
        check(grid.Place("cable",At(0,0,-2),0,false,out error)==null,"Conduits cannot pass through machinery");
        check(grid.Place("cable",At(0,0,0),0,false,out error)!=null,"Conduits run through rooms");

        // A shortage sheds the least important systems first.
        var short_=new ShipGrid(new ShipBlueprint());
        short_.Place("battery",At(0,0,0),0,false,out error);short_.Place("cable",At(0,0,1),0,false,out error);
        var shield=short_.Place("shield",At(0,1,1),0,false,out error);
        check(shield!=null&&short_.Power().powered.Contains(shield.id),"A battery alone carries a shield");
        var jet=short_.Place("thruster",At(0,0,2),GridTurn.Find(At(0,1,0),At(0,0,-1)),false,out error);
        var other=short_.Place("thruster",At(1,0,1),GridTurn.Find(At(0,1,0),At(-1,0,0)),false,out error);
        var lean=short_.Power();
        check(jet!=null&&other!=null&&lean.powered.Contains(jet.id)&&lean.powered.Contains(other.id)&&lean.starved.Contains(shield.id),"A shortage sheds the shield before the thrusters");

        check(GridTurn.Reflect(GridTurn.Reflect(5))==5,"Mirroring an orientation twice restores it");
        var twin=new ShipGrid(new ShipBlueprint());twin.Mirrored("wing",At(1,0,0),0,out error);
        check(error==null&&twin.blueprint.parts.Count==2&&twin.Solid(At(-3,0,2))!=null&&twin.Solid(At(3,0,2))!=null,"Symmetry places a mirrored wing on each side");

        var rooms=new ShipGrid(new ShipBlueprint());
        var a=rooms.Place("corridor",At(0,0,0),0,false,out error);rooms.Place("corridor",At(0,0,1),0,false,out error);rooms.Place("quarters",At(1,0,0),0,false,out error);
        check(rooms.Face(a,a.cell,At(0,0,1))==ShipFace.Open&&rooms.Face(a,a.cell,At(1,0,0))==ShipFace.Doorway&&rooms.Face(a,a.cell,At(-1,0,0))==ShipFace.Exposed,"Rooms open into like rooms, take doors to others and clad their outer walls");

        foreach(var name in ShipDesigns.Names){
            var design=ShipDesigns.Create(name);var built=new ShipGrid(design);
            check(built.Problems().Count==0,name+" passes the construction rules: "+string.Join("; ",built.Problems()));
            var serializer=new XmlSerializer(typeof(ShipBlueprint));var text=new StringWriter();serializer.Serialize(text,design);
            var copy=new ShipGrid((ShipBlueprint)serializer.Deserialize(new StringReader(text.ToString())));
            var before=built.Power();var after=copy.Power();
            check(copy.rejected.Count==0&&copy.blueprint.parts.Count==design.parts.Count&&copy.Mass()==built.Mass()&&after.used==before.used&&after.powered.Count==before.powered.Count,name+" survives a save and reload");
        }
        var drives=new ShipGrid(new ShipBlueprint());
        check(drives.Place("engine",At(0,0,0),0,false,out error,3)!=null&&drives.Place("ion",At(3,0,0),0,false,out error)!=null&&drives.Place("fusion",At(6,0,0),0,false,out error,7)!=null,"Drives accept the chamber counts they are made with");
        check(drives.Place("engine",At(0,3,0),0,false,out error,4)==null&&drives.Place("corridor",At(0,3,0),0,false,out error,1)==null,"Other chamber counts are refused");
        {
            var serializer=new XmlSerializer(typeof(ShipBlueprint));var text=new StringWriter();serializer.Serialize(text,drives.blueprint);
            var copy=((ShipBlueprint)serializer.Deserialize(new StringReader(text.ToString()))).parts;
            check(copy[0].chambers==3&&copy[1].chambers==0&&copy[2].chambers==7&&System.Text.RegularExpressions.Regex.Matches(text.ToString(),"<chambers>").Count==2,"Chamber counts survive saving, and the usual count is not written");
        }
        foreach(var id in new[]{"ion","fusion"}){
            var rig=new ShipGrid(new ShipBlueprint());int depth=ShipParts.Find(id).sz;rig.Place("reactor",At(0,0,depth),0,false,out error);rig.Place("reactor",At(0,0,depth+1),0,false,out error);rig.Place("cable",At(0,0,depth),0,false,out error);rig.Place("cable",At(0,0,depth+1),0,false,out error);
            var drive=rig.Place(id,At(0,0,0),0,false,out error);var push=rig.Power();check(drive!=null&&push.powered.Contains(drive.id)&&push.thrust[4]==ShipParts.Find(id).thrust,id+" drive pushes the ship forward when wired");
        }
        {
            // A square ring round a reactor, one conduit to one coil.
            ShipGrid Ringed(out ShipPart feed){
                var ship=new ShipGrid(new ShipBlueprint());string e;ship.Place("reactor",At(0,0,0),0,false,out e);
                check(ship.Place("coil-corner",At(-2,-1,0),0,false,out e)!=null,"A coil bend fits "+e);ship.Place("coil-corner",At(2,-1,0),0,true,out e);
                int over=GridTurn.Find(At(0,-1,0),At(0,0,1));ship.Place("coil-corner",At(2,2,0),over,false,out e);ship.Place("coil-corner",At(-2,2,0),over,true,out e);
                ship.Place("coil",At(0,2,0),0,false,out e);ship.Place("coil",At(0,-1,0),0,false,out e);feed=ship.Place("cable",At(1,0,0),0,false,out e);return ship;
            }
            var ring=Ringed(out var feed);
            // The inside corner of the top bend is free, and the conduit runs to the coil beside it.
            var field=new ShipField(ring,ring.Power());
            check(ring.Power().unwired.Count==0&&field.segments==10&&field.powered==10,"One conduit feeds every coil that touches the next");
            check(field.fault==null&&field.radius==30&&field.Encloses,"A powered ring holds a ship inside its bubble");
            ring.Place("armour",At(0,0,12),0,false,out error);field=new ShipField(ring,ring.Power());
            check(!field.Encloses&&field.fault.Contains("sticks")&&ring.Part(field.farthest).part=="armour","A ship that sticks out of its bubble cannot warp, and the part is named");
            foreach(var part in ring.blueprint.parts)if(part.part=="coil")part.off=true;
            check(new ShipField(ring,ring.Power()).radius<30,"Fewer powered coils make a smaller bubble");
            ring=Ringed(out feed);ring.Remove(feed.id);check(new ShipField(ring,ring.Power()).fault.Contains("no power"),"A ring with no conduit cannot warp");
            check(new ShipField(new ShipGrid(ShipDesigns.Create("fighter")),new ShipGrid(ShipDesigns.Create("fighter")).Power()).fault.Contains("No distortion ring"),"A ship without a ring cannot warp");
            var stock=new ShipDeck(ShipDesigns.Create("explorer")).field;
            check(stock.fault==null&&stock.chargeSeconds<=ShipField.QuickestCharge,$"The starting ship warps: bubble {stock.radius:0.0} m, ship {stock.reach:0.0} m, {stock.spare:0} kW spare, {stock.chargeSeconds:0.0} s "+stock.fault);
        }
        {
            // Generated ships. Each role runs through every size and style; seeds do not depend on each other.
            string One(ShipBlueprint b){using var w=new StringWriter();new XmlSerializer(typeof(ShipBlueprint)).Serialize(w,b);return w.ToString();}
            foreach(ShipRole role in Enum.GetValues(typeof(ShipRole))){
                int made=0,hardest=0;string wrong=null;var shapes=new System.Collections.Generic.HashSet<string>();
                System.Threading.Tasks.Parallel.For(0,1000,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},seed=>{
                    var brief=new ShipBrief(role,(ShipSize)(seed%3),(ShipStyle)(seed/3%5),seed);string fault=null;int tries=0;string shape=null;
                    try{
                        var ship=ShipGenerator.Create(brief,out tries,out _);var faults=ShipGenerator.Faults(ship);if(faults.Count>0)fault=faults[0];
                        if(ship.stock!=ShipBlueprint.Custom)fault="not marked as custom";
                        shape=ship.parts.Count+":"+string.Join(",",ship.parts.ConvertAll(p=>p.part+p.cell));
                    }catch(Exception e){fault=e.Message;}
                    lock(shapes){made++;hardest=Math.Max(hardest,tries);if(shape!=null)shapes.Add(shape);if(fault!=null)wrong??=brief+": "+fault;}
                });
                check(made==1000&&wrong==null,$"1,000 generated {role} ships pass every rule, walk and flight check (at most {hardest} layouts tried) {wrong}");
                check(shapes.Count>(role==ShipRole.Fighter?250:600),$"Different seeds give different {role} ships ({shapes.Count} of 1,000)");
            }
            var first=new ShipBrief(ShipRole.Explorer,ShipSize.Large,ShipStyle.Exotic,77);string written=One(ShipGenerator.Create(first));
            check(written==One(ShipGenerator.Create(first)),"The same brief gives the same ship");
            check(ShipBrief.TryParse(first.ToString(),out var read)&&read.ToString()==first.ToString()&&!ShipBrief.TryParse("explorer/9/exotic/1",out _)&&!ShipBrief.TryParse("",out _),"A brief survives being written down, and nonsense is refused");
            check(ShipBrief.FromWords("exotic FIGHTER 12 large",5,out var said,out _)&&said.ToString()=="fighter/large/exotic/12"&&!ShipBrief.FromWords("banana",5,out _,out var odd)&&odd=="banana"&&ShipBrief.FromWords("",987654321,out _,out _),"Console words are read in any order and unknown ones are named");
            var owned=ShipModules.Starter(1);owned.Refit();long before=owned.revision;
            check(owned.Redesign(first.ToString())&&owned.revision>before&&owned.Deck.grid.blueprint.parts.Count>100,"A ship can be redesigned from a brief");
            string kept=One(owned.blueprint);owned.Refit();check(One(owned.blueprint)==kept,"An update of the starting design leaves a generated ship alone");
            var serializer=new XmlSerializer(typeof(ShipAssembly));using(var text=new StringWriter()){serializer.Serialize(text,owned);var loaded=(ShipAssembly)serializer.Deserialize(new StringReader(text.ToString()));loaded.Refit();check(One(loaded.blueprint)==kept&&ShipGenerator.Faults(loaded.blueprint).Count==0,"A generated ship survives saving and loading");}
            var world=new IndustrialWorld();world.Register(1,default);world.ships.Add(owned);
            var edited=owned.Deck.grid;var spare=owned.blueprint.parts.Find(p=>p.part=="antenna"||p.part=="light"||p.part=="wing"||p.part=="fin"||p.part=="thruster");check(spare!=null&&edited.Remove(spare.id),"Its parts can be taken off like any other ship's");
            var refusedBrief=world.Execute(1,new IndustrialCommand{sequence=1,kind="ship-design",item="no-such-brief"});check(refusedBrief.accepted&&world.Ship(1)==owned,"A recorded brief this version cannot build leaves the ship alone and the save loadable");
            check(world.Execute(1,new IndustrialCommand{sequence=2,kind="ship-design",item="starter"}).accepted&&owned.blueprint.stock==ShipDesigns.StockVersion,"The starting ship can be put back");
        }
        {
            // The designer: what a player does by hand, and what a stranger might send.
            string One(ShipBlueprint b){using var w=new StringWriter();new XmlSerializer(typeof(ShipBlueprint)).Serialize(w,b);return w.ToString();}
            foreach(var name in ShipDesigns.Names){
                var drawn=ShipDesigner.Copy(ShipDesigns.Create(name));string code=ShipDesignCode.Write(drawn);var back=ShipDesignCode.Read(code,out error);
                check(back!=null&&One(back)==One(drawn),$"The {name} survives being written as a design code ({code.Length} characters) {error}");
            }
            int most=0;string bad=null;
            System.Threading.Tasks.Parallel.For(0,250,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},seed=>{
                var ship=ShipGenerator.Create(new ShipBrief((ShipRole)(seed%5),(ShipSize)(seed/5%3),(ShipStyle)(seed/15%5),seed));
                var review=ShipDesignReview.Of(ship);string code=ShipDesignCode.Write(ship);var back=ShipDesignCode.Read(code,out var why);
                lock(ship.GetType()){most=Math.Max(most,code.Length);if(!review.Ready)bad??=ship.name+": "+review.stops[0];if(back==null||One(back)!=One(ship))bad??=ship.name+" code "+why;}
            });
            check(bad==null&&most<ShipDesignCode.MaximumLength/2,$"250 generated ships open in the designer ready to fly, the longest code {most} characters {bad}");

            var board=new ShipDesigner(new ShipBlueprint{name="Hand built"});
            check(!ShipDesignReview.Of(board.Design).Ready,"An empty board is not a ship");
            string Put(string id,int x,int y,int z,int turn=0)=>board.Place(id,At(x,y,z),turn,false);
            var trouble=new System.Collections.Generic.List<string>();void Must(string e){if(e!=null)trouble.Add(e);}
            Must(Put("hatch",0,0,0));Must(Put("corridor",0,0,1));Must(Put("corridor",0,0,2));Must(Put("cockpit",0,0,3));Must(Put("canopy",0,0,4));Must(Put("reactor",1,0,1));Must(Put("navroom",1,0,2));Must(Put("engine",2,0,0));Must(Put("gear",1,-1,2));Must(Put("armour",1,0,3));
            check(trouble.Count==0&&board.Design.parts.Count==15,"Building on one side builds the other "+string.Join("; ",trouble)+" "+board.Design.parts.Count);
            var dark=ShipDesignReview.Of(board.Design);check(dark.stops.Exists(s=>s.Contains("no power"))&&dark.stops.Exists(s=>s.Contains("forward")),"An unwired ship says what is missing: "+string.Join("; ",dark.stops));
            foreach(int z in new[]{1,2,3})Must(Put("cable",0,0,z));// The engine's plug faces forward, so its conduit comes out through the side room.
            Must(Put("cable",1,0,1));Must(Put("cable",1,0,2));Must(Put("cable",2,0,2));
            var lit=ShipDesignReview.Of(board.Design);check(trouble.Count==0&&lit.Ready,"A ship built part by part is ready to fly: "+string.Join("; ",trouble)+string.Join("; ",lit.stops)+" / "+string.Join("; ",lit.notes));
            string finished=One(board.Design);
            {
                var aside=ShipDesigner.Copy(ShipDesigns.Create("explorer"));foreach(var p in aside.parts)p.cell=p.cell+new GridCell(0,0,-14);
                check(ShipDesignReview.Of(aside,true).Ready&&!ShipDesignReview.Of(aside).Ready&&ShipDesignReview.Of(new ShipDesigner(aside).Finished()).Ready,"A ship drawn off centre is only judged by where finishing puts it");
                // Auto-wiring: strip any ship bare and it must come back able to fly.
                string Rewire(ShipBlueprint ship,bool keepSome,out int laid){
                    var bench=new ShipDesigner(ship){symmetric=false};var was=bench.Grid.Power();bool flew=ShipDesignReview.Of(ship).Ready;int n=0;
                    foreach(var c in bench.Design.parts.FindAll(p=>p.part=="cable"||p.part=="switch"))if(!keepSome||n++%2==0)bench.Remove(c.id);
                    var kept=bench.Design.parts.Count;var done=bench.Wire();laid=done.laid.Count;var now=bench.Grid.Power();
                    if(done.troubles.Count>0)return done.troubles[0];if(now.unwired.Count>0)return now.unwired.Count+" left unwired";
                    if(now.powered.Count<was.powered.Count)return "fewer systems powered";if(bench.Design.parts.Count!=kept+laid)return "other parts changed";
                    if(bench.Wire().laid.Count!=0)return "a second press lays more";
                    foreach(var c in done.laid)if(c.y<-1)return "a conduit in the ground";
                    var fit=ShipDesignReview.Of(bench.Design);if(flew&&!fit.Ready)return fit.stops[0];
                    return null;
                }
                foreach(var name in ShipDesigns.Names)foreach(bool some in new[]{false,true}){string e=Rewire(ShipDesigns.Create(name),some,out int laid);check(e==null,$"The {name} is wired again from {(some?"half its conduits":"none")} ({laid} laid) {e}");}
                string worst=null;int most2=0;var clock=System.Diagnostics.Stopwatch.StartNew();
                System.Threading.Tasks.Parallel.For(0,250,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},seed=>{
                    var ship=ShipGenerator.Create(new ShipBrief((ShipRole)(seed%5),(ShipSize)(seed/5%3),(ShipStyle)(seed/15%5),seed));string e=Rewire(ship,seed%2==0,out int laid);
                    lock(board){most2=Math.Max(most2,laid);if(e!=null)worst??="seed "+seed+" "+ship.name+": "+e;}
                });
                check(worst==null,$"250 generated ships are wired again (at most {most2} conduits) {worst}");
                var hand=new ShipDesigner(board.Design);foreach(var c in hand.Design.parts.FindAll(p=>p.part=="cable"))if(hand.Grid.Part(c.id)!=null)hand.Remove(c.id);string bare=ShipDesignCode.Write(hand.Design);
                var once=hand.Wire();check(once.troubles.Count==0&&ShipDesignReview.Of(hand.Design).Ready,"The hand built ship is wired from nothing: "+string.Join("; ",once.troubles));
                check(hand.Undo()&&ShipDesignCode.Write(hand.Design)==bare,"One undo takes all of it back");
                hand.Remove(hand.Grid.Solid(At(1,0,1)).id);check(hand.Wire().troubles.Exists(s=>s.Contains("reactor")),"Without a reactor it says so");
                var shut=new ShipDesigner(new ShipBlueprint{name="Walled in"}){symmetric=false};shut.Place("reactor",At(0,0,0),0,false);foreach(var face in ShipParts.Faces)shut.Place("canopy",At(face.x,face.y,face.z<0?-2:face.z),0,false);
                shut.Place("reactor",At(0,0,5),0,false);check(shut.Wire().troubles.Count==1,"A walled in system is reported, not forced");
                // Turrets on armour and ion drives behind slopes, as a player builds them: the run goes through the hull.
                var armed=new ShipDesigner(new ShipBlueprint{name="Armed"}){symmetric=false};armed.Place("reactor",At(0,0,0),0,false);armed.Place("armour",At(1,0,0),0,false);armed.Place("turret",At(1,1,0),0,false);armed.Place("slope-long",At(-1,0,0),0,false);armed.Place("container",At(-2,0,0),0,false);armed.Place("ion",At(-1,0,-1),0,false);
                var run=armed.Wire();var armedPower=armed.Grid.Power();check(run.troubles.Count==0&&armedPower.unwired.Count==0&&armedPower.powered.Contains(armed.Grid.Solid(At(1,1,0)).id)&&armedPower.powered.Contains(armed.Grid.Solid(At(-1,0,-1)).id)&&armed.Grid.Buried(At(1,0,0)),"Auto-wire reaches turrets on armour and ion drives behind slopes: "+string.Join("; ",run.troubles));
                check(armed.Grid.Fits(new ShipPart{id=900,part="switch",cell=At(-2,0,0)})!=null&&!ShipGrid.Carries("canopy")&&!ShipGrid.Carries("engine"),"Switches stay in reach, and glass and machinery carry no conduits");
                // A ship that outgrew its ring, or never had one, is given coils until its bubble holds it.
                string Warp(ShipBlueprint from,out int coils){
                    var bench=new ShipDesigner(from);int kept=bench.Design.parts.Count;string code=ShipDesignCode.Write(bench.Design);var old=ShipDesignReview.Of(bench.Design,true).stops;
                    var done=bench.FitWarp(out coils);var fit=ShipDesignReview.Of(bench.Design,true);
                    if(fit.deck.field.fault!=null)return fit.deck.field.fault+"; "+string.Join("; ",done.troubles);
                    foreach(var stop in fit.stops)if(!old.Contains(stop))return "new problem: "+stop;
                    if(coils>0&&(!bench.Undo()||ShipDesignCode.Write(bench.Design)!=code||bench.Design.parts.Count!=kept))return "one undo does not take it back";
                    return null;
                }
                foreach(var name in ShipDesigns.Names){string e=Warp(ShipDesigns.Create(name),out int coils);check(e==null&&(name!="explorer"||coils==0),$"The {name} can be made to warp ({coils} coils added) {e}");}
                int able=0,most3=0;string cannot=null;
                System.Threading.Tasks.Parallel.For(0,150,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},seed=>{
                    var ship=ShipGenerator.Create(new ShipBrief((ShipRole)(seed%5),(ShipSize)(seed/5%3),(ShipStyle)(seed/15%5),seed));string e=Warp(ship,out int coils);
                    lock(board){most3=Math.Max(most3,coils);if(e==null)able++;else cannot=(cannot==null?"":cannot+" | ")+"seed "+seed+": "+e;}
                });
                check(able>=140,$"{able} of 150 generated ships can be made to warp (at most {most3} coils added) {cannot}");
                // A flying ship is upgraded where it is: every part it had stays in its cell.
                {
                    var shortRing=ShipDesigns.Create("explorer");shortRing.stock=ShipBlueprint.Custom;var grow=new ShipDesigner(shortRing);grow.symmetric=false;
                    foreach(var p in new System.Collections.Generic.List<ShipPart>(grow.Design.parts))if(p.part=="coil")grow.Remove(p.id);
                    var owned=ShipModules.Starter(1);owned.blueprint=ShipDesigner.Copy(grow.Design);var sky=new IndustrialWorld();sky.Register(1,default);sky.ships.Add(owned);var rule=new IndustrialAuthority(sky);
                    var old=new System.Collections.Generic.List<ShipPart>(owned.blueprint.parts);check(owned.Deck.field.fault!=null,"A ship with too few coils cannot warp");string told=ShipRing.Upgrade(rule,owned);
                    check(owned.Deck.field.fault==null&&old.TrueForAll(p=>p.part=="cable"||owned.Deck.grid.Solid(p.cell)?.part==p.part),"An upgrade gives a ship its warp back and moves nothing: "+told);
                    check(ShipRing.Upgrade(rule,owned)==null,"A second upgrade changes nothing");
                }
                {
                    string line=null;check(Worldline.Code(line)=="U-0"&&Worldline.Title(line)=="UNIVERSE 0","Everyone starts in universe 0");
                    line=Worldline.Cross(line,3,true);line=Worldline.Cross(line,15,false);line=Worldline.Cross(line,2,false);line=Worldline.Cross(line,12,true);
                    check(line=="APXU"&&Worldline.Code(line)=="U-4"&&Worldline.Code(line.Substring(0,3))=="PA-3","Each black hole adds one step, set by how it was entered: "+line);
                    for(int i=0;i<1200;i++)line=Worldline.Cross(line,1,true);check(Worldline.Crossings(line)==Worldline.Longest&&Worldline.Code(line)=="A-999","A worldline stops growing at its limit");
                    var world=new IndustrialWorld{worldline="APX"};world.Register(1,default);world.multiplayer=new SurvivalSessionState();world.multiplayer.players.Add(new SurvivalPlayerRecord{actor=1,worldline="AP"});
                    var file=new System.Xml.Serialization.XmlSerializer(typeof(IndustrialWorld));var text=new StringWriter();file.Serialize(text,world);var back=(IndustrialWorld)file.Deserialize(new StringReader(text.ToString()));
                    check(back.worldline=="APX"&&back.multiplayer.players[0].worldline=="AP","Worldlines are saved");
                }
                // Lift jets: they push up, hang clear, and can be fitted to anything that has room and power.
                {
                    var laden=new ShipDeck(ShipDesigns.Create("explorer"));
                    check(laden.LiftScale>1&&laden.power.unwired.Count==0&&laden.power.starved.Count==0&&laden.grid.Problems().Count==0,$"The starting ship has working lift jets ({laden.LiftScale:0.00} on top of {laden.ThrustScale:0.00}, {laden.power.used}/{laden.power.supply} kW): "+string.Join("; ",laden.grid.Problems()));
                    check(Math.Abs(laden.ThrustScale-1)<1e-9,"And is still the measure of forward thrust");
                    var jetless=new ShipDesigner(ShipDesigns.Create("explorer"));jetless.symmetric=false;foreach(var p in new System.Collections.Generic.List<ShipPart>(jetless.Design.parts))if(ShipLift.Jet(p.part))jetless.Remove(p.id);
                    check(new ShipDeck(jetless.Design).LiftScale==0,"Without them nothing lifts");
                    int cells=jetless.Design.parts.Count;jetless.FitLift(out int refit,out var why);var again2=new ShipDeck(jetless.Design);check(refit>=4&&again2.LiftScale>=ShipLift.Wanted&&again2.power.unwired.Count==0,$"Fitting hangs them back: {refit} jets, {again2.LiftScale:0.00} {why}");
                    check(jetless.Undo()&&jetless.Design.parts.Count==cells,"One undo takes the jets and their conduits off");
                    var boxed=new ShipGrid(new ShipBlueprint());boxed.Place("lift",At(0,0,0),0,false,out _);boxed.Place("armour",At(0,-2,0),0,false,out _);boxed.Place("cockpit",At(1,0,0),0,false,out _);check(boxed.Problems().Exists(p=>p.Contains("fires into")),"A lift jet may not fire into the ship");
                    int given=0,clean=0,ok=0;var lacks=new System.Collections.Generic.List<string>();var gate=new object();
                    System.Threading.Tasks.Parallel.For(0,60,seed=>{
                        var ship=ShipGenerator.Create(new ShipBrief((ShipRole)(seed%5),(ShipSize)(seed/5%3),(ShipStyle)(seed/15%5),seed));bool flew=ShipDesignReview.Of(ship).Ready;
                        var bench=new ShipDesigner(ship);bench.FitLift(out int jets,out var trouble);var after=ShipDesignReview.Of(bench.Design,true);
                        double z=0,push=0,cz=0,mass=0;foreach(var p in bench.Design.parts){var s=ShipParts.Find(p.part);double at=0;int n=0;foreach(var c in ShipGrid.Cells(p)){at+=c.z;n++;}at/=n;mass+=s.mass;cz+=s.mass*at;if(ShipLift.Jet(p.part)){push+=s.thrust;z+=s.thrust*at;}}
                        lock(gate){ok+=flew?1:0;if(jets>0){given++;if(after.Ready&&Math.Abs(z/push-cz/mass)<=2)clean++;}else lacks.Add(seed+": "+trouble);}
                    });
                    check(given>=40&&clean==given,$"{given} of 60 generated ships take lift jets, {clean} of them balanced and still fit to fly; the rest: {string.Join(" | ",lacks.GetRange(0,Math.Min(3,lacks.Count)))}");
                }
                string saveCopy=Environment.GetEnvironmentVariable("SAVE_COPY");if(saveCopy!=null){
                    {var world=IndustrialAuthority.Load(saveCopy);foreach(var ship in world.ships){
                        var had=new System.Collections.Generic.List<ShipPart>(ship.blueprint?.parts??new System.Collections.Generic.List<ShipPart>());var timer=System.Diagnostics.Stopwatch.StartNew();string told;using(var rule=new IndustrialAuthority(world,saveCopy))told=ShipLift.Upgrade(rule,ship);
                        var d=ship.Deck;Console.WriteLine($"SAVE lift ship {ship.id} v{world.multiplayer?.contentVersion}: {told} in {timer.ElapsedMilliseconds} ms; forward {d?.ThrustScale:0.00} lift {d?.LiftScale:0.00}, mass {d?.mass/1000:0} t, {d?.power.used}/{d?.power.supply} kW, unwired {d?.power.unwired.Count}, starved {d?.power.starved.Count}, warp '{d?.field.fault}', kept {had.TrueForAll(p=>p.part=="cable"||d.grid.Solid(p.cell)?.part==p.part)}, jets {string.Join(" ",ship.blueprint.parts.FindAll(p=>ShipLift.Jet(p.part)).ConvertAll(p=>p.part+p.cell))}");}}
                    var loaded=IndustrialAuthority.Load(saveCopy);
                    foreach(var ship in loaded.ships){
                        var f0=ship.Deck?.field;int n0=ship.blueprint?.parts.Count??0;var had=n0>0?new System.Collections.Generic.List<ShipPart>(ship.blueprint.parts):new System.Collections.Generic.List<ShipPart>();
                        string told;using(var rule=new IndustrialAuthority(loaded,saveCopy))told=ShipRing.Upgrade(rule,ship);
                        var f1=ship.Deck?.field;Console.WriteLine($"SAVE v{loaded.multiplayer?.contentVersion} ship {ship.id} {ship.blueprint?.name} stock {ship.blueprint?.stock}: {n0} to {ship.blueprint?.parts.Count} parts, fault '{f0?.fault}' to '{f1?.fault}', kept {had.TrueForAll(p=>p.part=="cable"||ship.Deck.grid.Solid(p.cell)?.part==p.part)}, unwired {ship.Deck?.power.unwired.Count}, starved {ship.Deck?.power.starved.Count}, ion {(ship.Grid?ship.blueprint.parts.FindAll(p=>p.part=="ion"&&ship.Deck.power.powered.Contains(p.id)).Count:0)} of {ship.blueprint?.parts.FindAll(p=>p.part=="ion").Count}, coil segments {ship.Deck?.field.powered}; {told}");
                    }
                    var again=IndustrialAuthority.Load(saveCopy);foreach(var ship in again.ships)Console.WriteLine($"SAVE reloaded ship {ship.id}: {ship.blueprint?.parts.Count} parts, fault '{ship.Deck?.field.fault}'");
                }
                string draft=Environment.GetEnvironmentVariable("SHIP_DRAFT");if(draft!=null){
                    var bench=new ShipDesigner(ShipDesignCode.Read(File.ReadAllText(draft).Trim(),out _));var first=ShipDesignReview.Of(bench.Design,true);var time=System.Diagnostics.Stopwatch.StartNew();var done=bench.FitWarp(out int coils);long took=time.ElapsedMilliseconds;var after=ShipDesignReview.Of(bench.Design,true);var f=after.deck.field;
                    Console.WriteLine($"DRAFT {coils} coils, {done.laid.Count} conduits in {took} ms; "+string.Join("; ",done.troubles)+$" | before: {string.Join("; ",first.stops)} / {string.Join("; ",first.notes)} | after: {string.Join("; ",after.stops)} / {string.Join("; ",after.notes)} | bubble {f.radius:0} of {f.reach:0} m, charge {f.chargeSeconds:0.0} s, {after.deck.power.used}/{after.deck.power.supply} kW, unwired {after.deck.power.unwired.Count}, thrust x{first.deck.ThrustScale:0.00} to x{after.deck.ThrustScale:0.00}");
                    foreach(var p in bench.Design.parts)if(p.id>first.deck.grid.blueprint.parts.Count&&p.part!="cable")Console.Write(p.part+p.cell+" ");Console.WriteLine();
                    string keep=Environment.GetEnvironmentVariable("SHIP_DRAFT_OUT");if(keep!=null){bench.Rename(bench.Design.name+" warp");File.WriteAllText(keep,ShipDesignCode.Write(bench.Design));}
                }
            }
            var narrow=new ShipDesigner(board.Design);foreach(int x in new[]{0,1})narrow.Remove(narrow.Grid.Solid(At(x,0,2)).id);narrow.Place("navroom",At(0,0,2),0,false);
            check(ShipDesignReview.Of(narrow.Design).stops.Exists(s=>s.Contains("cannot be walked to")),"A table that fills the only way to the cockpit is refused");
            check(board.Place("armour",At(0,0,1),0,false)!=null&&One(board.Design)==finished,"A part that does not fit changes nothing");
            var left=board.Grid.Solid(At(-2,0,1));int count=board.Design.parts.Count;
            check(left!=null&&board.Remove(left.id)==null&&board.Design.parts.Count==count-2&&board.Undo()&&One(board.Design)==finished&&board.Redo()&&board.Design.parts.Count==count-2&&board.Undo(),"Removing takes both sides, and undo and redo follow");
            board.symmetric=false;check(board.Remove(board.Grid.Solid(At(2,0,1)).id)==null&&board.Design.parts.Count==count-1&&board.Undo(),"With symmetry off one side changes alone");board.symmetric=true;
            check(board.Toggle(board.Grid.Solid(At(1,0,1)).id)==null&&!ShipDesignReview.Of(board.Design).Ready&&board.Undo()&&ShipDesignReview.Of(board.Design).Ready,"Switching the reactors off is caught");
            check(board.Toggle(board.Grid.Solid(At(1,0,3)).id)!=null,"Armour has no switch");
            board.Place("hatch",At(0,0,-1),0,false);check(!ShipDesignReview.Of(board.Design).Ready,"A second hatch is refused");board.Undo();
            board.Place("armour",At(0,0,-2),0,false);check(ShipDesignReview.Of(board.Design).stops.Exists(s=>s.Contains("ramp")),"Blocking the ramp is refused");board.Undo();
            board.Open(ShipDesigns.Create("explorer"));check(board.Design.parts.Count==ShipDesigns.Create("explorer").parts.Count&&board.Undo()&&One(board.Design)==finished,"Opening another ship can be undone");
            check(board.Settle("wing",At(4,0,1),0,false).Equals(board.Settle("wing",At(4,0,1),0,false)),"A large part settles in the same place every time");

            var made=board.Finished();string order=ShipDesignCode.Write(made);
            var hangar=ShipModules.Starter(1);hangar.Refit();var yard=new IndustrialWorld();yard.Register(1,default);yard.ships.Add(hangar);
            check(yard.Execute(1,new IndustrialCommand{sequence=1,kind="ship-design",item=order}).accepted&&hangar.blueprint.name=="Hand built"&&One(hangar.blueprint)==One(made),"The finished design becomes the player's ship");
            hangar.Refit();check(One(hangar.blueprint)==One(made),"An update of the starting design leaves it alone");
            long was=hangar.revision;
            check(yard.Execute(1,new IndustrialCommand{sequence=2,kind="ship-design",item=ShipDesignCode.Prefix+"AAAA"}).accepted&&hangar.revision==was,"A recorded design this version cannot read leaves the ship alone and the save loadable");

            check(ShipDesignCode.Read(null,out _)==null&&ShipDesignCode.Read("",out _)==null&&ShipDesignCode.Read("SHIP1:%%%",out _)==null&&ShipDesignCode.Read(order.Substring(0,order.Length/2),out _)==null,"Nonsense and cut off codes are refused");
            string bomb;using(var packed=new MemoryStream()){using(var zip=new System.IO.Compression.DeflateStream(packed,System.IO.Compression.CompressionLevel.Optimal,true))zip.Write(new byte[4000000]);bomb=ShipDesignCode.Prefix+Convert.ToBase64String(packed.ToArray());}
            check(bomb.Length<ShipDesignCode.MaximumLength&&ShipDesignCode.Read(bomb,out var heavyCode)==null&&heavyCode.Contains("large"),"A small code that unpacks to megabytes is refused");
            check(ShipDesignCode.CleanName("../..\\C:<b>x</b>\n")=="Cbxb"&&ShipDesignCode.CleanName("  ")=="Unnamed"&&ShipDesignCode.CleanName(new string('a',99)).Length==ShipDesignCode.MaximumName,"Names are safe to show and to use for a file");
            var dice=new Random(5);int read2=0;string broke=null;var letters=order.ToCharArray();
            for(int i=0;i<3000;i++){
                var copy=(char[])letters.Clone();for(int n=dice.Next(1,4);n>0;n--)copy[dice.Next(6,copy.Length)]="ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"[dice.Next(64)];
                try{var odd=ShipDesignCode.Read(new string(copy),out _);if(odd!=null){read2++;ShipDesignReview.Of(odd);}}catch(Exception e){broke??=e.ToString();}
            }
            check(broke==null,$"3,000 damaged codes never throw ({read2} still read as a ship) {broke}");
            // Anything at all may be drawn: the rules have to answer, not fail.
            broke=null;int tried=0,placed=0;
            System.Threading.Tasks.Parallel.For(0,300,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount/2)},seed=>{
                var roll=new Random(seed);var wild=new ShipDesigner(new ShipBlueprint());int put=0;
                try{
                    for(int i=0;i<60;i++){
                        var spec=ShipParts.All[roll.Next(ShipParts.All.Count)];wild.symmetric=roll.Next(3)>0;int turn=roll.Next(GridTurn.Count);bool flip=roll.Next(2)==0;
                        var at=wild.Settle(spec.id,At(roll.Next(-4,5),roll.Next(-1,2),roll.Next(-5,6)),turn,flip);if(wild.Place(spec.id,at,turn,flip)==null)put++;
                        if(i%9==8&&wild.Design.parts.Count>0){var any=wild.Design.parts[roll.Next(wild.Design.parts.Count)].id;if(roll.Next(2)==0)wild.Remove(any);else wild.Toggle(any);}
                        if(i%11==10)wild.Undo();
                    }
                    ShipDesignReview.Of(wild.Design);var done=wild.Finished();ShipDesignReview.Of(done);
                    if(One(ShipDesignCode.Read(ShipDesignCode.Write(done),out _))!=One(done))throw new Exception("code changed the ship");
                    if(new ShipGrid(ShipDesigner.Copy(wild.Design)).rejected.Count>0)throw new Exception("the board holds parts that do not fit");
                }catch(Exception e){broke??="seed "+seed+": "+e;}
                System.Threading.Interlocked.Increment(ref tried);System.Threading.Interlocked.Add(ref placed,put);
            });
            check(broke==null&&tried==300,$"300 random editing sessions ({placed} parts) never break the board {broke}");
        }
        var future=new ShipBlueprint{version=ShipBlueprint.CurrentVersion+1};bool refused=false;
        try{new ShipGrid(future);}catch(NotSupportedException){refused=true;}
        check(refused,"A design from a newer version is refused rather than misread");
    }
}
