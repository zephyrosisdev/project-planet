using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
namespace MassiveArmy.Planetary {
    /// <summary>The flyable grid ship: kit meshes for what you see, the deck model's solids for what you touch.</summary>
    public sealed partial class PlanetSpacecraft {
        readonly List<Mesh> gridMeshes=new List<Mesh>();Material gridDoorMaterial;
        // Relative to the cockpit cell's centre: three on the console's monitors, two on the side walls.
        static Panel Screen(float x,float y,float z,float yaw,float tilt,float width,float height){
            var turn=Quaternion.Euler(0,yaw,0);
            return new Panel(new Vector3(x,y,z),turn*Vector3.right,turn*new Vector3(0,Mathf.Cos(tilt*Mathf.Deg2Rad),Mathf.Sin(tilt*Mathf.Deg2Rad)),width,height,.02f);
        }
        // Attitude, air data, terrain scope, drive and warnings at the pilot seat; power and hull plan at the two stations.
        /// <summary>How far the pilot's five screens stand above the old dashboard: as high as they go before they
        /// cover glass. The dashboard is built to match in ShipForgeRooms.Pilot.</summary>
        internal const float PanelLift=.16f;
        static readonly Panel[] GridScreenPanels={
            Screen(0,-.345f+PanelLift,.885f,0,16,.44f,.31f),
            Screen(-.482f,-.35f+PanelLift,.855f,-11,16,.44f,.31f),
            Screen(.482f,-.35f+PanelLift,.855f,11,16,.44f,.31f),
            Screen(-.875f,-.37f+PanelLift,.69f,-38,18,.29f,.29f),
            Screen(.875f,-.37f+PanelLift,.69f,38,18,.29f,.29f),
            Screen(-3,-.2f,.99f,0,29,1.05f,.56f),
            Screen(3,-.2f,.99f,0,29,1.05f,.56f),
            // Either side of the seat, read with free look.
            Screen(-1.36f,-.24f,.32f,-69,-4,.74f,.5f),Screen(1.36f,-.24f,.32f,69,-4,.74f,.5f),
            // The fold core's console, round the corner from the drive station.
            Screen(3.98f,-.2f,.52f,62,29,.82f,.5f),
            // And opposite it, the map of where everyone has come from.
            Screen(-4.0f,-.15f,.40f,-66,25,1.04f,.66f)
        };

        internal static void PaintGridHull(Material material){
            // Industrial retro-futurism (ART_BIBLE.md): warm painted alloy, graphite structure,
            // muted orange identification and amber practical light.
            material.SetColor("_PrimaryColor",new Color(.66f,.63f,.555f));material.SetColor("_SecondaryColor",new Color(.36f,.35f,.32f));
            material.SetColor("_AccentColor",new Color(.60f,.20f,.022f));material.SetColor("_ArmourColor",new Color(.13f,.133f,.14f));
            material.SetColor("_HullLightColor",new Color(1,.60f,.22f));
            material.SetTexture("_Detail",ShipDetail.Texture);
        }

        /// <summary>Tells the hull material where this ship's drives are, so it can stain around them,
        /// and where to paint its number.</summary>
        internal static void MarkGridHull(Material material,ShipGrid grid,long id){
            var heat=new Vector4[16];var mark=new Vector4[8];var axis=new Vector4[8];int heats=0,marks=0;
            foreach(var part in grid.blueprint.parts){
                if(grid.Part(part.id)!=part)continue;
                Vector3 V(GridCell c)=>new Vector3(c.x,c.y,c.z);
                Vector3 At(float x,float y,float z)=>V(part.cell)*ShipBlueprint.CellSize+V(GridTurn.Right(part.turn))*(part.mirror?-x:x)+V(GridTurn.Up(part.turn))*y+V(GridTurn.Forward(part.turn))*z;
                void Heat(Vector3 at,float radius){if(heats<heat.Length)heat[heats++]=new Vector4(at.x,at.y,at.z,radius);}
                void Number(Vector3 at,Vector3 facing,float height){if(marks<mark.Length){mark[marks]=new Vector4(at.x,at.y,at.z,height);axis[marks++]=facing;}}
                if(part.part=="engine")Heat(At(0,0,-1.4f),2.8f);
                else if(part.part=="engine-heavy")Heat(At(1.5f,1.5f,-.8f),5);
                else if(part.part=="fusion")Heat(At(1.5f,1.5f,-.8f),4);
                else if(part.part=="thruster")Heat(At(0,0,.2f),1.15f);
                else if(part.part=="lift")Heat(At(0,-1,0),1.3f);
                else if(part.part=="lift-heavy")Heat(At(1.5f,-1,1.5f),2.4f);
                else if(part.part=="wing")Number(At(-.35f,.35f,1.45f),V(GridTurn.Up(part.turn)),1f);
                else if(part.part=="fin"){var side=V(GridTurn.Right(part.turn));Number(At(0,.7f,.2f),side,.9f);Number(At(0,.7f,.2f),-side,.9f);}
            }
            material.SetVectorArray("_Heat",heat);material.SetFloat("_HeatCount",heats);
            material.SetVectorArray("_Mark",mark);material.SetVectorArray("_MarkAxis",axis);material.SetFloat("_MarkCount",marks);
            material.SetFloat("_Registry",1+(int)(System.Math.Abs(id*37+6)%99));
        }

