using System;
using System.Collections.Generic;
using System.IO;
namespace MassiveArmy.Industrial {
    [Serializable] public sealed class SurvivalNatureNode {
        public long id,readyAt,nextAttack;public string kind;public FramePose pose,home;public double health;public int remaining,stage;
        public SurvivalNatureNode Copy()=>(SurvivalNatureNode)MemberwiseClone();
    }
    [Serializable] public sealed class SurvivalNatureChunk {public string key;public List<SurvivalNatureNode> nodes=new List<SurvivalNatureNode>();}
    public sealed class SurvivalNatureDefinition {
        public string id,model,tool;public int health,supply,regrow;public bool animal,predator;public double radius,height,speed;public ItemStack[] goods;
    }
    public static class SurvivalNatureCatalogue {
        static ItemStack S(string id,long n)=>new ItemStack(id,n);
        public static readonly Dictionary<string,SurvivalNatureDefinition> Definitions=Create();
        static Dictionary<string,SurvivalNatureDefinition> Create(){var d=new Dictionary<string,SurvivalNatureDefinition>();
            void Add(string id,string model,string tool,int health,int supply,int regrow,ItemStack[] goods,double radius=1,double height=1.5,bool animal=false,bool predator=false,double speed=0)=>d.Add(id,new SurvivalNatureDefinition{id=id,model=model,tool=tool,health=health,supply=supply,regrow=regrow,goods=goods,radius=radius,height=height,animal=animal,predator=predator,speed=speed});
            Add("pebbles","stone-node","hand",1,5,3000,new[]{S("stone",1)},.35,.4);
            Add("stone-node","stone-node","pick",100,40,6000,new[]{S("stone",1)});
            Add("iron-node","iron-node","pick",100,30,9000,new[]{S("iron-ore",1)});
            Add("copper-node","copper-node","pick",100,30,9000,new[]{S("copper-ore",1)});
            Add("sulfur-node","sulfur-node","pick",100,20,9000,new[]{S("sulfur",1)});
            foreach(var tree in new[]{"oak-tree","pine-tree","palm-tree"})Add(tree,tree,"axe",100,60,6000,new[]{S("wood",1)},.4,5);
            Add("stump","stump","axe",25,12,6000,new[]{S("wood",1)},.55,.7);
            Add("kindling-bush","kindling-bush","hand",1,1,1800,new[]{S("wood",2),S("kindling",3)},.7,1);
            Add("berry-bush","berry-bush","hand",1,1,3000,new[]{S("berries",4)},.7,1);
            Add("fruit-bush","fruit-bush","hand",1,1,4500,new[]{S("apple",3)},.7,1);
            foreach(var crop in new[]{"carrot","potato","cabbage"})Add(crop+"-plant","vegetable-plant","hand",1,1,4500,new[]{S(crop,3)},.5,.8);
            Add("deer","deer","knife",70,1,12000,new[]{S("raw-meat",6),S("hide",4),S("bone",2)},.65,1.5,true,false,6);
            Add("rabbit","rabbit","knife",25,1,9000,new[]{S("raw-meat",2),S("hide",1)},.25,.55,true,false,7);
            Add("wolf","wolf","knife",100,1,15000,new[]{S("raw-meat",4),S("hide",3),S("bone",2)},.5,1.3,true,true,6);
            Add("bear","bear","knife",220,1,18000,new[]{S("raw-meat",10),S("hide",8),S("bone",4)},.8,1.5,true,true,4.5);return d;
        }
        public static string Tool(string item){if(item==null)return null;int suffix=item.IndexOf('#');if(suffix>=0)item=item.Substring(0,suffix);return item=="stone-pickaxe"?"pick":item=="stone-axe"?"axe":item=="hunting-knife"?"knife":null;}
    }
    public static partial class IndustrialCatalog {
        static void NatureRecipes(){
            foreach(var id in new[]{"wood","kindling","sulfur","raw-meat","cooked-meat","hide","bone","berries","apple","carrot","potato","cabbage","stone-pickaxe","stone-axe","hunting-knife","hunting-rifle","ammo-rifle"})if(!Items.ContainsKey(id))Items.Add(id,new ItemDefinition(id){stackLimit=id=="stone-pickaxe"||id=="stone-axe"||id=="hunting-knife"||id=="hunting-rifle"?1:id=="raw-meat"||id=="cooked-meat"||id=="berries"||id=="apple"||id=="carrot"||id=="potato"||id=="cabbage"?20:1000});
            void Craft(string id,int ticks,ItemStack[] cost,string output=null,int amount=1){R(id,ticks,0,0,cost,new[]{S(output??id,amount)});Handcraft.Add(id);}
            Craft("stone-pickaxe",30,new[]{S("stone",12),S("wood",8)});Craft("stone-axe",30,new[]{S("stone",10),S("wood",10)});Craft("hunting-knife",20,new[]{S("stone",6),S("wood",2)});
            Craft("hunting-rifle",160,new[]{S("iron-bar",16),S("wood",12),S("gear",2),S("copper-bar",4)});Craft("hunting-ammo",30,new[]{S("iron-bar",1),S("copper-bar",1),S("sulfur",2)},"ammo-rifle",8);Craft("cook-meat",60,new[]{S("raw-meat",1),S("kindling",2)},"cooked-meat");
        }
    }
    public sealed partial class IndustrialWorld {
        public List<SurvivalNatureNode> natureNodes=new List<SurvivalNatureNode>();public List<string> natureChunks=new List<string>();
        [NonSerialized, System.Xml.Serialization.XmlIgnore] internal Func<SurvivalNatureNode,bool> NatureVisibility;
        internal bool NatureAllowed(SurvivalNatureNode node)=>NatureVisibility?.Invoke(node)!=false;
        [NonSerialized] long nextNatureRegrowTick;
        internal void InvalidateNatureSchedule()=>nextNatureRegrowTick=0;
        [NonSerialized] HashSet<string> natureChunkIndex;[NonSerialized] int natureChunkCount=-1;
        public bool HasNatureChunk(string key){if(natureChunkIndex==null||natureChunkCount!=natureChunks.Count){natureChunkIndex=new HashSet<string>(natureChunks);natureChunkCount=natureChunks.Count;}return natureChunkIndex.Contains(key);}
        public SurvivalNatureNode Nature(long id)=>IndexedNature(id);
        string PrepareNatureHarvest(IndustrialActor actor,IndustrialCommand command,out Action apply){
            apply=null;var node=Nature(command.target);if(actor.health<=0||node==null||node.stage==2||!SurvivalNatureCatalogue.Definitions.TryGetValue(node.kind,out var definition))return "Harvest target unavailable";
            var player=multiplayer?.players.Find(p=>p.actor==actor.id);if(player!=null&&(player.attachedShip!=0||player.controlledEntity!=0))return "Harvest while on foot";
            if(InteractionDistance(actor.pose,node.pose)>3)return "Move within 3 m of the resource";
            if(definition.animal&&node.health>0)return "Hunt the animal before harvesting it";
            string equipped=actor.inventory.AtSlot(actor.inventory.activeSlot)?.item;
            if(definition.tool!="hand"&&SurvivalNatureCatalogue.Tool(equipped)!=definition.tool)return "Equip a "+definition.tool+" tool";
            if(actor.nextNatureTick>tick)return "Tool is cooling down";
            var error=PrepareNatureYield(node,definition,actor.inventory,out var harvest);
            if(error!=null)return error;
            apply=()=>{harvest();actor.nextNatureTick=tick+5;};
            return null;
        }

