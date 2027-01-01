using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    /// <summary>Turns a grid design into meshes. Every piece comes from ShipForge and states when it shows, so hidden
    /// walls disappear, rooms open into each other and conduits grow arms towards their neighbours.
    /// Meshes are built per 8-cell chunk so an editor only has to rebuild what a change touched.</summary>
    internal static class ShipGridMesh {
        internal const int Chunk=8,Levels=2,GlassSlot=12;

        internal sealed class Result {
            public readonly List<Mesh> solid=new List<Mesh>(),glass=new List<Mesh>();
            public int triangles,vertices;
        }
        sealed class Buffer {
            public readonly List<Vector3> positions=new List<Vector3>(),normals=new List<Vector3>();
            public readonly List<Color32> colours=new List<Color32>();public readonly List<int> solid=new List<int>(),glass=new List<int>();
        }
        internal static bool Has(string part)=>ShipForge.Makes(part)||ShipForge.Knows(part);
        static Vector3 V(GridCell c)=>new Vector3(c.x,c.y,c.z);
        static int Floor(int v)=>v>=0?v/Chunk:-((-v+Chunk-1)/Chunk);

        static bool Shows(ShipGrid grid,ShipPart part,ShipHullLibrary.Piece piece,int top){
            int condition=(int)piece.condition;if(condition==0)return true;
            int face=System.Array.IndexOf(ShipParts.FaceNames,piece.socket);if(face<0)return false;
            var direction=GridTurn.Apply(part.turn,part.mirror,ShipParts.Faces[face]);
            if(part.cell.y>=top&&direction.y>0&&condition!=(int)ShipFace.Linked&&condition!=(int)ShipFace.Unlinked)return false;
            foreach(var cell in ShipGrid.Cells(part)){
                var state=grid.Face(part,cell,direction);
                if((int)state==condition)return true;
                if(condition==ForgeShow.Skin&&(state==ShipFace.Exposed||state==ShipFace.Covered&&ShipForgeJoints.Bare(grid,part,cell,ShipParts.Faces[face])))return true;
            }
            return false;
        }

        static void Append(Buffer into,ShipHullLibrary.Piece piece,ShipPart part){
            Append(into,piece,V(GridTurn.Right(part.turn)),V(GridTurn.Up(part.turn)),V(GridTurn.Forward(part.turn)),V(part.cell)*ShipBlueprint.CellSize,part.mirror);
        }
        static void Append(Buffer into,ShipHullLibrary.Piece piece,Vector3 right,Vector3 up,Vector3 forward,Vector3 origin,bool mirror){
            float flip=mirror?-1:1;
            Vector3 Turn(Vector3 p)=>right*(p.x*flip)+up*p.y+forward*p.z;
            int first=into.positions.Count;
            for(int i=0;i<piece.positions.Length;i++){into.positions.Add(origin+Turn(piece.positions[i]));into.normals.Add(Turn(piece.normals[i]));}
            into.colours.AddRange(piece.colours);
            var indices=piece.indices;
            for(int i=0;i+2<indices.Length;i+=3){
                var list=piece.colours[indices[i]].r/16==GlassSlot?into.glass:into.solid;
                list.Add(first+indices[i]);list.Add(first+indices[i+(mirror?2:1)]);list.Add(first+indices[i+(mirror?1:2)]);
            }
        }

        /// <summary>Cutaway removes everything above the main deck so the rooms and wiring can be seen.</summary>
        internal static Result Build(ShipGrid grid,int lod=0,bool cutaway=false)=>Build(grid,lod,cutaway?0:int.MaxValue,null);
        /// <summary>Everything up to the deck <paramref name="top"/>, which loses its ceilings unless it is int.MaxValue.
        /// With <paramref name="only"/>, just the parts it picks.</summary>
        internal static Result Build(ShipGrid grid,int lod,int top,System.Func<ShipPart,bool> only,bool moving=false){
            var result=new Result();
            var chunks=new Dictionary<GridCell,Buffer>();var power=grid.Power();
            var wanted=new List<(string,int,int)>{("cable",0,lod),("cable-live",0,lod),("holotable",0,lod),("pier",0,lod)};
            foreach(var part in grid.blueprint.parts)if(grid.Part(part.id)==part&&!ShipForge.Makes(part.part))wanted.Add((part.part,ShipForgeJoints.State(grid,part),lod));
            ShipForge.Prepare(wanted);
            foreach(var part in grid.blueprint.parts){
                if(grid.Part(part.id)!=part||part.cell.y>top||only!=null&&!only(part))continue;
                var key=new GridCell(Floor(part.cell.x),Floor(part.cell.y),Floor(part.cell.z));
                if(!chunks.TryGetValue(key,out var buffer))chunks.Add(key,buffer=new Buffer());
                void Emit(string module){
                    foreach(var piece in ShipForge.Part(module,module==part.part?ShipForgeJoints.State(grid,part):0,lod))if(Shows(grid,part,piece,top))Append(buffer,piece,part);
                }
                if(ShipForge.Makes(part.part))Append(buffer,ShipForge.Drive(part,lod,moving),part);else Emit(part.part);
                // Conduits inside closed hull pieces only show in the wiring view, where thin wedges cannot hide them.
                if(ShipParts.Find(part.part).kind==ShipPartKind.Cable&&only==null&&grid.Buried(part.cell))continue;
                if(ShipParts.Find(part.part).kind==ShipPartKind.Cable){
                    if(part.part!="cable")Emit("cable");
                    if(power.live.Contains(part.id))Emit("cable-live");
                }
            }
            if(only==null){if(lod==0)EmitPiers(grid,top,chunks);EmitTable(grid,lod,top,chunks);}
            foreach(var buffer in chunks.Values){
                Add(result.solid,buffer,buffer.solid,"Ship grid",result);
                Add(result.glass,buffer,buffer.glass,"Ship glazing",result);
            }
            return result;
        }
        static readonly HashSet<string> piered=new HashSet<string>{"corridor","habitat","quarters","engineering","cargo","reactor","airlock","navroom"};
        /// <summary>Where two inner walls meet, a chamfered pier takes the corner off the room. The corner a
        /// conduit climbs is left open so the run stays in view.</summary>
        static void EmitPiers(ShipGrid grid,int top,Dictionary<GridCell,Buffer> chunks){
            foreach(var part in grid.blueprint.parts){
                if(!piered.Contains(part.part)||grid.Part(part.id)!=part||part.cell.y>top||GridTurn.Up(part.turn).y!=1)continue;
                bool Wall(GridCell d){var f=grid.Face(part,part.cell,d);return f==ShipFace.Exposed||f==ShipFace.Covered;}
                var forward=new GridCell(0,0,1);var right=new GridCell(1,0,0);
                for(int i=0;i<4;i++){
                    if(Wall(forward)&&Wall(right)&&!Riser(grid,part.cell,forward+right)){
                        var key=new GridCell(Floor(part.cell.x),Floor(part.cell.y),Floor(part.cell.z));
                        foreach(var piece in ShipForge.Part("pier",0,0))Append(chunks[key],piece,V(right),Vector3.up,V(forward),V(part.cell)*ShipBlueprint.CellSize,false);
                    }
                    var next=right;right=-forward;forward=next;
                }
            }
        }
        static bool Riser(ShipGrid grid,GridCell cell,GridCell corner){
            var cable=grid.Cable(cell);if(cable==null)return false;
            if(!grid.Links(cell,new GridCell(0,1,0))&&!grid.Links(cell,new GridCell(0,-1,0)))return false;
            return GridTurn.Apply(cable.turn,cable.mirror,new GridCell(1,0,1)).Equals(corner);
        }
        /// <summary>The holotable sits where ShipDeck puts the navigation table: the middle of the
        /// navigation room's cells, a quarter metre below their centres.</summary>
        static void EmitTable(ShipGrid grid,int lod,int top,Dictionary<GridCell,Buffer> chunks){
            var pieces=ShipForge.Part("holotable",0,lod);
            ShipPart first=null;var sum=Vector3.zero;int count=0;
            foreach(var part in grid.blueprint.parts){
                if(part.part!="navroom"||grid.Part(part.id)!=part||part.cell.y>top)continue;
                first??=part;
                if(part.cell.y!=first.cell.y||Mathf.Abs(part.cell.x-first.cell.x)>1||Mathf.Abs(part.cell.z-first.cell.z)>1)continue;
                sum+=V(part.cell)*ShipBlueprint.CellSize;count++;
            }
            if(count==0)return;
            var at=sum/count+Vector3.down*.25f;
            var key=new GridCell(Floor(first.cell.x),Floor(first.cell.y),Floor(first.cell.z));
            if(!chunks.TryGetValue(key,out var buffer))chunks.Add(key,buffer=new Buffer());
            foreach(var piece in pieces){
                int start=buffer.positions.Count;
                for(int i=0;i<piece.positions.Length;i++){buffer.positions.Add(at+piece.positions[i]);buffer.normals.Add(piece.normals[i]);}
                buffer.colours.AddRange(piece.colours);
                foreach(int i in piece.indices)buffer.solid.Add(start+i);
            }
        }
        /// <summary>A mesh of one forged part on its own, for fittings that move.</summary>
        internal static Mesh Single(ForgePart part,string name){
            var buffer=new Buffer();var result=new Result();
            foreach(var piece in part.Finish())Append(buffer,piece,Vector3.right,Vector3.up,Vector3.forward,Vector3.zero,false);
            Add(result.solid,buffer,buffer.solid,name,result);return result.solid[0];
        }
        /// <summary>A piece made straight from the kernel, in its own frame.</summary>
        internal static Mesh Single(ForgeMesh part,string name){
            var buffer=new Buffer();var result=new Result();
            Append(buffer,part.Piece(name),Vector3.right,Vector3.up,Vector3.forward,Vector3.zero,false);
            Add(result.solid,buffer,buffer.solid,name,result);return result.solid[0];
        }
        static void Add(List<Mesh> meshes,Buffer buffer,List<int> indices,string name,Result result){
            if(indices.Count==0)return;
            var mesh=new Mesh{name=name,indexFormat=buffer.positions.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(buffer.positions);mesh.SetNormals(buffer.normals);mesh.SetColors(buffer.colours);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();
            meshes.Add(mesh);result.triangles+=indices.Count/3;result.vertices+=buffer.positions.Count;
        }
    }
}
