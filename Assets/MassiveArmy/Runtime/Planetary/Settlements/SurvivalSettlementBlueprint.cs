using System;
using System.Collections.Generic;
using UnityEngine;

namespace MassiveArmy.Planetary
{
    // Records use the live construction catalogue and PlayerBuildAuthority's socket yaw law.
    // IDs are ordinal within a generated building and are qualified by SettlementPlot.BuildingId.
    internal static class SurvivalSettlementBlueprint
    {
        internal static PlayerModuleRecord[] Build(SettlementPlot plot, PlayerModuleProfile[] profiles)
        {
            if (!plot.HasBuilding) return Array.Empty<PlayerModuleRecord>();
            var records = new List<PlayerModuleRecord>();
            int width = plot.WidthCells, depth = plot.DepthCells;
            bool bay=plot.District==SurvivalDistrict.Industrial||plot.District==SurvivalDistrict.OilAndGas||plot.District==SurvivalDistrict.Agriculture;
            bool wide=plot.District==SurvivalDistrict.Commercial||plot.District==SurvivalDistrict.Civic||plot.District==SurvivalDistrict.Research;
            var entry=bay?PlayerModuleKind.GarageFrame:wide?PlayerModuleKind.DoorwayDouble:PlayerModuleKind.DoorwaySingle;
            var door=bay?PlayerModuleKind.GarageDoor:wide?PlayerModuleKind.DoorDouble:PlayerModuleKind.DoorSingle;
            var socket=bay?BuildSocketKind.GarageDoor:wide?BuildSocketKind.DoubleDoor:BuildSocketKind.SingleDoor;
            var floor = new PlayerModuleRecord[width, depth];
            var roof = new PlayerModuleRecord[width, depth];
            float grid = PlayerBuildingProfiles.Grid;
            int root=0;
            while(!plot.ContainsCell(root,0))root++;
            var origin=new Vector2Int(root,0);
            int entrance=plot.EntranceColumn();
            bool hasStair=plot.TryStairCell(out var stair);
            bool hasUpper=plot.UpperStorey&&hasStair;
            floor[root,0] = new PlayerModuleRecord { id=1, kind=PlayerModuleKind.FoundationSquare, parentSocket=-1,
                position=new Vector3((root*2+1-width)*grid*.5f, 0, (1-depth)*grid*.5f) };
            records.Add(floor[root,0]);

            PlayerModuleRecord Attach(PlayerModuleRecord parent, PlayerModuleKind kind, BuildSocketKind socketKind, float outward, float inputYaw = 0)
            {
                var source = profiles[(int)parent.kind];
                var target = profiles[(int)kind];
                int a = Socket(source.outputs, socketKind, outward), b = Socket(target.inputs, socketKind, inputYaw);
                var output = source.outputs[a]; var input = target.inputs[b];
                float yaw = PlayerBuildAuthority.SocketYaw(parent.yaw, output, input, target, 0);
                // Cardinal snapping avoids accumulating trigonometric residue across a terrace.
                yaw = Mathf.Round(Mathf.DeltaAngle(0, yaw) / 90f) * 90f;
                var position = parent.position + Quaternion.Euler(0, parent.yaw, 0) * output.point - Quaternion.Euler(0, yaw, 0) * input.point;
                var record = new PlayerModuleRecord { id=records.Count+1, kind=kind, parent=parent.id, parentSocket=a,
                    position=position, yaw=yaw, open=target.Door };
                records.Add(record);
                return record;
            }

            // A spanning tree follows the occupied footprint and works around a stairwell or a courtyard.
            void Fill(PlayerModuleRecord[,] level,PlayerModuleKind kind,BuildSocketKind edge,bool stairwell)
            {
                var queue=new Queue<Vector2Int>();
                queue.Enqueue(origin);
                void Extend(Vector2Int from,int dx,int dz,float yaw)
                {
                    int x=from.x+dx,z=from.y+dz;
                    if(!plot.ContainsCell(x,z)||stairwell&&x==stair.x&&z==stair.y||level[x,z]!=null)return;
                    level[x,z]=Attach(level[from.x,from.y],kind,edge,yaw,Mathf.DeltaAngle(0,yaw+180));
                    queue.Enqueue(new Vector2Int(x,z));
                }
                while(queue.Count>0)
                {
                    var cell=queue.Dequeue();
                    Extend(cell,1,0,90); Extend(cell,-1,0,-90); Extend(cell,0,1,0); Extend(cell,0,-1,180);
                }
            }
            Fill(floor,PlayerModuleKind.FoundationSquare,BuildSocketKind.FoundationEdge,false);

            PlayerModuleRecord roofSupport=null;
            for (int z=0; z<depth; z++)
                for (int x=0; x<width; x++)
                {
                    var tile=floor[x,z];
                    if(tile==null)continue;
                    if (!plot.ContainsCell(x-1,z)) Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,-90);
                    if (!plot.ContainsCell(x+1,z)) Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,90);
                    if (!plot.ContainsCell(x,z-1))
                    {
                        var south=Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,180);
                        if (x==root&&z==0) roofSupport=south;
                    }
                    if (!plot.ContainsCell(x,z+1))
                    {
                        bool hasDoor=z==depth-1&&(x==entrance || plot.Use==SettlementBuildingUse.TerraceHousing&&x==width/4);
                        var exterior=Attach(tile,hasDoor?entry:PlayerModuleKind.Wall,BuildSocketKind.WallBase,0);
                        if (hasDoor) Attach(exterior,door,socket,0);
                    }
                    if (plot.District==SurvivalDistrict.Residential && plot.Footprint==SettlementFootprint.Rectangle && width>=3 && x==width/2-1)
                    {
                        var partition=Attach(tile,z==depth/2?PlayerModuleKind.DoorwaySingle:PlayerModuleKind.Wall,BuildSocketKind.WallBase,90);
                        if (z==depth/2) Attach(partition,PlayerModuleKind.DoorSingle,BuildSocketKind.SingleDoor,0);
                    }
                }

            if (hasUpper)
            {
                int stairX=stair.x,stairZ=stair.y;
                Attach(floor[stairX,stairZ],PlayerModuleKind.StairsStraight,BuildSocketKind.StairCenter,0);
                var upper=new PlayerModuleRecord[width,depth];
                upper[root,0]=Attach(roofSupport,PlayerModuleKind.CeilingSquare,BuildSocketKind.RoofEdge,0,180);
                Fill(upper,PlayerModuleKind.CeilingSquare,BuildSocketKind.FloorEdge,true);
                for(int z=0;z<depth;z++)
                    for(int x=0;x<width;x++)
                    {
                        var tile=upper[x,z];
                        if(tile==null)continue;
                        if(!plot.ContainsCell(x-1,z))Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,-90);
                        if(!plot.ContainsCell(x+1,z))Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,90);
                        if(!plot.ContainsCell(x,z+1))Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,0);
                        if(!plot.ContainsCell(x,z-1))
                        {
                            var south=Attach(tile,PlayerModuleKind.Wall,BuildSocketKind.WallBase,180);
                            if(x==root&&z==0)roofSupport=south;
                        }
                    }
                if(upper[stairX-1,stairZ]!=null)Attach(upper[stairX-1,stairZ],PlayerModuleKind.Wall,BuildSocketKind.WallBase,90);
                if(upper[stairX+1,stairZ]!=null)Attach(upper[stairX+1,stairZ],PlayerModuleKind.Wall,BuildSocketKind.WallBase,-90);
                if(upper[stairX,stairZ-1]!=null)Attach(upper[stairX,stairZ-1],PlayerModuleKind.Wall,BuildSocketKind.WallBase,0);
            }

            roof[root,0]=Attach(roofSupport,PlayerModuleKind.CeilingSquare,BuildSocketKind.RoofEdge,0,180);
            Fill(roof,PlayerModuleKind.CeilingSquare,BuildSocketKind.FloorEdge,false);
            return records.ToArray();
        }

        static int Socket(BuildSocket[] sockets, BuildSocketKind kind, float yaw)
        {
            for (int i=0; i<sockets.Length; i++)
                if (sockets[i].kind==kind && Math.Abs(Mathf.DeltaAngle(sockets[i].yaw,yaw))<.01f) return i;
            throw new InvalidOperationException("Construction profile is missing "+kind+" at "+yaw+" degrees");
        }
    }
}