        internal bool CanFitNatureUnit(SurvivalNatureDefinition definition,Inventory inventory){
            if(definition.goods.Length==1){
                var item=definition.goods[0];
                return inventory.CanAdd(item.item,item.count);
            }
            return inventory.CanAddBatch(definition.goods);
        }

        internal string PrepareNatureYield(SurvivalNatureNode node,SurvivalNatureDefinition definition,Inventory inventory,out Action apply,bool allowPartial=false){
            apply=null;
            if(node.stage==2||!NatureAllowed(node)||definition.animal&&node.stage==0)return "Resource unavailable";
            double health=definition.animal?0:Math.Max(0,node.health-25);
            int units=definition.animal||definition.tool=="hand"?node.remaining:Math.Max(1,(int)Math.Ceiling(node.remaining*Math.Min(25,node.health)/Math.Max(1,node.health)));
            units=Math.Min(units,node.remaining);
            if(units<=0)return "Resource exhausted";
            var goods=new List<ItemStack>();
            foreach(var item in definition.goods)goods.Add(new ItemStack(item.item,item.count*units));
            if(!inventory.CanAddBatch(goods)){
                if(!allowPartial)return "Make inventory space before harvesting";
                int original=units;
                do{
                    if(--units==0)return "Make inventory space before harvesting";
                    for(int i=0;i<goods.Count;i++)goods[i].count=definition.goods[i].count*units;
                }while(!inventory.CanAddBatch(goods));
                health=node.health-(node.health-health)*units/original;
            }
            apply=()=>{
                foreach(var item in goods)
                    if(!inventory.Add(item.item,item.count))throw new InvalidOperationException("Harvest inventory capacity changed");
                node.remaining-=units;
                node.health=health;
                if(node.remaining>0&&node.health>0)return;
                if(!definition.animal&&definition.tool=="axe"&&node.kind!="stump"&&node.stage==0){
                    node.stage=1;
                    node.health=25;
                    node.remaining=8;
                }else{
                    node.stage=2;
                    node.remaining=0;
                }
                node.readyAt=tick+definition.regrow;
                nextNatureRegrowTick=Math.Min(nextNatureRegrowTick,node.readyAt);
            };
            return null;
        }

