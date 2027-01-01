using System.Collections.Generic;
using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary {
    /// <summary>The fold core's rings turn inside each other like a gyroscope: still without power, slowly when idle,
    /// faster as the core charges and fastest while a mouth is open. Only for show.</summary>
    public sealed partial class PlanetSpacecraft {
        sealed class FoldCage {public readonly List<Transform> links=new List<Transform>();public readonly List<float> angles=new List<float>();}
        readonly List<FoldCage> foldCages=new List<FoldCage>();float foldSpin;

        void BuildFoldCages(Transform root,ShipGrid grid,List<Renderer>[] levels){
            foldCages.Clear();var meshes=new Dictionary<(int link,int rings,int lod),Mesh>();
            // The hull's heat stains and numbers are placed in ship space, which is not where these pieces live.
            var plain=new MaterialPropertyBlock();plain.SetFloat("_HeatCount",0);plain.SetFloat("_MarkCount",0);
            foreach(var part in grid.blueprint.parts){
                if(part.part!="fold-core"||grid.Part(part.id)!=part)continue;
                Vector3 V(GridCell c)=>new Vector3(c.x,c.y,c.z);
                var at=ShipForgeDrives.FoldCentre;if(part.mirror)at.x=-at.x;Vector3 up=V(GridTurn.Up(part.turn)),forward=V(GridTurn.Forward(part.turn));
                var mount=new GameObject("Fold core cage").transform;mount.SetParent(root,false);
                mount.localPosition=new Vector3(0,(float)ShipDeck.OriginY,0)+V(part.cell)*ShipBlueprint.CellSize+V(GridTurn.Right(part.turn))*at.x+up*at.y+forward*at.z;
                mount.localRotation=Quaternion.LookRotation(forward,up);
                int rings=ShipParts.Chambers(part);var cage=new FoldCage();var carrier=mount;
                for(int link=0;link<=rings;link++){
                    var turning=new GameObject(link==rings?"Core":"Ring "+(link+1)).transform;turning.SetParent(carrier,false);turning.localRotation=ShipForgeDrives.FoldJoint(link,ShipForgeDrives.FoldRestAngle(link));
                    for(int lod=0;lod<levels.Length;lod++){
                        if(!meshes.TryGetValue((link,rings,lod),out var mesh)){
                            var forged=new ForgeMesh(lod);ShipForgeDrives.FoldLink(forged,link,rings,Vector3.zero,Quaternion.identity);
                            meshes.Add((link,rings,lod),mesh=ShipGridMesh.Single(forged,"Fold cage"));gridMeshes.Add(mesh);
                        }
                        var view=new GameObject("LOD"+lod);view.transform.SetParent(turning,false);view.AddComponent<MeshFilter>().sharedMesh=mesh;
                        var renderer=view.AddComponent<MeshRenderer>();renderer.sharedMaterial=hullMaterial;renderer.SetPropertyBlock(plain);renderer.shadowCastingMode=ShadowCastingMode.On;levels[lod].Add(renderer);
                    }
                    cage.links.Add(turning);cage.angles.Add(ShipForgeDrives.FoldRestAngle(link));carrier=turning;
                }
                foldCages.Add(cage);
            }
        }
        /// <summary>Degrees a second the cage is heading for.</summary>
        float FoldSpinTarget {get{
            var core=FoldCore;if(core==null||core.powered==0||FoldOutage)return 0;
            return fold.open||held.open?210:16+120*Mathf.Clamp01(fold.charge);
        }}
        void PresentFoldCages(float dt){
            if(foldCages.Count==0||dt<=0)return;
            foldSpin=Mathf.MoveTowards(foldSpin,FoldSpinTarget,45*dt);if(foldSpin<=0)return;
            foreach(var cage in foldCages)for(int i=0;i<cage.links.Count;i++){
                if(cage.links[i]==null)continue;
                // Neighbours turn against each other, and no two at the same rate, so the pattern does not repeat.
                cage.angles[i]=Mathf.Repeat(cage.angles[i]+(i%2==0?1:-1)*(.62f+.21f*i)*foldSpin*dt,360);
                cage.links[i].localRotation=ShipForgeDrives.FoldJoint(i,cage.angles[i]);
            }
        }
    }
}
