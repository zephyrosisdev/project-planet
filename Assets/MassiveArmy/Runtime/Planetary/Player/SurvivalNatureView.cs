using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
 internal static class SurvivalNatureArt {
  internal static Material Material(Material source,bool instanced=false){var template=instanced?Resources.Load<Material>("MassiveArmy/SurvivalNatureInstanced"):null;var result=template!=null?new Material(template):new Material(Shader.Find("HDRP/Lit"));result.enableInstancing=true;Color c=source!=null&&source.HasProperty("_BaseColor")?source.GetColor("_BaseColor"):source!=null&&source.HasProperty("_Color")?source.color:Color.white;result.SetColor("_BaseColor",c);if(result.HasProperty("_Smoothness"))result.SetFloat("_Smoothness",.15f);return result;}
  internal static GameObject Equip(string path,Transform parent){if(string.IsNullOrEmpty(path)||!path.StartsWith("MassiveArmy/SurvivalNature/",StringComparison.Ordinal))return null;var prefab=Resources.Load<GameObject>(path);if(prefab==null)return null;var go=UnityEngine.Object.Instantiate(prefab,parent,false);var lifetime=go.AddComponent<SurvivalNatureHeldMaterials>();var palette=new Dictionary<Material,Material>();foreach(var renderer in go.GetComponentsInChildren<MeshRenderer>()){renderer.gameObject.layer=2;renderer.shadowCastingMode=ShadowCastingMode.Off;var mats=renderer.sharedMaterials;for(int i=0;i<mats.Length;i++){if(mats[i]==null)continue;if(!palette.TryGetValue(mats[i],out var replacement)){replacement=Material(mats[i]);palette.Add(mats[i],replacement);lifetime.owned.Add(replacement);}mats[i]=replacement;}renderer.sharedMaterials=mats;}foreach(var collider in go.GetComponentsInChildren<Collider>()){collider.enabled=false;UnityEngine.Object.Destroy(collider);}go.layer=2;go.transform.localPosition=new Vector3(.3f,-.35f,.5f);go.transform.localRotation=Quaternion.identity;go.transform.localScale=Vector3.one;return go;}
 }
 internal sealed class SurvivalNatureHeldMaterials:MonoBehaviour {internal readonly List<Material> owned=new List<Material>();void OnDestroy(){foreach(var mat in owned)if(mat!=null)UnityEngine.Object.Destroy(mat);}}
 internal sealed class SurvivalNatureView:IDisposable {
  sealed class Part {internal int submesh;internal Mesh mesh;internal Material material;internal Matrix4x4 local;internal bool leg;internal Vector3 pivot;internal int phase;internal readonly List<Matrix4x4> transforms=new List<Matrix4x4>(),casters=new List<Matrix4x4>();}
  sealed class Model {internal Part[] parts;}
  const string BorgPath="MassiveArmy/BorgVegetation/";
  readonly SurvivalGroundCover groundCover;
  readonly Action<SurvivalGroundCover.Plant> presentGroundPlant;
  readonly Plane[] viewPlanes=new Plane[6];
  sealed class Track {internal FramePose target;internal Double3 visual;internal Quaternion rotation;}
  readonly PlanetDevelopment world;readonly Dictionary<(string name,int lod),Model> models=new Dictionary<(string,int),Model>();readonly Dictionary<Material,Material> materials=new Dictionary<Material,Material>();readonly Dictionary<long,Track> tracks=new Dictionary<long,Track>();readonly HashSet<long> live=new HashSet<long>();readonly List<long> expired=new List<long>();readonly Matrix4x4[] batch=new Matrix4x4[511];
  internal int VisibleNodes {get;private set;}
  internal double ClosestDistance {get;private set;}
  internal SurvivalNatureView(PlanetDevelopment world){this.world=world;groundCover=new SurvivalGroundCover(world);presentGroundPlant=PresentGroundCover;}
  static Matrix4x4 LocalMatrix(Transform root,Transform child){var result=Matrix4x4.identity;for(var part=child;part!=null&&part!=root;part=part.parent)result=Matrix4x4.TRS(part.localPosition,part.localRotation,part.localScale)*result;return result;}
  Model Load(string name,string borg=null,int lod=0,float height=0)
  {
   var key=(borg??name,lod);
   if(models.TryGetValue(key,out var found))return found;
   var prefab=Resources.Load<GameObject>(borg==null?"MassiveArmy/SurvivalNature/"+name:BorgPath+borg);
   if(prefab==null)return models[key]=new Model{parts=Array.Empty<Part>()};
   var result=new List<Part>();
   float minY=float.PositiveInfinity,maxY=float.NegativeInfinity;
   foreach(var filter in prefab.GetComponentsInChildren<MeshFilter>())
   {
    var renderer=filter.GetComponent<MeshRenderer>();
    var mesh=filter.sharedMesh;
    if(renderer==null||mesh==null)continue;
    var local=LocalMatrix(prefab.transform,filter.transform);
    var bounds=mesh.bounds;
    if(borg!=null)
    {
     // Normalize all LODs against the same near silhouette and ground level.
     int lodAt=filter.name.LastIndexOf("_LOD",StringComparison.Ordinal);
     if(lodAt<0||filter.name.EndsWith("_LOD0",StringComparison.Ordinal))
     {
      var center=local.MultiplyPoint3x4(bounds.center);
      float extent=Mathf.Abs(local.m10)*bounds.extents.x+Mathf.Abs(local.m11)*bounds.extents.y+Mathf.Abs(local.m12)*bounds.extents.z;
      minY=Mathf.Min(minY,center.y-extent);
      maxY=Mathf.Max(maxY,center.y+extent);
     }
     if(lodAt>=0&&!filter.name.EndsWith("_LOD"+lod,StringComparison.Ordinal))continue;
    }
    var palette=renderer.sharedMaterials;
    for(int submesh=0;submesh<mesh.subMeshCount&&submesh<palette.Length;submesh++)
    {
     var source=palette[submesh];
     if(source==null)continue;
     var mat=source;
     if(borg==null&&!materials.TryGetValue(source,out mat))
     {
      mat=SurvivalNatureArt.Material(source,true);
      materials.Add(source,mat);
     }
     bool leg=filter.name.Contains("_leg");
     int phase=filter.name.EndsWith("0")||filter.name.EndsWith("3")?0:1;
     result.Add(new Part{submesh=submesh,mesh=mesh,material=mat,local=local,leg=leg,pivot=new Vector3(bounds.center.x,bounds.max.y,bounds.center.z),phase=phase});
    }
   }

   if(height>0&&maxY-minY>.01f)
   {
    float scale=height/(maxY-minY);
    var fit=Matrix4x4.Scale(Vector3.one*scale)*Matrix4x4.Translate(Vector3.down*minY);
    foreach(var part in result)part.local=fit*part.local;
   }
   return models[key]=new Model{parts=result.ToArray()};
  }

  Model NodeModel(string name,double range,float height)
  {
   int treeLod=range<35?0:range<95?1:2;
   Model art;
   switch(name)
   {
    case "oak-tree": art=Load(null,"Cypress",treeLod,height);break;
    case "pine-tree": art=Load(null,"Conifer",treeLod,height);break;
    case "kindling-bush": art=Load(null,"Bush_A",height:height);break;
    default: return Load(name);
   }
   return art.parts.Length==0?Load(name):art;
  }

  void PresentGroundCover(SurvivalGroundCover.Plant plant)
  {
   var position=world.RenderBodyPosition(plant.position);
   if(!WithinView(position,2))return;
   Model model;
   switch(plant.kind)
   {
    case SurvivalGroundCover.Kind.Grass: model=Load(null,"Grass_A",height:.55f);break;
    case SurvivalGroundCover.Kind.DryGrass: model=Load(null,"GrassDry_A",height:.50f);break;
    case SurvivalGroundCover.Kind.Fern: model=Load(null,"Fern_A",height:.65f);break;
    default: model=Load(null,"BushDry_A",height:.95f);break;
   }
   var up=PlanetPrecisionPolicy.Direction(plant.position);
   var rotation=Quaternion.FromToRotation(Vector3.up,up)*Quaternion.Euler(0,plant.yaw,0);
   var root=Matrix4x4.TRS(position,rotation,Vector3.one*plant.scale);
   bool cast=(position-world.View.transform.position).sqrMagnitude<24*24;
   foreach(var part in model.parts)(cast?part.casters:part.transforms).Add(root*part.local);
  }
  bool WithinView(Vector3 position,float margin)
  {
   foreach(var plane in viewPlanes)
    if(plane.GetDistanceToPoint(position)<-margin)return false;
   return true;
  }
  internal void Present(IEnumerable<SurvivalNatureNode> nodes,float clockScale=1,Func<SurvivalNatureNode,bool> allowed=null){VisibleNodes=0;ClosestDistance=double.PositiveInfinity;foreach(var model in models.Values)foreach(var part in model.parts){part.transforms.Clear();part.casters.Clear();}live.Clear();var observer=world.RenderToBody(world.View.transform.position);
   GeometryUtility.CalculateFrustumPlanes(world.View,viewPlanes);
   foreach(var node in nodes){if(node.stage==2||node.pose.body!=world.definition.bodyId)continue;var def=SurvivalNatureCatalogue.Definitions[node.kind];var point=new Double3(node.pose.x,node.pose.y,node.pose.z);double range=(point-observer).Magnitude;ClosestDistance=Math.Min(ClosestDistance,range);if(range>550||allowed?.Invoke(node)==false)continue;VisibleNodes++;string name=node.stage==1&&!def.animal?"stump":def.model;var renderPoint=world.RenderBodyPosition(point);
    bool cast=range<105&&node.kind!="pebbles";
    if(!cast&&(name=="oak-tree"||name=="pine-tree"||name=="kindling-bush")&&!WithinView(renderPoint,(float)def.height*1.5f))continue;
    var model=NodeModel(name,range,(float)def.height);var up=PlanetPrecisionPolicy.Direction(point);var rotation=Quaternion.FromToRotation(Vector3.up,up)*Quaternion.Euler(0,node.pose.yaw,0);bool moving=false;
    if(def.animal){live.Add(node.id);if(!tracks.TryGetValue(node.id,out var track)){track=new Track{visual=point,rotation=rotation,target=node.pose};tracks.Add(node.id,track);}double distance=(point-track.visual).Magnitude;moving=distance>.025;if(distance>15||track.target.body!=node.pose.body){track.visual=point;track.rotation=rotation;}else{double amount=1-Math.Exp(-18*Time.unscaledDeltaTime*Math.Max(1,clockScale));track.visual+=(point-track.visual)*amount;track.rotation=Quaternion.Slerp(track.rotation,rotation,(float)amount);}track.target=node.pose;point=track.visual;rotation=track.rotation;if(node.stage==1){point+=new Double3(rotation*new Vector3((float)(def.height*.5),.35f,0));rotation*=Quaternion.Euler(0,0,90);}}
    float scale=node.kind=="pebbles"?.3f:1;var root=Matrix4x4.TRS(def.animal?world.RenderBodyPosition(point):renderPoint,rotation,Vector3.one*scale);foreach(var part in model.parts){var local=part.local;if(part.leg&&def.animal&&node.stage==0&&moving){float angle=Mathf.Sin((float)Time.timeAsDouble*7*Math.Max(1,clockScale)+(part.phase==0?0:Mathf.PI))*22;local=local*Matrix4x4.Translate(part.pivot)*Matrix4x4.Rotate(Quaternion.Euler(angle,0,0))*Matrix4x4.Translate(-part.pivot);}(cast?part.casters:part.transforms).Add(root*local);}
   }
   groundCover.Present(observer,presentGroundPlant);
   expired.Clear();foreach(long id in tracks.Keys)if(!live.Contains(id))expired.Add(id);foreach(long id in expired)tracks.Remove(id);
   foreach(var model in models.Values)foreach(var part in model.parts){
    Draw(part,part.transforms,ShadowCastingMode.Off);
    Draw(part,part.casters,ShadowCastingMode.On);
   }
  }
  void Draw(Part part,List<Matrix4x4> transforms,ShadowCastingMode shadows){
   for(int at=0;at<transforms.Count;at+=batch.Length){
    int count=Math.Min(batch.Length,transforms.Count-at);transforms.CopyTo(at,batch,0,count);
    Graphics.DrawMeshInstanced(part.mesh,part.submesh,part.material,batch,count,null,shadows,true,0,world.View);
   }
  }
  public void Dispose(){foreach(var mat in materials.Values)UnityEngine.Object.Destroy(mat);materials.Clear();models.Clear();tracks.Clear();}
 }
}