        bool NatureRegrowBlocked(SurvivalNatureNode node){var definition=SurvivalNatureCatalogue.Definitions[node.kind];if(definition.animal&&NatureAnimalHomeBlocked?.Invoke(node.home)==true)return true;foreach(var actor in actors)if(actor.health>0&&(!actor.networkAbsent&&actor.pose.Distance(node.home)<definition.radius+1||actor.vehicleObstacleRadius>0&&actor.vehicleObstacle.Distance(node.home)<actor.vehicleObstacleRadius+definition.radius))return true;foreach(var machine in machines)if(machine.pose.frame==0&&machine.pose.Distance(node.home)<definition.radius+5)return true;if(multiplayer!=null)foreach(var ship in multiplayer.ships)if(ship.pose.Distance(node.home)<ship.collisionRadius+definition.radius)return true;foreach(var source in constructionSources)if(source.pose.frame==0&&source.pose.Distance(node.home)<definition.radius+8)return true;return false;}
        internal void ValidateNature(){var ids=new HashSet<long>();foreach(var n in natureNodes){if(n==null||!ids.Add(n.id)||n.id<=0||n.id>=nextId||!SurvivalNatureCatalogue.Definitions.TryGetValue(n.kind,out var d)||n.stage<0||n.stage>2||n.health<0||n.health>d.health||n.remaining<0||n.remaining>d.supply||n.pose.frame!=0||n.home.frame!=0||n.pose.body<=0||n.pose.body!=n.home.body||!SurvivalServerConfig.Finite(n.health)||!SurvivalServerConfig.Finite(n.pose.x)||!SurvivalServerConfig.Finite(n.pose.y)||!SurvivalServerConfig.Finite(n.pose.z)||!SurvivalServerConfig.Finite(n.home.x)||!SurvivalServerConfig.Finite(n.home.y)||!SurvivalServerConfig.Finite(n.home.z))throw new InvalidDataException("Invalid persisted nature state");}var keys=new HashSet<string>();foreach(var key in natureChunks)if(string.IsNullOrEmpty(key)||key.Length>100||!keys.Add(key))throw new InvalidDataException("Invalid persisted nature chunk");}
        void RegrowNature(){if(nextNatureRegrowTick>tick)return;nextNatureRegrowTick=long.MaxValue;foreach(var node in natureNodes){if(node.readyAt>0&&tick>=node.readyAt){if(NatureRegrowBlocked(node)){node.readyAt=tick+100;nextNatureRegrowTick=Math.Min(nextNatureRegrowTick,node.readyAt);continue;}var d=SurvivalNatureCatalogue.Definitions[node.kind];node.stage=0;node.health=d.health;node.remaining=d.supply;node.pose=node.home;node.readyAt=node.nextAttack=0;}if(node.readyAt>0)nextNatureRegrowTick=Math.Min(nextNatureRegrowTick,node.readyAt);}}
    }
    public sealed partial class IndustrialActor {public long nextNatureTick;}
    public sealed partial class IndustrialAuthority {
        public void InitializeNatureChunk(SurvivalNatureChunk chunk){lock(gate){if(chunk==null||string.IsNullOrEmpty(chunk.key)||chunk.key.Length>100||World.natureChunks.Contains(chunk.key)||chunk.nodes==null||chunk.nodes.Count>128)throw new InvalidOperationException("Invalid nature chunk");long id=World.nextId;foreach(var node in chunk.nodes)if(node.id!=id++||!SurvivalNatureCatalogue.Definitions.ContainsKey(node.kind)||node.pose.body<=0||node.pose.frame!=0||!SurvivalServerConfig.Finite(node.pose.x)||!SurvivalServerConfig.Finite(node.pose.y)||!SurvivalServerConfig.Finite(node.pose.z))throw new InvalidOperationException("Invalid natural resource identity or position");Append(new IndustrialJournalEntry{natureInitialization=chunk});ApplyNatureChunk(World,chunk);}}
        static void ApplyNatureChunk(IndustrialWorld world,SurvivalNatureChunk chunk){if(world.natureChunks.Contains(chunk.key))throw new InvalidDataException("Duplicate nature chunk receipt");foreach(var node in chunk.nodes){if(node.id!=world.nextId)throw new InvalidDataException("Nature identity allocation changed");world.AllocateId();world.natureNodes.Add(node);}world.natureChunks.Add(chunk.key);world.InvalidateNatureSchedule();}
    }
}