        void DisposeGridMeshes(){foreach(var mesh in gridMeshes)ArmyLifetime.Destroy(mesh);gridMeshes.Clear();}
        void DisposeGridFittings(){DisposeGridMeshes();DisposeExhaust();DisposeExteriorLights();cabinBase.Clear();glowBase.Clear();foreach(var material in fittingMaterials)ArmyLifetime.Destroy(material);fittingMaterials.Clear();}

        /// <summary>Gives detail switching the ship's size from its own meshes. Unity's RecalculateBounds measures in world
        /// coordinates, which are kilometres coarse where a ship joins in deep space: the ship's centre came out so
        /// far away that people aboard were shown its distant model, without seat or screens.</summary>
        static void SizeDetail(LODGroup group){
            var frame=group.transform;bool any=false;var all=new Bounds();
            foreach(var level in group.GetLODs())foreach(var renderer in level.renderers){
                var mesh=renderer==null?null:renderer.GetComponent<MeshFilter>()?.sharedMesh;if(mesh==null)continue;
                var place=Matrix4x4.identity;for(var t=renderer.transform;t!=null&&t!=frame;t=t.parent)place=Matrix4x4.TRS(t.localPosition,t.localRotation,t.localScale)*place;
                var box=mesh.bounds;
                for(int i=0;i<8;i++){
                    var corner=place.MultiplyPoint3x4(box.center+Vector3.Scale(box.extents,new Vector3((i&1)*2-1,(i&2)-1,(i&4)/2-1)));
                    if(any)all.Encapsulate(corner);else{all=new Bounds(corner,Vector3.zero);any=true;}
                }
            }
            if(!any)return;
            group.localReferencePoint=all.center;group.size=Mathf.Max(all.size.x,all.size.y,all.size.z);
        }
        void RebuildGridShip(){
            if(modularRoot!=null){modularRoot.gameObject.SetActive(false);ArmyLifetime.Destroy(modularRoot.gameObject);}
            DisposeGridMeshes();ArmyLifetime.Destroy(moduleContactMesh);ArmyLifetime.Destroy(shipWireMesh);if(shipWireVisual!=null)shipWireVisual.GetComponent<MeshFilter>().sharedMesh=null;
            var root=new GameObject("Grid ship · one aggregate flight body");root.transform.SetParent(hull.transform,false);modularRoot=root.transform;
            var deck=assembly.Deck;
            var contacts=new ModularGeometry();
            foreach(var cell in deck.rooms)foreach(var solid in cell)ContactBox(contacts,solid);
            foreach(var solid in deck.exterior)ContactBox(contacts,solid);
            moduleContactMesh=contacts.Build("Grid ship walkable contacts");root.AddComponent<MeshCollider>().sharedMesh=moduleContactMesh;

            if(hullMaterial!=null){
                PaintGridHull(hullMaterial);MarkGridHull(hullMaterial,deck.grid,assembly.id);
                var levels=new List<Renderer>[ShipGridMesh.Levels];
                for(int lod=0;lod<levels.Length;lod++){
                    levels[lod]=new List<Renderer>();
                    var built=ShipGridMesh.Build(deck.grid,lod,int.MaxValue,null,true);
                    void Add(Mesh mesh,Material material,bool shadows){
                        gridMeshes.Add(mesh);var child=new GameObject(mesh.name+" LOD"+lod);child.transform.SetParent(root.transform,false);
                        child.transform.localPosition=new Vector3(0,(float)ShipDeck.OriginY,0);
                        child.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
                        renderer.shadowCastingMode=shadows?ShadowCastingMode.On:ShadowCastingMode.Off;levels[lod].Add(renderer);
                    }
                    foreach(var mesh in built.solid)Add(mesh,hullMaterial,true);
                    foreach(var mesh in built.glass)Add(mesh,window,false);
                }
                BuildFoldCages(root.transform,deck.grid,levels);
                var screens=BuildShipScreens(root);if(screens!=null)levels[0].Add(screens);if(fastScreens!=null)levels[0].Add(fastScreens);
                BuildExhaust(root.transform,deck.grid);
                var group=root.AddComponent<LODGroup>();
                group.SetLODs(new[]{new LOD(.12f,levels[0].ToArray()),new LOD(0,levels[1].ToArray())});
                SizeDetail(group);
            }
            vehicleBays=deck.hasBay?new[]{new VehicleCarrierBay{name="Vehicle bay",
                interior=new Bounds(new Vector3((float)(deck.vehicleMinX+deck.bayMaxX)*.5f,(float)(deck.bayFloor+deck.bayCeiling)*.5f,(float)(deck.bayAft+deck.bayFront)*.5f),
                    new Vector3((float)(deck.bayMaxX-deck.vehicleMinX),(float)(deck.bayCeiling-deck.bayFloor),(float)(deck.bayFront-deck.bayAft))),
                entrance=new Vector2((float)(deck.bayMaxX-deck.vehicleMinX),(float)(deck.bayCeiling-deck.bayFloor))}}:System.Array.Empty<VehicleCarrierBay>();
            assemblyRevision=assembly.revision;FitGridShip();navigationStation?.Reposition();
        }
        GameObject fittingRoot;string fittedDesign;readonly List<Material> fittingMaterials=new List<Material>();
        Transform FittingRoot=>fittingRoot!=null?fittingRoot.transform:hull.transform;
        internal long FrameForConsole=>shipFrame.Id;
        /// <summary>Doors, ramp, stairs and cabin lamps belong to one design, so they are replaced when it changes.</summary>
        void FitGridShip(){
            string design=JsonUtility.ToJson(assembly.blueprint);if(design==fittedDesign)return;fittedDesign=design;
            if(fittingRoot!=null){fittingRoot.SetActive(false);ArmyLifetime.Destroy(fittingRoot);}
            foreach(var mesh in interiorMeshes)ArmyLifetime.Destroy(mesh);interiorMeshes.Clear();
            foreach(var material in fittingMaterials)ArmyLifetime.Destroy(material);fittingMaterials.Clear();
            hatches.Clear();cabinLights.Clear();cabinBase.Clear();glowBase.Clear();batches.Clear();ramp=null;rampPrepared=false;shownNight=-1;
            fittingRoot=new GameObject("Grid ship fittings");fittingRoot.transform.SetParent(hull.transform,false);
            BuildGridFittings();fittingMaterials.AddRange(glowBase.Keys);FlushInteriorBatches();
        }
        static void ContactBox(ModularGeometry geometry,ShipSolid s)=>geometry.Box(new Vector3((float)s.x,(float)s.y,(float)s.z),new Vector3((float)s.sx,(float)s.sy,(float)s.sz),Color.white,Quaternion.identity);

