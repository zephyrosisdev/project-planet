using MassiveArmy.Industrial;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MassiveArmy.Planetary
{
    /// <summary>Warp needs a distortion ring whose bubble holds the whole ship, and a full charge. Held
    /// warp, autopilot hops, the server and offline play all ask here.</summary>
    public sealed partial class PlanetSpacecraft
    {
        float warpCharge;
        /// <summary>The ring's field, or null for ships from before the grid, which warp as they always did.</summary>
        internal ShipField WarpField=>assembly!=null&&assembly.Grid?assembly.Deck.field:null;
        internal string WarpFault=>WarpField?.fault??(NearHole(BlackHole.WarpLimit,out var hole,out var fall)&&(fall.Magnitude<hole.radius*BlackHole.SafeWarp*1.05||!OnSafePath(hole,fall))?"No field forms within 10 radii of "+hole.name:NearMouth(Wormhole.WarpLimit,out var mouth,out _)?"No field forms beside "+mouth.name:NearWhite(WhiteHole.WarpLimit,out var white)?"No field forms beside "+white.name:null);
        internal float WarpCharge=>WarpField==null?1:warpCharge;
        internal bool WarpReady=>WarpFault==null&&WarpCharge>=1;
        internal bool Warping=>CruiseActive||navigation.phase==NavigationPhase.Warp;

        /// <summary>The ring fills from spare reactor power and empties into the bubble.</summary>
        void ChargeWarp(float dt)
        {
            var field=WarpField;if(field==null)return;
            if(Warping){warpCharge=0;return;}
            // The fold core takes all the spare power while it fills.
            if(fold.Charging&&fold.charge<1&&field.fault==null)return;
            warpCharge=field.fault!=null||!CockpitPowered?Mathf.MoveTowards(warpCharge,0,dt*.1f):Mathf.Min(1,warpCharge+(float)(dt/field.chargeSeconds));
        }

        float fieldGlow=-1,bubbleStrength,bubbleFront=1;Transform bubble;Material bubbleMaterial;Mesh bubbleMesh;
        /// <summary>Coil glow follows the charge; the bubble wall shows while the drive is engaged.</summary>
        internal void PresentWarpField(float seconds)
        {
            var field=WarpField;if(hullMaterial==null)return;
            float glow=field==null||field.fault!=null?0:Warping?1:warpCharge*.4f;
            glow=fieldGlow<0?glow:Mathf.MoveTowards(fieldGlow,glow,seconds*2.5f);
            if(!Mathf.Approximately(glow,fieldGlow)){fieldGlow=glow;hullMaterial.SetFloat("_FieldGlow",glow);}
            bool engaged=field!=null&&Warping;
            if(engaged&&bubbleStrength<=0)bubbleFront=0;
            bubbleStrength=Mathf.MoveTowards(bubbleStrength,engaged?1:0,seconds*(engaged?3:1.6f));
            bubbleFront=Mathf.MoveTowards(bubbleFront,1,seconds*1.4f);
            bool shown=bubbleStrength>0&&field!=null;
            if(shown&&bubble==null)
            {
                var shader=Resources.Load<Shader>("MassiveArmy/ShipArt/WarpBubble");if(shader==null)return;
                bubbleMaterial=new Material(shader){name="Warp bubble"};
                bubbleMesh=UnitSphere(96,48);
                var wall=new GameObject("Warp bubble");wall.AddComponent<MeshFilter>().sharedMesh=bubbleMesh;wall.AddComponent<MeshRenderer>();
                bubble=wall.transform;bubble.SetParent(hull.transform,false);
                var renderer=wall.GetComponent<Renderer>();renderer.sharedMaterial=bubbleMaterial;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            if(bubble==null)return;
            if(bubble.gameObject.activeSelf!=shown)bubble.gameObject.SetActive(shown);
            if(!shown)return;
            bubble.localPosition=new Vector3((float)field.x,(float)field.y,(float)field.z);bubble.localScale=Vector3.one*(float)field.radius;
            bubbleMaterial.SetFloat("_Strength",bubbleStrength);bubbleMaterial.SetFloat("_Front",bubbleFront);
        }

        static Mesh UnitSphere(int around,int down)
        {
            var points=new Vector3[(around+1)*(down+1)];var indices=new int[around*down*6];int n=0;
            for(int j=0;j<=down;j++)for(int i=0;i<=around;i++)
            {
                float a=i*Mathf.PI*2/around,b=j*Mathf.PI/down;points[j*(around+1)+i]=new Vector3(Mathf.Sin(b)*Mathf.Cos(a),Mathf.Cos(b),Mathf.Sin(b)*Mathf.Sin(a));
                if(i==around||j==down)continue;int v=j*(around+1)+i,w=v+around+1;
                indices[n++]=v;indices[n++]=v+1;indices[n++]=w;indices[n++]=w;indices[n++]=v+1;indices[n++]=w+1;
            }
            var mesh=new Mesh{name="Warp bubble"};mesh.SetVertices(points);mesh.SetTriangles(indices,0);mesh.RecalculateBounds();return mesh;
        }

        /// <summary>What to tell a pilot who holds the warp key and gets nothing.</summary>
        string WarpRefusal
        {
            get
            {
                if(!active||CruiseActive||Landed||AutoFlightActive||navigation.Active||Keyboard.current?.kKey.isPressed!=true)return null;
                if(WarpReady)return pose.position.Magnitude>CruiseBoundary+2&&WarpCourseBlocked?"K · NO WARP · PLANET AHEAD, TURN AWAY":null;
                return WarpFault!=null?"K · NO WARP · "+WarpFault.ToUpperInvariant():$"K · RING CHARGING {Mathf.FloorToInt(WarpCharge*100)}%";
            }
        }
    }
}
