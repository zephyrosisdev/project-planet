using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        const int ArcSamples=160,ArcSubdivisions=4;
        readonly Vector4[] arcPoints=new Vector4[ArcSamples];GraphicsBuffer arcBuffer,arcPreviousBuffer;Material arcMaterial;
        Double3 arcAnchor;float nextArcRefresh;int arcCount,arcVertices;
        const float ArcBlendDuration=.16f;
        float arcBlendStart=float.NegativeInfinity;
        int arcPredictionRevision=-1;
        bool arcImpact;
        UniversePosition arcUniverseAnchor;
        int arcFrameNode=-1;Double3 arcFrameOffset;
        const int TrailCapacity=48;
        readonly Double3[] markerTrail=new Double3[TrailCapacity];readonly Vector4[] markerTrailData=new Vector4[TrailCapacity];GraphicsBuffer markerTrailBuffer;
        double markerTravel;float markerSpacing=100,markerFirst=100;int markerTrailCount,markerFrame=-2;Double3 previousMarkerPosition;
        // Forecast positions in the frame body's coordinates, kept in double. The GPU only ever
        // receives offsets from the live ship, so nothing near the cockpit is rounded at planet scale.
        readonly Double3[] arcExact=new Double3[ArcSamples],arcPreviousExact=new Double3[ArcSamples];readonly Vector4[] arcPreviousPoints=new Vector4[ArcSamples];
        double shipAlongArc;
        void UploadArc(){
            float distance=0;
            for(int i=0;i<arcCount;i++){if(i>0)distance+=(float)(arcExact[i]-arcExact[i-1]).Magnitude;arcPoints[i].w=distance;}
        }
        // Every frame: advance the gates with the ship and re-express the whole path around it.
        void PresentArc(){
            var model=world.SystemRuntime?.Galaxy;var current=model!=null&&arcFrameNode>=0?world.definition.position.Add(pose.position).RelativeTo(model.Origin.Add(model.Current[arcFrameNode].position)):pose.position;
            float spacing=(float)Math.Pow(10,Math.Ceiling(Math.Log10(Math.Max(100,Speed))));double moved=(current-previousMarkerPosition).Magnitude;
            if(markerFrame!=arcFrameNode||spacing!=markerSpacing||moved>Math.Max(10000,Speed)){markerTrailCount=0;markerTravel=0;moved=0;}
            markerSpacing=spacing;markerFrame=arcFrameNode;
            if(moved>0){double first=markerSpacing-markerTravel%markerSpacing;int steps=(int)Math.Min(TrailCapacity,Math.Floor((moved-first)/markerSpacing)+1);
                for(int k=0;k<steps;k++){if(markerTrailCount<TrailCapacity)markerTrailCount++;for(int j=markerTrailCount-1;j>0;j--)markerTrail[j]=markerTrail[j-1];markerTrail[0]=previousMarkerPosition+(current-previousMarkerPosition)*((first+k*markerSpacing)/moved);}
                markerTravel+=moved;}
            previousMarkerPosition=current;markerFirst=markerSpacing-(float)(markerTravel%markerSpacing);
            for(int i=0;i<markerTrailCount;i++){var p=(markerTrail[i]-current).Float;markerTrailData[i]=new Vector4(p.x,p.y,p.z,1);}
            if(markerTrailCount>0)markerTrailBuffer.SetData(markerTrailData,0,0,markerTrailCount);
            // How far along the forecast the ship now is, so gates ahead stay fixed in space.
            shipAlongArc=0;double closest=double.MaxValue;
            for(int i=0;i+1<arcCount;i++){
                var segment=arcExact[i+1]-arcExact[i];var offset=current-arcExact[i];double length=segment.Magnitude;if(length<1e-6)continue;
                double t=Math.Max(0,Math.Min(1,(offset.x*segment.x+offset.y*segment.y+offset.z*segment.z)/(length*length))),away=(offset-segment*t).Magnitude;
                if(away<closest){closest=away;shipAlongArc=arcPoints[i].w+t*length;}else if(away>closest*4)break;
            }
            for(int i=0;i<arcCount;i++){
                var p=(arcExact[i]-current).Float;arcPoints[i]=new Vector4(p.x,p.y,p.z,arcPoints[i].w);
                var q=(arcPreviousExact[i]-current).Float;arcPreviousPoints[i]=new Vector4(q.x,q.y,q.z,arcPoints[i].w);
            }
            arcBuffer.SetData(arcPoints,0,0,arcCount);arcPreviousBuffer.SetData(arcPreviousPoints,0,0,arcCount);
        }
        public bool ShowTrajectory=true;
        internal int TrajectoryPointsForValidation=>arcCount;
        internal UniversePosition TrajectoryAnchorForValidation=>arcUniverseAnchor;
        internal int TrajectoryFrameForValidation=>arcFrameNode;
        void InitializeTrajectory(){markerTrailBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,TrailCapacity,16);InitializeLocalOrbit();arcMaterial=new Material(Resources.Load<Shader>("MassiveArmy/PlanetTrajectory"));arcBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,ArcSamples,16);arcPreviousBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,ArcSamples,16);}
        void UpdateTrajectory(GalaxyPrediction prediction,float now){
            int previousCount=arcCount,previousFrame=arcFrameNode;
            if(arcCount>0)Array.Copy(arcExact,arcPreviousExact,arcCount);
            bool previousImpact=arcImpact;
            arcCount=0;
            if(prediction!=null){
                arcPredictionRevision=prediction.Revision;
                arcFrameNode=prediction.FrameNode;
                arcFrameOffset=prediction.FramePositions[0];
                arcImpact=prediction.Impact;
                for(int i=0;i<prediction.Count;i++)arcExact[arcCount++]=prediction.FramePositions[i];
            }else{
                nextArcRefresh=now+.2f;
                arcAnchor=arcFrameOffset=pose.position;
                arcFrameNode=-1;
                arcImpact=false;
                var path=PlanetOrbit.Calculate(pose.position,pose.linearVelocity,world.definition.gravitationalParameter);
                if(!path.Valid)return;
                double start=path.CurrentAnomaly+Math.Min(.02,Math.Max(80,Speed*.5)/path.Radius),end=path.Bound?path.CurrentAnomaly+Math.PI*2-.02:Math.Acos(-1/Math.Max(1,path.Eccentricity))-.0001;
                if(end<=start)return;
                for(int i=0;i<ArcSamples;i++){
                    double angle=start+(end-start)*i/(ArcSamples-1);var p=path.PositionAt(angle);double radius=p.Magnitude;
                    if(!double.IsFinite(radius)||radius<1)break;
                    if(i>0&&radius<=world.definition.radius+Math.Max(surface.SampleHeight(p.Float.normalized),world.definition.oceanHeight)+(GearDeployed?8:5)){arcImpact=true;break;}
                    arcExact[arcCount++]=p;
                }
            }
            if(arcCount<2)return;
            // Blend compatible forecasts in the same body frame. Publish a new
            // impact path immediately so smoothing cannot hide the warning.
            if(arcCount==previousCount&&arcFrameNode==previousFrame&&!arcImpact&&!previousImpact){
                arcBlendStart=now;
            }else{arcBlendStart=float.NegativeInfinity;Array.Copy(arcExact,arcPreviousExact,arcCount);}
            UploadArc();
        }
        public void RenderTrajectory(){
            arcVertices=0;
            if(!active||!ShowTrajectory||Landed||AutoFlightActive||CruiseActive||navigation.phase==NavigationPhase.Warp){arcCount=0;return;}
            float now=Time.unscaledTime;
            var prediction=Prediction();
            if(prediction!=null){
                if(prediction.Count<2){arcCount=0;return;}
                if(arcCount==0||arcPredictionRevision!=prediction.Revision)UpdateTrajectory(prediction,now);
            }else if(now>=nextArcRefresh||arcCount==0)UpdateTrajectory(null,now);
            if(arcCount<2)return;
            var movingGalaxy=world.SystemRuntime?.Galaxy;
            arcUniverseAnchor=movingGalaxy!=null&&arcFrameNode>=0?movingGalaxy.Origin.Add(movingGalaxy.Current[arcFrameNode].position).Add(arcFrameOffset):world.definition.position.Add(arcAnchor);
            var drift=world.definition.position.Add(pose.position).RelativeTo(arcUniverseAnchor);
            float correctionRange=Mathf.Min(arcPoints[arcCount-1].w,Mathf.Max(arcPoints[Math.Min(2,arcCount-1)].w,(float)drift.Magnitude*4));
            // Only the head follows the live ship. The distant arc stays on the
            // numerical forecast and an impact point stays on the surface.
            arcMaterial.SetVector("_ArcHeadCorrection",prediction!=null?new Vector4((float)drift.x,(float)drift.y,(float)drift.z,correctionRange):Vector4.zero);
            PresentArc();
            arcMaterial.SetBuffer("_ArcPreviousPoints",arcPreviousBuffer);
            arcMaterial.SetVector("_ArcBlend",new Vector4(0,0,0,Mathf.SmoothStep(0,1,(now-arcBlendStart)/ArcBlendDuration)));
            arcMaterial.SetColor("_ArcColour",new Color(.08f,1,.25f));arcMaterial.SetInteger("_ArcSubdivisions",ArcSubdivisions);arcMaterial.SetBuffer("_ArcPoints",arcBuffer);arcMaterial.SetVector("_ArcOrigin",origin.RenderPosition(world.definition.position.Add(pose.position)));arcMaterial.SetMatrix("_ArcVP",GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*camera.worldToCameraMatrix);arcMaterial.SetVector("_ArcScreen",new Vector4(camera.pixelWidth,camera.pixelHeight,camera.nearClipPlane,arcCount));
            arcMaterial.SetVector("_ArcMarkers",new Vector4(markerSpacing,(float)shipAlongArc+markerFirst,Mathf.Clamp(markerSpacing*.12f,6,60),0));arcMaterial.SetVector("_ArcMarkerUp",camera.transform.up);arcMaterial.SetBuffer("_ArcTrail",markerTrailBuffer);arcMaterial.SetInteger("_ArcTrailCount",markerTrailCount);
            arcVertices=(arcCount-1)*ArcSubdivisions*6+(48+markerTrailCount)*2*6;
        }
        internal void DrawFlightInstruments(CommandBuffer cmd){if(!active)return;DrawCelestialGuides(cmd);DrawLocalOrbit(cmd);if(arcVertices>0)cmd.DrawProcedural(Matrix4x4.identity,arcMaterial,0,MeshTopology.Triangles,arcVertices);if(landingVertices>0)cmd.DrawProcedural(Matrix4x4.identity,landingMaterial,0,MeshTopology.Triangles,landingVertices);}
        void DisposeTrajectory(){DisposeCelestialGuides();DisposeLocalOrbit();markerTrailBuffer?.Dispose();arcBuffer?.Dispose();arcPreviousBuffer?.Dispose();ArmyLifetime.Destroy(arcMaterial);}
    }
}
