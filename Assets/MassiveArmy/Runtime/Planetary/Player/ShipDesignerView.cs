using System;
using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    /// <summary>Draws a design into a texture with its own shader and lighting, and finds the cell under a pointer.
    /// It draws only when asked, so an idle designer costs the graphics card nothing.</summary>
    internal sealed class ShipDesignerView:IDisposable {
        const float Cell=ShipBlueprint.CellSize,FieldOfView=38;
        static readonly int Tint=Shader.PropertyToID("_DesignTint"),Grow=Shader.PropertyToID("_DesignGrow"),Model=Shader.PropertyToID("_DesignModel"),ViewProjection=Shader.PropertyToID("_DesignViewProjection"),EyeAt=Shader.PropertyToID("_DesignEye");
        internal static readonly Color Background=new Color(.052f,.052f,.05f);
        readonly Material material;readonly CommandBuffer commands=new CommandBuffer{name="Ship designer"};
        ShipGridMesh.Result ship,wires,dead;readonly List<(ShipGridMesh.Result mesh,Vector3 at)> ghost=new List<(ShipGridMesh.Result,Vector3)>();
        Mesh floor,outlines;bool ghostFits,wiring;int floorLevel=int.MinValue;
        readonly List<Vector3> points=new List<Vector3>();readonly List<Color> colours=new List<Color>();
        float thicken;
        internal RenderTexture Target {get;private set;}
        internal float yaw=35,pitch=28,distance=60;internal Vector3 focus;
        internal int Triangles=>ship?.triangles??0;

        internal ShipDesignerView(){material=new Material(Resources.Load<Shader>("MassiveArmy/ShipArt/ShipDesignView")){hideFlags=HideFlags.DontSave};}

        internal Quaternion Facing=>Quaternion.Euler(pitch,yaw+180,0);
        internal Vector3 Eye=>focus-Facing*Vector3.forward*distance;

        /// <summary>Makes the texture match a size in pixels. Returns true when it was replaced.</summary>
        internal bool Resize(int width,int height){
            width=Mathf.Clamp(width,64,3840);height=Mathf.Clamp(height,64,2160);
            if(Target!=null&&Target.width==width&&Target.height==height)return false;
            ArmyLifetime.Destroy(Target);Target=NewTarget(width,height);return true;
        }
        static RenderTexture NewTarget(int width,int height){var t=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){name="Ship designer view",antiAliasing=4,hideFlags=HideFlags.DontSave};t.Create();return t;}

        static void Drop(ShipGridMesh.Result meshes){if(meshes==null)return;foreach(var m in meshes.solid)ArmyLifetime.Destroy(m);foreach(var m in meshes.glass)ArmyLifetime.Destroy(m);}

        /// <summary>Rebuilds the ship's meshes. A top deck hides everything above it; the wiring view fades the hull.</summary>
        internal void Show(ShipGrid grid,int top,bool showWiring){
            Drop(ship);Drop(wires);Drop(dead);wires=dead=null;wiring=showWiring;
            ship=ShipGridMesh.Build(grid,showWiring?1:0,top,null);
            if(!showWiring)return;
            var power=grid.Power();
            wires=ShipGridMesh.Build(grid,0,top,p=>ShipParts.Find(p.part).kind==ShipPartKind.Cable&&power.live.Contains(p.id));
            dead=ShipGridMesh.Build(grid,0,top,p=>ShipParts.Find(p.part).kind==ShipPartKind.Cable&&!power.live.Contains(p.id));
        }
        internal void Ghost(List<ShipPart> parts,bool fits){
            foreach(var g in ghost)Drop(g.mesh);ghost.Clear();ghostFits=fits;if(parts==null)return;
            foreach(var part in parts){
                var alone=new ShipBlueprint();alone.parts.Add(new ShipPart{id=1,part=part.part,turn=part.turn,mirror=part.mirror,chambers=part.chambers});
                ghost.Add((ShipGridMesh.Build(new ShipGrid(alone),1,int.MaxValue,_=>true),At(part.cell)));
            }
        }
        internal static Vector3 At(GridCell c)=>new Vector3(c.x,c.y,c.z)*Cell;

        internal void ClearOutlines(){points.Clear();colours.Clear();}
        internal void Outline(ShipPart part,Color colour){
            var box=new Bounds(At(part.cell),Vector3.zero);foreach(var c in ShipGrid.Cells(part))box.Encapsulate(new Bounds(At(c),Vector3.one*Cell));
            Vector3 a=box.min,b=box.max;
            void Line(float x0,float y0,float z0,float x1,float y1,float z1){points.Add(new Vector3(x0,y0,z0));points.Add(new Vector3(x1,y1,z1));colours.Add(colour);colours.Add(colour);}
            foreach(float y in new[]{a.y,b.y}){Line(a.x,y,a.z,b.x,y,a.z);Line(b.x,y,a.z,b.x,y,b.z);Line(b.x,y,b.z,a.x,y,b.z);Line(a.x,y,b.z,a.x,y,a.z);}
            Line(a.x,a.y,a.z,a.x,b.y,a.z);Line(b.x,a.y,a.z,b.x,b.y,a.z);Line(b.x,a.y,b.z,b.x,b.y,b.z);Line(a.x,a.y,b.z,a.x,b.y,b.z);
        }
        static Mesh Lines(Mesh mesh,List<Vector3> at,List<Color> tint){
            if(mesh==null)mesh=new Mesh{name="Ship designer lines",hideFlags=HideFlags.DontSave,indexFormat=IndexFormat.UInt32};mesh.Clear();
            mesh.SetVertices(at);mesh.SetColors(tint);var order=new int[at.Count];for(int i=0;i<order.Length;i++)order[i]=i;
            mesh.SetIndices(order,MeshTopology.Lines,0);mesh.bounds=new Bounds(Vector3.zero,Vector3.one*1000);return mesh;
        }
        void Floor(int level){
            if(floorLevel==level&&floor!=null)return;floorLevel=level;const int reach=18;
            var at=new List<Vector3>();var tint=new List<Color>();float y=level*Cell-Cell*.5f;
            void Line(float x0,float z0,float x1,float z1,Color c){at.Add(new Vector3(x0,y,z0));at.Add(new Vector3(x1,y,z1));tint.Add(c);tint.Add(c);}
            float far=(reach+.5f)*Cell;
            for(int i=-reach;i<=reach+1;i++){float p=(i-.5f)*Cell;var c=new Color(.55f,.52f,.45f,i%5==0?.2f:.1f);Line(p,-far,p,far,c);Line(-far,p,far,p,c);}
            // The centreline, with a head at the bow end.
            var amber=new Color(1,.6f,.2f,.75f);Line(0,-far,0,far,amber);Line(0,far,-1.6f,far-3,amber);Line(0,far,1.6f,far-3,amber);
            floor=Lines(floor,at,tint);
        }

        Matrix4x4 Camera(out Matrix4x4 projection,float aspect){
            var look=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.TRS(Eye,Facing,Vector3.one).inverse;
            projection=Matrix4x4.Perspective(FieldOfView,aspect,Mathf.Max(.2f,distance*.02f),distance+400);return look;
        }
        internal void Render(int level){Floor(level);outlines=Lines(outlines,points,colours);Draw(Target,Background,true);}

        void Draw(RenderTexture target,Color back,bool dressing){
            var look=Camera(out var projection,(float)target.width/target.height);
            var c=commands;c.Clear();c.SetRenderTarget(target);c.ClearRenderTarget(true,true,back.linear);
            c.SetGlobalMatrix(ViewProjection,GL.GetGPUProjectionMatrix(projection,true)*look);c.SetGlobalVector(EyeAt,Eye);c.SetGlobalMatrix(Model,Matrix4x4.identity);
            void All(ShipGridMesh.Result r,int solidPass,Color tint,Color glass){
                if(r==null)return;c.SetGlobalVector(Tint,tint);foreach(var m in r.solid)c.DrawMesh(m,Matrix4x4.identity,material,0,solidPass);
                c.SetGlobalVector(Tint,glass);foreach(var m in r.glass)c.DrawMesh(m,Matrix4x4.identity,material,0,1);
            }
            var pane=new Color(.12f,.3f,.42f,.34f);
            c.SetGlobalFloat(Grow,thicken);
            if(wiring){
                All(ship,1,new Color(.42f,.44f,.46f,.022f),new Color(.12f,.3f,.42f,.03f));
                c.SetGlobalFloat(Grow,distance*.0022f);All(dead,3,new Color(.55f,.06f,.03f),Color.clear);All(wires,3,new Color(1,.42f,.06f),Color.clear);c.SetGlobalFloat(Grow,0);
            }
            else All(ship,0,Color.clear,pane);
            if(dressing){
                c.DrawMesh(floor,Matrix4x4.identity,material,0,2);
                var tint=ghostFits?new Color(1,.62f,.2f,.62f):new Color(1,.09f,.04f,.6f);
                foreach(var g in ghost){c.SetGlobalMatrix(Model,Matrix4x4.Translate(g.at));All(g.mesh,1,tint,tint);}
                c.SetGlobalMatrix(Model,Matrix4x4.identity);
                if(points.Count>0)c.DrawMesh(outlines,Matrix4x4.identity,material,0,4);
            }
            Graphics.ExecuteCommandBuffer(c);
        }

        /// <summary>A small picture of one part on its own, for the parts list.</summary>
        internal static Texture2D Picture(string part,int width,int height){
            // A room is known by what is in it, so its picture leaves the ceiling off.
            bool room=ShipParts.Find(part).kind==ShipPartKind.Room;
            using(var view=new ShipDesignerView{yaw=140,pitch=room?48:24}){
                var alone=new ShipBlueprint();alone.parts.Add(new ShipPart{id=1,part=part});
                // One piece of conduit is a stub, so show a junction.
                if(part=="cable")foreach(var c in new[]{new GridCell(1,0,0),new GridCell(-1,0,0),new GridCell(0,0,1)})alone.parts.Add(new ShipPart{id=alone.parts.Count+1,part=part,cell=c});
                view.ship=ShipGridMesh.Build(new ShipGrid(alone),0,room?0:int.MaxValue,_=>true);
                var box=new Bounds();bool first=true;
                foreach(var list in new[]{view.ship.solid,view.ship.glass})foreach(var m in list){if(first)box=m.bounds;else box.Encapsulate(m.bounds);first=false;}
                view.focus=box.center;view.distance=Mathf.Max(1,box.extents.magnitude)/Mathf.Sin(FieldOfView*.5f*Mathf.Deg2Rad)*.92f;
                if(part=="cable")view.thicken=.09f;
                view.Target=NewTarget(width,height);view.Draw(view.Target,new Color(.085f,.083f,.078f),false);
                var previous=RenderTexture.active;RenderTexture.active=view.Target;
                var image=new Texture2D(width,height,TextureFormat.RGB24,false){name=part,hideFlags=HideFlags.DontSave};image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply(false,true);
                RenderTexture.active=previous;return image;
            }
        }

        /// <summary>Looks at the whole ship.</summary>
        internal void Frame(ShipGrid grid){
            var box=new Bounds();bool first=true;
            foreach(var part in grid.blueprint.parts)foreach(var c in ShipGrid.Cells(part)){var b=new Bounds(At(c),Vector3.one*Cell);if(first)box=b;else box.Encapsulate(b);first=false;}
            if(first)box=new Bounds(Vector3.zero,Vector3.one*12);
            float narrow=Target==null?1:Mathf.Min(1,(float)Target.width/Target.height);
            focus=box.center;distance=Mathf.Clamp(box.extents.magnitude/Mathf.Sin(FieldOfView*.5f*Mathf.Deg2Rad)*.8f/narrow,14,220);
        }
        /// <summary>A ray through a point of the picture, given from 0 to 1 with zero at the top left.</summary>
        internal Ray RayAt(Vector2 point){
            float aspect=Target==null?1.6f:(float)Target.width/Target.height,half=Mathf.Tan(FieldOfView*.5f*Mathf.Deg2Rad);
            return new Ray(Eye,Facing*new Vector3((point.x*2-1)*half*aspect,(1-point.y*2)*half,1).normalized);
        }
        internal struct Hit {
            /// <summary>The part or conduit pointed at, if any.</summary>
            public ShipPart part;
            /// <summary>The occupied cell, and the empty one in front of it.</summary>
            public GridCell cell,open;public bool hasOpen;
        }
        /// <summary>Steps through the grid along a ray. With a deck cut open, that deck's floor stops the ray, so an empty
        /// place inside the ship can be pointed at, and a room on it is only hit through its floor or its far wall. With <paramref name="conduits"/> it passes through everything else.</summary>
        internal static bool Find(ShipGrid grid,Ray ray,int top,bool conduits,out Hit hit){
            hit=default;var at=ray.origin/Cell+Vector3.one*.5f;var way=ray.direction;int floorLevel=top==int.MaxValue?0:top;
            int[] cell={Mathf.FloorToInt(at.x),Mathf.FloorToInt(at.y),Mathf.FloorToInt(at.z)};
            var step=new int[3];var next=new float[3];var span=new float[3];
            for(int i=0;i<3;i++){step[i]=way[i]>0?1:-1;span[i]=Mathf.Abs(way[i])<1e-6f?float.PositiveInfinity:1/Mathf.Abs(way[i]);next[i]=float.IsInfinity(span[i])?span[i]:(way[i]>0?cell[i]+1-at[i]:at[i]-cell[i])*span[i];}
            var before=new GridCell();bool any=false;ShipPart room=null;var inside=new GridCell();
            for(int n=0;n<400;n++){
                var here=new GridCell(cell[0],cell[1],cell[2]);
                if(here.y<=top){
                    var found=conduits?grid.Cable(here):grid.Solid(here)??grid.Cable(here);
                    if(found!=null&&!conduits&&top!=int.MaxValue&&here.y==top&&step[1]<0&&ShipParts.Find(found.part).kind==ShipPartKind.Room){
                        room=found;inside=here;goto on;
                    }
                    if(room!=null&&found==null){hit.part=room;hit.cell=inside;hit.open=here;hit.hasOpen=true;return true;}
                    if(found!=null){hit.part=found;hit.cell=here;hit.open=before;hit.hasOpen=any&&before.y<=top;return true;}
                }
                on:before=here;any=true;
                int axis=next[0]<next[1]?(next[0]<next[2]?0:2):next[1]<next[2]?1:2;
                if(axis==1&&step[1]<0&&here.y==floorLevel&&top!=int.MaxValue){
                    if(room!=null){hit.part=room;hit.cell=inside;return true;}
                    hit.open=here;hit.hasOpen=true;return true;}
                cell[axis]+=step[axis];next[axis]+=span[axis];
            }
            // Nothing in the way: fall back to the main deck's floor.
            float down=(floorLevel*Cell-Cell*.5f-ray.origin.y)/way.y;if(float.IsNaN(down)||down<=0)return false;
            var spot=ray.origin+way*down;if(Mathf.Abs(spot.x)>90||Mathf.Abs(spot.z)>90)return false;
            hit.open=new GridCell(Mathf.RoundToInt(spot.x/Cell),floorLevel,Mathf.RoundToInt(spot.z/Cell));hit.hasOpen=grid.Solid(hit.open)==null;return hit.hasOpen;
        }

        public void Dispose(){
            Drop(ship);Drop(wires);Drop(dead);Ghost(null,false);ArmyLifetime.Destroy(floor);ArmyLifetime.Destroy(outlines);ArmyLifetime.Destroy(material);
            if(Target!=null){Target.Release();ArmyLifetime.Destroy(Target);Target=null;}commands.Release();
        }
    }
}
