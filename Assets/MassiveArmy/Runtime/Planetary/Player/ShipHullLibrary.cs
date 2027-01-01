using System;
using System.Collections.Generic;
using System.IO;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    /// <summary>Exterior hull authored per module (ArtSource/ModularShip/Hull). Presentation only:
    /// it is derived from the module graph, so saves, network messages and contacts are untouched.</summary>
    internal static class ShipHullLibrary {
        internal const string Resource="MassiveArmy/ShipArt/HullCatalogue",Interior="MassiveArmy/ShipArt/InteriorCatalogue";
        internal const int Levels=3;
        internal enum Condition:byte {Always,SocketFree,SocketOccupied}
        internal sealed class Piece {public string module,socket;public Condition condition;public int lod;public Vector3[] positions,normals;public Color32[] colours;public int[] indices;}
        static readonly Dictionary<string,List<Piece>> catalogues=new Dictionary<string,List<Piece>>();

        internal static List<Piece> Load(string resource){
            if(catalogues.TryGetValue(resource,out var known))return known;
            var asset=Resources.Load<TextAsset>(resource);if(asset==null)return null;
            var loaded=new List<Piece>();
            using(var reader=new BinaryReader(new MemoryStream(asset.bytes,false))){
                if(reader.ReadInt32()!=0x4C554853||reader.ReadInt32()!=1)throw new InvalidOperationException("Unsupported ship hull catalogue");
                int count=reader.ReadInt32();
                for(int i=0;i<count;i++){
                    var piece=new Piece{module=Text(reader),condition=(Condition)reader.ReadByte(),socket=Text(reader),lod=reader.ReadByte()};
                    int vertices=reader.ReadInt32(),indices=reader.ReadInt32();
                    piece.positions=new Vector3[vertices];piece.normals=new Vector3[vertices];piece.colours=new Color32[vertices];piece.indices=new int[indices];
                    for(int v=0;v<vertices;v++){
                        piece.positions[v]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        piece.normals[v]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                        piece.colours[v]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
                    }
                    for(int n=0;n<indices;n++)piece.indices[n]=reader.ReadInt32();
                    loaded.Add(piece);
                }
            }
            Resources.UnloadAsset(asset);catalogues.Add(resource,loaded);return loaded;
        }
        static string Text(BinaryReader reader)=>System.Text.Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadByte()));

        /// <summary>A socket is taken when a child hangs from it or the module itself is plugged in by it.</summary>
        static bool Occupied(ShipAssembly ship,ShipModuleRecord module,string socket)=>ship.Occupied(module.id,socket)||module.parent!=0&&module.inputSocket==socket;

        /// <summary>One ship-local mesh for a level of detail, or null when no catalogue is present.</summary>
        internal static Mesh Build(ShipAssembly ship,int lod,string resource=Resource){
            var pieces=ship==null?null:Load(resource);if(pieces==null)return null;
            var positions=new List<Vector3>();var normals=new List<Vector3>();var colours=new List<Color32>();var indices=new List<int>();
            foreach(var module in ship.modules){
                var rotation=Quaternion.Euler(0,module.pose.yaw,0);var at=new Vector3((float)module.pose.x,(float)module.pose.y,(float)module.pose.z);
                foreach(var piece in pieces){
                    if(piece.lod!=lod||piece.module!=module.definition)continue;
                    if(piece.condition!=Condition.Always&&Occupied(ship,module,piece.socket)!=(piece.condition==Condition.SocketOccupied))continue;
                    int first=positions.Count;
                    for(int i=0;i<piece.positions.Length;i++){positions.Add(at+rotation*piece.positions[i]);normals.Add(rotation*piece.normals[i]);}
                    colours.AddRange(piece.colours);
                    foreach(int index in piece.indices)indices.Add(first+index);
                }
            }
            if(indices.Count==0)return null;
            var mesh=new Mesh{name=(resource==Interior?"Ship interior dressing LOD":"Ship exterior hull LOD")+lod,indexFormat=positions.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(positions);mesh.SetNormals(normals);mesh.SetColors(colours);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();return mesh;
        }
    }
}
