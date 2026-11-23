using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace MassiveArmy.Networking {
    // Entity instances are immutable for one publication. Cache public wire data
    // once, even when many subscribers need the same state.
    internal static class SurvivalSnapshotEncoding {
        static readonly List<SurvivalEntity> Empty=new List<SurvivalEntity>();
        static readonly byte[] Marker=Encoding.UTF8.GetBytes("\"changed\":[]");
        const int MaximumDecodedBytes=60000;
        const byte Deflated=1;
        internal static byte[] EncodeWire(byte[] json){
            if(json.Length<512||json.Length>MaximumDecodedBytes)return json;
            using(var output=new MemoryStream()){
                output.WriteByte(Deflated);
                output.WriteByte((byte)json.Length);
                output.WriteByte((byte)(json.Length>>8));
                using(var zip=new DeflateStream(output,System.IO.Compression.CompressionLevel.Fastest,true))zip.Write(json,0,json.Length);
                return output.Length<json.Length?output.ToArray():json;
            }
        }
        internal static SurvivalSnapshot DecodeWire(byte[] bytes){
            if(bytes.Length==0)throw new InvalidDataException("Empty snapshot");
            if(bytes[0]==Deflated){
                if(bytes.Length<4)throw new InvalidDataException("Truncated compressed snapshot");
                int size=bytes[1]|bytes[2]<<8;
                if(size<1||size>MaximumDecodedBytes)throw new InvalidDataException("Uncompressed snapshot length");
                using(var input=new MemoryStream(bytes,3,bytes.Length-3))
                using(var zip=new DeflateStream(input,CompressionMode.Decompress)){
                    var json=new byte[size];
                    int offset=0;
                    while(offset<size){
                        int read=zip.Read(json,offset,size-offset);
                        if(read==0)throw new InvalidDataException("Truncated snapshot body");
                        offset+=read;
                    }
                    if(zip.ReadByte()!=-1)throw new InvalidDataException("Snapshot exceeds declared length");
                    bytes=json;
                }
            }
            return JsonUtility.FromJson<SurvivalSnapshot>(Encoding.UTF8.GetString(bytes));
        }
        internal static byte[] Entity(SurvivalEntity entity)=>entity.encoded??(entity.encoded=Encoding.UTF8.GetBytes(JsonUtility.ToJson(entity)));
        internal static byte[] Encode(SurvivalSnapshot packet){
            var changes=packet.changed;byte[] core;
            packet.changed=Empty;
            try{core=Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet));}finally{packet.changed=changes;}
            if(changes==null||changes.Count==0)return core;
            int insertion=-1;
            for(int i=0;i<=core.Length-Marker.Length;i++){
                if(core[i]!=Marker[0])continue;int j=1;
                while(j<Marker.Length&&core[i+j]==Marker[j])j++;
                if(j==Marker.Length){insertion=i+Marker.Length-1;break;}
            }
            if(insertion<0)throw new InvalidOperationException("Snapshot changes field is missing");
            int length=core.Length+changes.Count-1;
            foreach(var entity in changes)length=checked(length+Entity(entity).Length);
            var output=new byte[length];Buffer.BlockCopy(core,0,output,0,insertion);int offset=insertion;
            for(int i=0;i<changes.Count;i++){
                if(i>0)output[offset++]=(byte)',';var bytes=Entity(changes[i]);
                Buffer.BlockCopy(bytes,0,output,offset,bytes.Length);offset+=bytes.Length;
            }
            Buffer.BlockCopy(core,insertion,output,offset,core.Length-insertion);return output;
        }
    }
}