        void BuildGridFittings(){
            var deck=assembly.Deck;var access=deck.access;
            if(access.doors!=null){
                // Lighter than the frame fittings and faintly glowing, so a shut door never reads as a hole.
                gridDoorMaterial=new Material(steel){name="Grid ship door"};gridDoorMaterial.SetColor("_BaseColor",new Color(.46f,.43f,.36f));gridDoorMaterial.SetFloat("_Metallic",0);
                gridDoorMaterial.SetTexture("_BaseColorMap",ShipDetail.Coat);gridDoorMaterial.SetTexture("_EmissiveColorMap",ShipDetail.Coat);
                gridDoorMaterial.SetColor("_EmissiveColor",new Color(.46f,.43f,.36f)*700);HDMaterial.ValidateMaterial(gridDoorMaterial);NightGlow(gridDoorMaterial);
                // The bay door is wide enough that dim strips look like slots, so its stripes glow.
                var warning=new Material(gridDoorMaterial){name="Grid ship bay door stripe"};warning.SetColor("_BaseColor",new Color(.9f,.48f,.08f));
                warning.SetColor("_EmissiveColor",new Color(.9f,.45f,.05f)*1600);HDMaterial.ValidateMaterial(warning);NightGlow(warning);
                for(int i=0;i<access.doors.Length;i++){
                    var door=access.doors[i];float wide=(float)door.half*2,tall=(float)door.height;
                    var panel=Part(door.name+" panel",new Vector3((float)door.x,(float)door.bottom+tall*.5f,(float)door.z),new Vector3(wide,tall,i==1||i==3?.14f:.18f),steel,Quaternion.identity,true);
                    panel.GetComponent<Renderer>().sharedMaterial=gridDoorMaterial;
                    if(hullMaterial!=null){
                        // The leaf is drawn in the hull's own material; the box stays as what blocks the way.
                        panel.GetComponent<Renderer>().enabled=false;var mesh=ShipGridMesh.Single(ShipForgeRooms.Leaf(wide,tall),door.name+" leaf");interiorMeshes.Add(mesh);
                        var leaf=new GameObject(door.name+" leaf");leaf.transform.SetParent(panel,false);var box=panel.localScale;
                        leaf.transform.localScale=new Vector3(1/box.x,1/box.y,1/box.z);leaf.transform.localPosition=new Vector3(0,(1.25f-tall*.5f)/box.y,0);
                        leaf.AddComponent<MeshFilter>().sharedMesh=mesh;leaf.AddComponent<MeshRenderer>().sharedMaterial=hullMaterial;
                    }
                    var points=access.Controls(i);var controls=new[]{Local(points[0]),Local(points[1])};
                    foreach(var control in controls)Part(door.name+" control",control,new Vector3(.18f,.32f,.09f),doorControlMaterial);
                    hatches.Add(new Hatch{panel=panel,closed=panel.localPosition,name=door.name,controls=controls,lifts=true,tall=tall});
                }
                ramp=Part("Boarding ramp",new Vector3(0,(float)access.footY,(float)access.footZ),new Vector3((float)access.rampHalf*2,.3f,8),steel,Quaternion.identity,true);
                // Treads, side rails and warning edges, so the ramp reads as built equipment.
                var rampPaint=new Material(gridDoorMaterial){name="Grid ship ramp"};rampPaint.SetColor("_BaseColor",new Color(.30f,.29f,.25f));
                rampPaint.SetColor("_EmissiveColor",new Color(.30f,.29f,.25f)*1400);HDMaterial.ValidateMaterial(rampPaint);NightGlow(rampPaint);
                ramp.GetComponent<Renderer>().sharedMaterial=rampPaint;
                for(int i=0;i<12;i++)Stripe(ramp,"Ramp tread",new Vector3(0,.56f,-.44f+i*.08f),new Vector3(.82f,.14f,.012f),gridDoorMaterial);
                foreach(int side in new[]{-1,1}){
                    Stripe(ramp,"Ramp rail",new Vector3(side*.47f,.75f,0),new Vector3(.06f,.55f,1),steel);
                    Stripe(ramp,"Ramp edge",new Vector3(side*.42f,.53f,0),new Vector3(.03f,.08f,1),warning);
                }
                PoseRamp((float)access.footY);
                GridLight(new Vector3(0,(float)access.topY+2.6f,(float)access.hatchZ-1.2f),40000,12);
            }
            if(deck.hasNavigationTable){
                var table=Local(deck.navigationTable);
                GridLight(table+Vector3.up*1.2f,9000,5);
            }
            if(deck.hasStairs){
                var head=new Vector3((float)deck.stairX,(float)deck.stairTopY,(float)deck.stairTopZ);var foot=head+new Vector3(0,-(float)ShipDeck.StairRise,(float)ShipDeck.StairRun);
                var delta=head-foot;var rotation=Quaternion.LookRotation(delta.normalized,Vector3.up);
                var stair=Part("Bay stair ramp",(head+foot)*.5f-rotation*Vector3.up*.08f,new Vector3((float)ShipDeck.StairHalf*2,.16f,delta.magnitude),steel,rotation,true);
                for(int i=0;i<14;i++)Stripe(stair,"Bay stair tread",new Vector3(0,.62f,-.46f+i*.07f),new Vector3(.86f,.3f,.006f),gridDoorMaterial!=null?gridDoorMaterial:steel);
                foreach(int side in new[]{-1,1})Stripe(stair,"Bay stair edge",new Vector3(side*.47f,.7f,0),new Vector3(.04f,.5f,1),engine);
            }
            // One lamp in each pair of rooms keeps the decks readable without shadows.
            int count=0;
            foreach(var part in deck.grid.blueprint.parts){
                if(deck.grid.Part(part.id)!=part||ShipParts.Find(part.part).kind!=ShipPartKind.Room||part.part=="shaft")continue;
                if(count++%2==0)GridLight(Local(ShipDeck.Centre(part.cell))+Vector3.up*.9f,14000,6);
            }
        }
        /// <summary>A collision-free detail in a parent part's unit space.</summary>
        void Stripe(Transform parent,string name,Vector3 at,Vector3 size,Material material){
            var strip=Part(name,Vector3.zero,Vector3.one,material,Quaternion.identity,true);
            strip.SetParent(parent,false);strip.localPosition=at;strip.localRotation=Quaternion.identity;strip.localScale=size;UnityEngine.Object.DestroyImmediate(strip.GetComponent<Collider>());
        }
        /// <summary>Slopes the ramp from the given ground height up to the sill.</summary>
        void PoseRamp(float foot){
            var access=assembly.Access;var start=new Vector3(0,foot,(float)access.footZ);var delta=new Vector3(0,(float)access.topY,(float)access.topZ)-start;
            var rotation=Quaternion.Euler(-Mathf.Atan2(delta.y,delta.z)*Mathf.Rad2Deg,0,0);
            ramp.localPosition=start+delta*.5f-rotation*Vector3.up*.2f;ramp.localRotation=rotation;ramp.localScale=new Vector3((float)access.rampHalf*2,.4f,delta.magnitude);
        }
        void GridLight(Vector3 local,float lumens,float range){CabinLight(local);var light=cabinLights[cabinLights.Count-1];light.color=new Color(1,.80f,.58f);light.intensity=lumens;light.range=range;}

