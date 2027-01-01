using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
namespace MassiveArmy.Planetary {
    public sealed partial class PlanetSpacecraft {
        const int MaximumBodyGuides=32,BodyGuideSamples=193;
        static readonly int[] BodyFutureSeconds={60,300,900};static readonly string[] BodyFutureNames={" +1 min"," +5 min"," +15 min"};
        sealed class BodyGuide {internal int node=-1;internal float refresh;internal Double3 reference;internal GraphicsBuffer buffer;internal readonly MaterialPropertyBlock block=new MaterialPropertyBlock();}
        readonly BodyGuide[] bodyGuides=new BodyGuide[MaximumBodyGuides];readonly int[] wantedGuides=new int[MaximumBodyGuides];readonly double[] guideDistances=new double[MaximumBodyGuides];readonly Vector4[] bodyGuideData=new Vector4[BodyGuideSamples];
        Material bodyGuideMaterial;int bodyGuideBakeCursor,bodyGuideCount,approachTarget=-1;float nextBodySelection,nextApproachRefresh;Label bodyApproachLabel;readonly Label[] bodyFutureLabels=new Label[3];readonly Double3[] bodyFuturePositions=new Double3[3];
        public bool ShowCelestialOrbits=true;
        internal int CelestialGuideCountForValidation=>bodyGuideCount;
        internal long CelestialGuideBytesForValidation {get {long bytes=0;foreach(var guide in bodyGuides)if(guide?.buffer!=null)bytes+=BodyGuideSamples*16;return bytes;}}
        internal int NavigationTargetNode=>approachTarget;
        internal int ApproachTargetForValidation=>approachTarget;
        internal bool BodyDirectionVisibleForValidation {get;private set;}
        bool KnownBody(GalaxyModel model,int node){if(world.IsSurvival)return NavigationKnown(model,node);var b=model.Nodes[node];var observer=world.ObserverPosition.RelativeTo(model.Origin);
            // Encountered worlds remain navigable before survey/terrain handoff completes.
            if(b.planet>=0&&(model.Current[node].position-observer).Magnitude-b.radius<world.SystemRuntime.Settings.PreparationAltitude(world.SystemRuntime.Bodies[b.planet]))return true;
            if(b.system!=model.Nodes[model.NodeFor(world.definition)].system)return false;
            return true; // System ephemerides are visible before a close surface survey.
        }
        static bool LandingBody(CelestialBody body)=>body.kind==CelestialKind.Planet||body.kind==CelestialKind.Moon;
        void CycleApproachTarget(){var model=world.SystemRuntime?.Galaxy;if(model==null)return;for(int n=1;n<=model.Nodes.Length;n++){int node=(Math.Max(0,approachTarget)+n)%model.Nodes.Length;if(LandingBody(model.Nodes[node])&&KnownBody(model,node)){approachTarget=node;nextBodySelection=nextApproachRefresh=0;return;}}}
        void BuildCelestialNavigation(VisualElement root){bodyApproachLabel=PilotLabel(flightPanel,"",12);bodyApproachLabel.name="pilot-body-navigation";for(int i=0;i<bodyFutureLabels.Length;i++){var label=bodyFutureLabels[i]=PilotLabel(root,"",12);label.style.position=UnityEngine.UIElements.Position.Absolute;label.style.color=new Color(.6f,.8f,1);label.name="pilot-body-future-"+i;}}
        void SelectBodyGuides(GalaxyModel model){if(Time.unscaledTime<nextBodySelection)return;nextBodySelection=Time.unscaledTime+1;var observer=world.ObserverPosition.RelativeTo(model.Origin);int count=0;
            if(approachTarget<0||!KnownBody(model,approachTarget)){double closest=double.MaxValue;for(int node=0;node<model.Nodes.Length;node++)if(LandingBody(model.Nodes[node])&&KnownBody(model,node)){double distance=(model.Current[node].position-observer).Magnitude-model.Nodes[node].radius;if(distance<closest){closest=distance;approachTarget=node;}}}
            for(int node=0;node<model.Nodes.Length;node++){var b=model.Nodes[node];if(!KnownBody(model,node)||!CelestialOrbitPath.HasOrbit(b)||b.kind!=CelestialKind.Planet&&b.kind!=CelestialKind.Moon&&b.kind!=CelestialKind.Star)continue;double distance=node==approachTarget?-1:(model.Current[node].position-observer).Magnitude;int at=0;while(at<count&&guideDistances[at]<distance)at++;if(at==MaximumBodyGuides)continue;count=Math.Min(count+1,MaximumBodyGuides);for(int j=count-1;j>at;j--){wantedGuides[j]=wantedGuides[j-1];guideDistances[j]=guideDistances[j-1];}wantedGuides[at]=node;guideDistances[at]=distance;}
            bodyGuideCount=count;
        }
        // Hoops along the safe path into a black hole, seen through the window. Fly down the middle of them.
        static readonly double[] PathHoops={1.6,2.2,3,4,5.5,7.5,10,13};readonly GraphicsBuffer[] hoopPoints=new GraphicsBuffer[8];readonly MaterialPropertyBlock hoopBlock=new MaterialPropertyBlock();int hoopHole=-1,hoopPole;
        void DrawSafePath(CommandBuffer cmd,float shown){
            if(!NearHole(60,out var hole,out var radial)||hole.passage<0||PassageFault!=null)return;
            int pole=Vector3.Dot(radial.Float,hole.SpinAxis)<0?-1:1;
            if(hoopHole!=hole.id||hoopPole!=pole){
                hoopHole=hole.id;hoopPole=pole;var side=Vector3.Cross(hole.SpinAxis,Mathf.Abs(hole.SpinAxis.y)>.9f?Vector3.right:Vector3.up).normalized;
                for(int i=0;i<PathHoops.Length;i++){
                    float away=(float)(PathHoops[i]*hole.radius),wide=away*Mathf.Tan((float)BlackHole.SafeAngle*Mathf.Deg2Rad);
                    for(int k=0;k<BodyGuideSamples;k++){var p=hole.SpinAxis*(away*pole)+Quaternion.AngleAxis(k*360f/(BodyGuideSamples-1),hole.SpinAxis)*side*wide;bodyGuideData[k]=new Vector4(p.x,p.y,p.z,1);}
                    hoopPoints[i]??=new GraphicsBuffer(GraphicsBuffer.Target.Structured,BodyGuideSamples,16);hoopPoints[i].SetData(bodyGuideData);
                }
            }
            if(bodyGuideMaterial==null)bodyGuideMaterial=new Material(Resources.Load<Shader>("MassiveArmy/PlanetCelestialOrbit"));
            var model=world.SystemRuntime.Galaxy;var vp=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*camera.worldToCameraMatrix*Matrix4x4.Translate(camera.transform.position);
            bool on=OnSafePath(hole,radial);
            for(int i=0;i<PathHoops.Length;i++){
                // Only those still ahead.
                if(PathHoops[i]*hole.radius>radial.Magnitude)continue;
                hoopBlock.SetBuffer("_GuidePoints",hoopPoints[i]);hoopBlock.SetVector("_GuideOrigin",(model.Current[hole.id].position-world.ObserverPosition.RelativeTo(model.Origin)).Float);hoopBlock.SetMatrix("_GuideVP",vp);
                hoopBlock.SetVector("_GuideScreen",new Vector4(camera.pixelWidth,camera.pixelHeight,Math.Min(1,camera.nearClipPlane),BodyGuideSamples));hoopBlock.SetColor("_GuideColour",on?new Color(.3f,1,.55f,.75f*shown):new Color(1,.65f,.2f,.6f*shown));
                cmd.DrawProcedural(Matrix4x4.identity,bodyGuideMaterial,0,MeshTopology.Triangles,(BodyGuideSamples-1)*4*6,1,hoopBlock);
            }
        }
        void DrawCelestialGuides(CommandBuffer cmd){float shown=ThroatLight;if(shown<=0)return;DrawSafePath(cmd,shown);if(!ShowCelestialOrbits)return;var model=world.SystemRuntime?.Galaxy;if(model==null)return;SelectBodyGuides(model);if(bodyGuideMaterial==null)bodyGuideMaterial=new Material(Resources.Load<Shader>("MassiveArmy/PlanetCelestialOrbit"));var observer=world.ObserverPosition.RelativeTo(model.Origin);int bakeAt=-1;for(int n=0;n<bodyGuideCount;n++){int i=(bodyGuideBakeCursor+n)%bodyGuideCount;var candidate=bodyGuides[i];if(candidate==null||candidate.node!=wantedGuides[i]||Time.unscaledTime>=candidate.refresh){bakeAt=i;bodyGuideBakeCursor=(i+1)%bodyGuideCount;break;}}
            var vp=GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*camera.worldToCameraMatrix*Matrix4x4.Translate(camera.transform.position);
            for(int i=0;i<bodyGuideCount;i++){var guide=bodyGuides[i]??(bodyGuides[i]=new BodyGuide());int node=wantedGuides[i];var body=model.Nodes[node];if(i==bakeAt){guide.node=node;guide.refresh=Time.unscaledTime+1;guide.reference=CelestialOrbitPath.Relative(body,model.Time);double period=CelestialOrbitPath.Period(body);for(int k=0;k<BodyGuideSamples;k++){double x=2.0*k/(BodyGuideSamples-1)-1;var p=(CelestialOrbitPath.Relative(body,model.Time+period*.5*x*x*x)-guide.reference).Float;bodyGuideData[k]=new Vector4(p.x,p.y,p.z,1);}if(guide.buffer==null)guide.buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,BodyGuideSamples,16);guide.buffer.SetData(bodyGuideData);}
                if(guide.buffer==null||guide.node!=node)continue;var block=guide.block;block.SetBuffer("_GuidePoints",guide.buffer);block.SetVector("_GuideOrigin",(model.Current[body.parent].position+guide.reference-observer).Float);block.SetMatrix("_GuideVP",vp);block.SetVector("_GuideScreen",new Vector4(camera.pixelWidth,camera.pixelHeight,Math.Min(1,camera.nearClipPlane),BodyGuideSamples));var colour=body.kind==CelestialKind.Star?new Color(1,.7f,.25f,.22f):body.kind==CelestialKind.Moon?new Color(.75f,.55f,1,.35f):new Color(.25f,.65f,1,node==approachTarget?.6f:.25f);colour.a*=shown;block.SetColor("_GuideColour",colour);cmd.DrawProcedural(Matrix4x4.identity,bodyGuideMaterial,0,MeshTopology.Triangles,(BodyGuideSamples-1)*4*6,1,block);
            }
        }
        void UpdateCelestialNavigation(){BodyDirectionVisibleForValidation=false;if(bodyApproachLabel==null||!(pilotUi.Root.resolvedStyle.width>0)||!(pilotUi.Root.resolvedStyle.height>0))return;var model=world.SystemRuntime?.Galaxy;if(model==null){bodyApproachLabel.text="No celestial ephemeris available";return;}SelectBodyGuides(model);if(approachTarget<0){bodyApproachLabel.text="No surveyed landing destinations";return;}var body=model.Nodes[approachTarget];var observer=world.ObserverPosition.RelativeTo(model.Origin);var offset=model.Current[approachTarget].position-observer;var shipVelocity=pose.linearVelocity+world.definition.velocity;var relative=model.Current[approachTarget].velocity-shipVelocity;double closing=-CruiseDot(offset,relative)/Math.Max(1,offset.Magnitude);
            if(orbitTelemetryPose.HasValue){
                var source=model.Current[model.NodeFor(world.definition)];
                var target=model.Current[approachTarget];
                var flight=FlightReadoutPose;
                offset=(target.position-source.position)-flight.position;
                relative=(target.velocity-source.velocity)-flight.linearVelocity;
                closing=-PlanetFlightInstrumentMath.VerticalSpeed(offset,relative);
            }
            if(Time.unscaledTime>=nextApproachRefresh){nextApproachRefresh=Time.unscaledTime+.2f;bodyApproachLabel.text=(world.SystemRuntime.ArrivalPreparing?"ARRIVAL ASSIST · MATCHING PLANET FRAME · PREPARING SURFACE\n":"")+$"O · BODY ORBITS {(ShowCelestialOrbits?"ON":"OFF")} · P · NEXT TARGET\n{body.name} → {(body.parent>=0?model.Nodes[body.parent].name:"No parent")}\nSURFACE RANGE {Distance(Math.Max(0,offset.Magnitude-body.radius))}\nCLOSING {FormatFlightSpeed(closing)} · RELATIVE {FormatFlightSpeed(relative.Magnitude)}\nMarkers: body's future position · not a landing solution";for(int i=0;i<3;i++)bodyFuturePositions[i]=CelestialOrbitPath.Absolute(model.Nodes,approachTarget,model.Time+BodyFutureSeconds[i]);}
            bool Project(Double3 point,out Vector2 screen,bool requireInside=true){var d=point-observer;var p=camera.WorldToViewportPoint(camera.transform.position+d.Float.normalized*1000);float width=pilotUi.Root.resolvedStyle.width,height=pilotUi.Root.resolvedStyle.height;screen=new Vector2(p.x*width,(1-p.y)*height);return p.z>0&&(!requireInside||p.x>.02f&&p.x<.95f&&p.y>.08f&&p.y<.92f);}
            float shown=ThroatLight;for(int i=0;i<3;i++){var label=bodyFutureLabels[i];label.style.opacity=shown;label.style.display=ShowCelestialOrbits?DisplayStyle.Flex:DisplayStyle.None;if(!ShowCelestialOrbits)continue;var direction=camera.transform.InverseTransformDirection((bodyFuturePositions[i]-observer).Float.normalized);float width=pilotUi.Root.resolvedStyle.width,height=pilotUi.Root.resolvedStyle.height;var centre=new Vector2(width*.5f,height*.5f);float focal=centre.y/Mathf.Tan(camera.fieldOfView*Mathf.Deg2Rad*.5f);var delta=new Vector2(direction.x,-direction.y)*(focal/Mathf.Max(.05f,Mathf.Abs(direction.z)));bool aft=direction.z<=0;if(aft&&delta.sqrMagnitude<1)delta=Vector2.down*height;float maxX=Mathf.Max(60,centre.x-440),maxY=Mathf.Max(60,centre.y-80);float outside=Mathf.Max(1,Mathf.Max(Mathf.Abs(delta.x)/maxX,Mathf.Abs(delta.y)/maxY));bool edge=aft||outside>1;if(aft)delta=delta.normalized*Mathf.Max(width,height);outside=Mathf.Max(1,Mathf.Max(Mathf.Abs(delta.x)/maxX,Mathf.Abs(delta.y)/maxY));var point=centre+delta/outside;
                label.text=body.name+BodyFutureNames[i]+(aft?" · AFT":edge?" · OFF-SCREEN":"");label.style.left=Mathf.Clamp(point.x+7,12,Mathf.Max(12,width-620));label.style.top=Mathf.Clamp(point.y-8+i*17,30,Mathf.Max(30,height-25));var colour=new Color(.4f,.7f,1,.75f*shown);progradeDrawing.Lines.Add((point+Vector2.left*4,point+Vector2.right*4,colour));progradeDrawing.Lines.Add((point+Vector2.up*4,point+Vector2.down*4,colour));}

            if(ShowCelestialOrbits&&Project(model.Current[approachTarget].position,out var here)){double lead=Math.Min(60,Math.Min(CelestialOrbitPath.Period(body)/100,offset.Magnitude/Math.Max(1,model.Current[approachTarget].velocity.Magnitude)*.05));if(lead>0&&Project(CelestialOrbitPath.Absolute(model.Nodes,approachTarget,model.Time+lead),out var ahead,false)){var direction=(ahead-here).normalized;if(direction.sqrMagnitude>.5f){BodyDirectionVisibleForValidation=true;var tip=here+direction*32;var across=new Vector2(-direction.y,direction.x);var colour=new Color(.3f,.75f,1,shown);progradeDrawing.Lines.Add((here,tip,colour));progradeDrawing.Lines.Add((tip,tip-direction*8+across*5,colour));progradeDrawing.Lines.Add((tip,tip-direction*8-across*5,colour));}}}
        }
        void DisposeCelestialGuides(){foreach(var guide in bodyGuides)guide?.buffer?.Dispose();foreach(var hoop in hoopPoints)hoop?.Dispose();ArmyLifetime.Destroy(bodyGuideMaterial);}
    }
}
