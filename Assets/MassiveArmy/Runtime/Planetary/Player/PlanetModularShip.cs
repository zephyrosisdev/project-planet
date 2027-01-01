using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    static class ShipPrototypeLibrary {
        static Dictionary<string,ColonyPrototypeAsset> assets;
        internal static ColonyPrototypeAsset Find(string id){if(assets==null){var text=Resources.Load<TextAsset>("MassiveArmy/ShipArt/ModularShipCatalogue");if(text==null)return null;var data=JsonUtility.FromJson<ColonyPrototypeCatalogue>(text.text);assets=new Dictionary<string,ColonyPrototypeAsset>();foreach(var asset in data.assets)assets.Add(asset.id,asset);}return assets.TryGetValue(id,out var result)?result:null;}
    }
    public sealed partial class PlanetSpacecraft {
        internal static readonly FramePose PilotChairCentre=ShipModules.P(0,-2.6,0),PilotBackrestCentre=ShipModules.P(0,-1.8,-.5);
        internal static readonly Vector3 PilotChairSize=new Vector3(1.2f,.8f,1.2f),PilotBackrestSize=new Vector3(1.2f,1.3f,.25f);
        ShipAssembly assembly;long assemblyRevision=long.MinValue;Transform modularRoot;Material modularMaterial;Mesh moduleVisualMesh,moduleContactMesh,moduleGlassMesh;Mesh shipWireMesh;GameObject shipWireVisual;Material hullMaterial;readonly Mesh[] hullMeshes=new Mesh[ShipHullLibrary.Levels];float driveGlow=-1;Material dressingMaterial;Mesh dressingMesh,moduleNearMesh;
        public ShipAssembly Assembly=>assembly;
        internal void SetAssembly(ShipAssembly value){if(value==null||ReferenceEquals(assembly,value)&&assemblyRevision==value.revision)return;assembly=value;value.UpdatePower();if(!CockpitPowered)StopOrbitalVelocityHold();if(EnginePower<=0){AutoFlightActive=false;SetFlightAssistance(false);StopOrbitalVelocityHold();}RebuildModularSections();}
        static Vector3 Local(FramePose p)=>new Vector3((float)p.x,(float)p.y,(float)p.z);
        internal Vector3 ShipModulePoint(ShipModuleRecord m,FramePose p)=>Local(ShipModules.Transform(m.pose,p));
        bool TryBuildModularInterior(){
            if(ShipPrototypeLibrary.Find("hangar")==null)return false;
            assembly=ShipModules.Starter(1);assembly.Refit();modularMaterial=ColonyPrototypeLibrary.Material("Socketed ship armor");modularMaterial.SetFloat("_OpaqueVertexAlpha",1);
            // One shell covers hull and cabin, so keep outdoor skylight from flooding the rooms.
            modularMaterial.SetFloat("_SkyAmbientScale",.35f);
            modularMaterial.EnableKeyword("COLONY_CLUSTERED_LIGHTS");
            var hullShader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipHull");if(hullShader!=null)hullMaterial=new Material(hullShader){name="Ship exterior hull"};
            var dressingShader=Resources.Load<Shader>("MassiveArmy/ShipArt/ShipInterior");if(dressingShader!=null)dressingMaterial=new Material(dressingShader){name="Ship interior dressing"};
            RebuildModularSections();
            // These moving contacts keep the established carrier/door frame contract.
            if(assembly.Grid)return true;
            HatchAt("REAR HATCH",-38.25f,25.5f,aftControlStandOff:1.2f);HatchAt("INNER AIRLOCK",-31,8);
            Part("Bridge upper pressure bulkhead",new Vector3(0,4.25f,10),new Vector3(18.5f,3.5f,.5f),steel);
            foreach(int side in new[]{-1,1})Part("Hangar shoulder pressure bulkhead",new Vector3(side*17.5f,1,10),new Vector3(16.5f,10,.5f),steel);
            ramp=Part("Boarding ramp",new Vector3(0,-6,-44),new Vector3(12,.4f,13),steel,Quaternion.identity,true);
            CabinLight(new Vector3(0,0,-43));CabinLight(new Vector3(0,1,25));CabinLight(new Vector3(0,1,-31));CabinLight(new Vector3(0,1,-5));CabinLight(new Vector3(-18,1,-8));CabinLight(new Vector3(18,1,-15));
            FlushInteriorBatches();return true;
        }
        void FlushInteriorBatches(){foreach(var batch in batches){var mesh=new Mesh{name="Combined ship fittings"};mesh.CombineMeshes(batch.Value.ToArray(),true,true);interiorMeshes.Add(mesh);var visual=new GameObject("Shared ship fittings");visual.transform.SetParent(FittingRoot,false);visual.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=visual.AddComponent<MeshRenderer>();renderer.sharedMaterial=batch.Key;renderer.shadowCastingMode=batch.Key==window?ShadowCastingMode.Off:ShadowCastingMode.On;}batches.Clear();}
        void RebuildModularSections(){
            if(assembly==null||modularMaterial==null)return;if(assembly.Grid){RebuildGridShip();return;}if(modularRoot!=null){modularRoot.gameObject.SetActive(false);ArmyLifetime.Destroy(modularRoot.gameObject);}
            var root=new GameObject("Socketed ship modules · one aggregate flight body");root.transform.SetParent(hull.transform,false);modularRoot=root.transform;
            ArmyLifetime.Destroy(moduleVisualMesh);ArmyLifetime.Destroy(moduleContactMesh);ArmyLifetime.Destroy(moduleGlassMesh);ArmyLifetime.Destroy(moduleNearMesh);moduleNearMesh=null;
            var glazing=new ModularGeometry();var visualGeometry=new ModularGeometry();var contacts=new ModularGeometry();var nearGeometry=new ModularGeometry();bool dressed=dressingMaterial!=null&&hullMaterial!=null;var bays=new List<VehicleCarrierBay>();
            foreach(var m in assembly.modules){var asset=ShipPrototypeLibrary.Find(m.definition);if(asset==null)continue;var q=Quaternion.Euler(0,m.pose.yaw,0);var at=Local(m.pose);var authored=asset.Mesh("Ship "+m.definition);visualGeometry.AppendMesh(authored,at,q);
                // Dressed rooms draw their own shell up close; this one remains for distance and shadows.
                if(!ShipModules.Definitions[m.definition].room)nearGeometry.AppendMesh(authored,at,q);contacts.AppendMesh(asset.Collision(),at,q);
                var spec=ShipModules.Definitions[m.definition];
                ShipBridge.Walls(m.definition,(wall,size)=>contacts.Box(ShipModulePoint(m,wall),size,Color.white,Quaternion.Euler(0,m.pose.yaw+wall.yaw,0)));
                if(m.definition=="cockpit"){
                    var chair=ShipModulePoint(m,PilotChairCentre);var back=ShipModulePoint(m,PilotBackrestCentre);var seat=new Color(.11f,.1f,.09f);visualGeometry.Box(chair,PilotChairSize,seat,q);visualGeometry.Box(back,PilotBackrestSize,seat,q);
                    // The dressed bridge models its own seat.
                    if(!dressed){nearGeometry.Box(chair,PilotChairSize,seat,q);nearGeometry.Box(back,PilotBackrestSize,seat,q);}contacts.Box(chair,PilotChairSize,Color.white,q);contacts.Box(back,PilotBackrestSize,Color.white,q);
                    if(!assembly.Occupied(m.id,"forward")){ShipBridge.Glazing(glazing,point=>at+q*point,Color.white);
                        for(int i=0;i<ShipBridge.Segments;i++){ShipBridge.Collision(i,out var wall,out var size);contacts.Box(ShipModulePoint(m,wall),size,Color.white,Quaternion.Euler(0,m.pose.yaw+wall.yaw,0));}}
                }
                if(m.definition=="hangar")bays.Add(new VehicleCarrierBay{name="Hangar #"+m.id,interior=new Bounds(at,Abs(q*Vector3.right)*50+Abs(q*Vector3.forward)*46+Vector3.up*10),entrance=new Vector2(12,9)});
                foreach(var socket in spec.sockets)if(socket.kind=="Hull"&&!assembly.Occupied(m.id,socket.name)&&!(m.parent!=0&&m.inputSocket==socket.name)){
                    if(m.parent==0&&socket.name=="aft"||m.definition=="cockpit"&&socket.name=="forward")continue;
                    var capPoint=ShipModulePoint(m,socket.pose);var capRotation=Quaternion.Euler(0,m.pose.yaw+socket.pose.yaw,0);float w=m.definition=="hangar"?(socket.name=="engineering"?12:19):(float)spec.width;
                    var capSize=new Vector3(w,7,.35f);visualGeometry.Box(capPoint,capSize,new Color(.12f,.12f,.125f),capRotation);nearGeometry.Box(capPoint,capSize,new Color(.12f,.12f,.125f),capRotation);contacts.Box(capPoint,capSize,Color.white,capRotation);
                }
            }
            vehicleBays=bays.ToArray();moduleVisualMesh=visualGeometry.Build("Batched socketed ship sections");moduleContactMesh=contacts.Build("Connected ship walkable contacts");root.AddComponent<MeshFilter>().sharedMesh=moduleVisualMesh;
            var hullRenderer=root.AddComponent<MeshRenderer>();
            hullRenderer.sharedMaterial=modularMaterial;
            hullRenderer.shadowCastingMode=ShadowCastingMode.On;
            hullRenderer.receiveShadows=true;
            root.AddComponent<MeshCollider>().sharedMesh=moduleContactMesh;
            moduleGlassMesh=glazing.Build("Modular cockpit glazing");var glassObject=new GameObject("Cockpit windows");glassObject.transform.SetParent(modularRoot,false);glassObject.AddComponent<MeshFilter>().sharedMesh=moduleGlassMesh;var glassRenderer=glassObject.AddComponent<MeshRenderer>();glassRenderer.sharedMaterial=window;glassRenderer.shadowCastingMode=ShadowCastingMode.Off;
            var dressing=BuildInteriorDressing(root);var near=hullRenderer;
            if(dressed&&dressing!=null){
                moduleNearMesh=nearGeometry.Build("Fittings around the dressed rooms");
                var child=new GameObject("Near shell");child.transform.SetParent(root.transform,false);child.AddComponent<MeshFilter>().sharedMesh=moduleNearMesh;
                near=child.AddComponent<MeshRenderer>();near.sharedMaterial=modularMaterial;near.shadowCastingMode=ShadowCastingMode.Off;
                var shadows=new GameObject("Shell shadows");shadows.transform.SetParent(root.transform,false);shadows.AddComponent<MeshFilter>().sharedMesh=moduleVisualMesh;
                var caster=shadows.AddComponent<MeshRenderer>();caster.sharedMaterial=modularMaterial;caster.shadowCastingMode=ShadowCastingMode.ShadowsOnly;
                hullRenderer.shadowCastingMode=ShadowCastingMode.Off;
            }
            BuildExteriorHull(root,hullRenderer,near,glassRenderer,dressing,BuildShipScreens(root));
            assemblyRevision=assembly.revision;BuildShipPowerMesh();navigationStation?.Reposition();
        }
        // The hull follows the module graph; the walkable shell and its contacts above do not change.
        // Wall, deck and ceiling art laid over the walkable shell. No colliders: contacts stay with the shell.
        Renderer BuildInteriorDressing(GameObject root){
            ArmyLifetime.Destroy(dressingMesh);dressingMesh=null;
            if(dressingMaterial==null)return null;
            dressingMesh=ShipHullLibrary.Build(assembly,0,ShipHullLibrary.Interior);if(dressingMesh==null)return null;
            var child=new GameObject("Interior dressing");child.transform.SetParent(root.transform,false);child.AddComponent<MeshFilter>().sharedMesh=dressingMesh;
            var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=dressingMaterial;renderer.shadowCastingMode=ShadowCastingMode.Off;return renderer;
        }
        void BuildExteriorHull(GameObject root,Renderer shell,Renderer near,Renderer glazing,Renderer dressing,Renderer screens){
            for(int i=0;i<hullMeshes.Length;i++)ArmyLifetime.Destroy(hullMeshes[i]);
            if(hullMaterial==null)return;
            var levels=new Renderer[hullMeshes.Length];
            for(int i=0;i<hullMeshes.Length;i++){
                hullMeshes[i]=ShipHullLibrary.Build(assembly,i);if(hullMeshes[i]==null)return;
                var child=new GameObject("Exterior hull LOD"+i);child.transform.SetParent(root.transform,false);child.AddComponent<MeshFilter>().sharedMesh=hullMeshes[i];
                var renderer=child.AddComponent<MeshRenderer>();renderer.sharedMaterial=hullMaterial;renderer.shadowCastingMode=ShadowCastingMode.On;levels[i]=renderer;
            }
            var group=root.AddComponent<LODGroup>();
            var close=new List<Renderer>{levels[0],near,glazing};if(dressing!=null)close.Add(dressing);if(screens!=null)close.Add(screens);
            group.SetLODs(new[]{new LOD(.3f,close.ToArray()),new LOD(.08f,new[]{levels[1],shell,glazing}),new LOD(0,new[]{levels[2],shell})});
            SizeDetail(group);
        }
        // Drive glow follows power and the demand last applied by the flight integrator.
        void PresentDrive(){
            PresentScreens();PresentWarpField(Time.unscaledDeltaTime);PresentFoldCages(world!=null&&world.Paused?0:Time.unscaledDeltaTime);
            if(hullMaterial==null)return;
            float demand=PresentExhaust(world!=null&&world.Paused?0:Time.unscaledDeltaTime);
            float glow=Mathf.MoveTowards(Mathf.Max(0,driveGlow),demand,Time.unscaledDeltaTime*1.8f);
            if(Mathf.Approximately(glow,driveGlow))return;
            driveGlow=glow;hullMaterial.SetFloat("_DriveGlow",glow);
        }
        internal static Vector3 PowerPoint(ShipModuleRecord module){var socket=ShipModules.Socket(module,"power");return Local(socket==null?ShipModules.Transform(module.pose,ShipModules.P(0,1.5,0)):ShipModules.Transform(module.pose,socket.pose));}
        void BuildShipPowerMesh(){
            ArmyLifetime.Destroy(shipWireMesh);if(shipWireVisual==null){shipWireVisual=new GameObject("Ship power cable routes");shipWireVisual.transform.SetParent(hull.transform,false);shipWireVisual.AddComponent<MeshFilter>();shipWireVisual.AddComponent<MeshRenderer>().sharedMaterial=modularMaterial;}
            var g=new ModularGeometry();foreach(var wire in assembly.wires){var from=assembly.Module(wire.source);var to=assembly.Module(wire.target);if(from==null||to==null)continue;Vector3 previous=PowerPoint(from);foreach(var point in wire.route){ShipCableGeometry(g,previous,Local(point));previous=Local(point);}ShipCableGeometry(g,previous,PowerPoint(to));}
            shipWireMesh=g.Build("Ship power circuits");shipWireVisual.GetComponent<MeshFilter>().sharedMesh=shipWireMesh;
        }
        internal static void ShipCableGeometry(ModularGeometry geometry,Vector3 a,Vector3 b){
            // Sagged polyline ribbon, no physics objects or fluid simulation per span.
            Vector3 previous=a;for(int i=1;i<=12;i++){float t=i/12f;var point=Vector3.Lerp(a,b,t)-Vector3.up*(Mathf.Sin(t*Mathf.PI)*Mathf.Min(.4f,Vector3.Distance(a,b)*.025f));var direction=(point-previous).normalized;var right=Vector3.Cross(direction,Vector3.up);if(right.sqrMagnitude<.01f)right=Vector3.right;right=right.normalized*.035f;var up=Vector3.Cross(direction,right).normalized*.035f;var color=new Color(1,.3f,.025f,.2f);geometry.Quad(previous-right,point-right,point+right,previous+right,color);geometry.Quad(previous-up,previous+up,point+up,point-up,color);previous=point;}
        }
        internal bool ModuleContains(ShipModuleRecord m,Vector3 local,float padding=0){var d=ShipModules.Definitions[m.definition];if(!d.room)return false;var p=Quaternion.Euler(0,-m.pose.yaw,0)*(local-Local(m.pose));return Mathf.Abs(p.x)<d.width/2+padding&&Mathf.Abs(p.y)<d.height/2+padding&&Mathf.Abs(p.z)<d.depth/2+padding;}
        internal bool ModularInterior(Vector3 p){if(assembly==null)return false;if(assembly.Grid)return assembly.Deck.RoomAt(p.x,p.y,p.z,-.05)!=null;foreach(var m in assembly.modules)if(ModuleContains(m,p,-.3f))return true;return false;}
        internal bool ModularDeck(Double3 point,out VehicleGroundContact contact){contact=default;if(assembly==null)return false;var local=BodyToLocal(point);if(assembly.Grid)return GridDeckContact(local,out contact);foreach(var m in assembly.modules){var d=ShipModules.Definitions[m.definition];if(!d.room)continue;var p=Quaternion.Euler(0,-m.pose.yaw,0)*(local-Local(m.pose));float floor=-(float)d.height/2+.5f;if(Mathf.Abs(p.x)>d.width/2-.6||Mathf.Abs(p.z)>d.depth/2-.05||p.y<floor-1.2f)continue;var at=Local(m.pose)+Quaternion.Euler(0,m.pose.yaw,0)*new Vector3(p.x,floor,p.z);contact.position=LocalToBodyPrecise(at);contact.normal=Rotation*Vector3.up;return true;}return false;}
        internal float EnginePower=>FoldOutage?0:assembly==null?1:(float)assembly.PoweredFraction("main-engine");
        internal void CabinBounds(Vector3 eye,out Bounds a,out Bounds b){
            a=WeatherAft;b=WeatherBridge;if(assembly!=null&&assembly.Grid){a=b=GridBounds();return;}if(assembly==null||a.Contains(eye)||b.Contains(eye))return;
            foreach(var m in assembly.modules)if(ModuleContains(m,eye)){
                var spec=ShipModules.Definitions[m.definition];var q=Quaternion.Euler(0,m.pose.yaw,0);Vector3 size=Abs(q*Vector3.right)*(float)spec.width+Abs(q*Vector3.forward)*(float)spec.depth+Vector3.up*(float)spec.height;a=new Bounds(Local(m.pose),size);b=a;var parent=assembly.Module(m.parent);if(parent!=null&&ShipModules.Definitions[parent.definition].room){var d=ShipModules.Definitions[parent.definition];var pq=Quaternion.Euler(0,parent.pose.yaw,0);b=new Bounds(Local(parent.pose),Abs(pq*Vector3.right)*(float)d.width+Abs(pq*Vector3.forward)*(float)d.depth+Vector3.up*(float)d.height);}return;
            }
        }
        static Vector3 Abs(Vector3 p)=>new Vector3(Mathf.Abs(p.x),Mathf.Abs(p.y),Mathf.Abs(p.z));
        internal float ShipThrustScale=>assembly==null?1:assembly.Grid?(float)assembly.Deck.ThrustScale:assembly.PoweredCount("main-engine")*.5f*113000f/(float)Math.Max(1000,assembly.Mass);
        /// <summary>What lift jets add to a push along the ship's own up, on the same scale.</summary>
        internal float ShipLiftScale=>FoldOutage||assembly==null||!assembly.Grid?0:(float)assembly.Deck.LiftScale;
        internal float ThrusterPower=>FoldOutage?0:assembly==null?1:Mathf.Min(1,assembly.PoweredCount("thruster")*.25f);
        ShipModuleRecord PilotModule=>assembly?.Cockpit;
        internal static Vector3 PilotEyeInShip(ShipModuleRecord cockpit){
            if(cockpit!=null&&cockpit.id<0)return Local(ShipModules.Transform(cockpit.pose,ShipModules.P(0,.2,-.2)));
            var eye=PilotChairCentre;
            eye.y+=2.1;
            return cockpit==null?PilotEye:Local(ShipModules.Transform(cockpit.pose,eye));
        }
        internal static FramePose PilotInteractionPoint(ShipModuleRecord cockpit)=>cockpit==null
            ?ShipModules.P(0,-2.8,29.5):ShipModules.Transform(cockpit.pose,cockpit.id<0?ShipModules.P(0,-.35,-.4):PilotBackrestCentre);
        internal Vector3 PilotLocalEye=>PilotEyeInShip(PilotModule);
        internal Quaternion PilotLocalRotation=>PilotModule==null?Quaternion.identity:Quaternion.Euler(0,PilotModule.pose.yaw,0);
        internal Vector3 PilotSeatPoint=>Local(PilotInteractionPoint(PilotModule));
        internal Vector3 PilotExitPoint=>assembly!=null&&assembly.Grid&&PilotModule!=null?Local(assembly.Deck.pilotExit):PilotModule==null?PilotExit:ShipModulePoint(PilotModule,ShipModules.P(1.8,-3,-3));
        internal bool CockpitPowered=>assembly==null||PilotModule?.powered==true;
        internal string ShipPowerReadout=>assembly==null?"":$"\nSHIP {assembly.Mass/1000:0.0} t · DRIVE {EnginePower:P0} · RCS {ThrusterPower:P0}";
        void DisposeModularShip(){ArmyLifetime.Destroy(bubbleMaterial);ArmyLifetime.Destroy(bubbleMesh);DisposeShipScreens();DisposeGridFittings();ArmyLifetime.Destroy(moduleNearMesh);ArmyLifetime.Destroy(moduleVisualMesh);ArmyLifetime.Destroy(moduleContactMesh);ArmyLifetime.Destroy(moduleGlassMesh);ArmyLifetime.Destroy(shipWireMesh);ArmyLifetime.Destroy(modularMaterial);ArmyLifetime.Destroy(hullMaterial);ArmyLifetime.Destroy(dressingMaterial);ArmyLifetime.Destroy(dressingMesh);foreach(var mesh in hullMeshes)ArmyLifetime.Destroy(mesh);}
    }
}