        bool GridDeckContact(Vector3 local,out VehicleGroundContact contact){
            contact=default;var deck=assembly.Deck;
            float floor;
            // The bay and its lip come first: vehicles drive on that floor, not the deck above.
            if(InBay(local,1)&&local.y<(float)deck.bayCeiling-.5f)floor=(float)deck.bayFloor;
            else{var room=deck.RoomAt(local.x,System.Math.Max(local.y,(float)ShipDeck.FloorY+.5f),local.z);if(room==null)return false;floor=(float)ShipDeck.Centre(room.cell).y-1.25f;}if(local.y<floor-1.2f)return false;
            contact.position=LocalToBodyPrecise(new Vector3(local.x,floor,local.z));contact.normal=Rotation*Vector3.up;return true;
        }
        bool InBay(Vector3 local,float front){
            if(assembly==null||!assembly.Grid)return false;var deck=assembly.Deck;
            return deck.hasBay&&local.x>deck.bayMinX&&local.x<deck.bayMaxX&&local.z>deck.bayAft&&local.z<deck.bayFront+front&&local.y>deck.bayFloor-1.2&&local.y<deck.bayCeiling;
        }
        /// <summary>Whether a walker has just stepped out of the vehicle bay's open front.</summary>
        internal bool LeftBay(Vector3 previous,Vector3 next)=>InBay(previous,1)&&next.z>assembly.Deck.bayFront+.6;
        Bounds GridBounds(){
            var deck=assembly.Deck;var bounds=new Bounds();
            bounds.SetMinMax(new Vector3((float)deck.minX,(float)deck.minY,(float)deck.minZ),new Vector3((float)deck.maxX,(float)deck.maxY,(float)deck.maxZ));return bounds;
        }
    }
}
