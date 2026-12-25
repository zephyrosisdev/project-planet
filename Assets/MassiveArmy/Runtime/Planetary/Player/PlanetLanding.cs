using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace MassiveArmy.Planetary
{
    public sealed partial class PlanetSpacecraft
    {
        public const float LandingMaxAltitude=600,LandingMaxSpeed=180,TakeoffRise=80;
        const double MinimumFootClearance=-.35, NearSurfaceLift=16;
        public bool LandingAvailable {get;private set;}
        public string LandingStatus {get;private set;}="LANDED · SPACE TO TAKE OFF";
        public Double3 LandingPosition {get;private set;}
        public Quaternion LandingRotation {get;private set;}=Quaternion.identity;
        public bool ShowLandingPreview=true;
        public bool AutoFlightActive {get;private set;}
        float LandingAltitudeLimit=>FlightAssistEnabled&&!CruiseActive?TerrainAssistAltitude:LandingMaxAltitude;
        public float AutoFlightProgress=>AutoFlightActive?Mathf.Clamp01(autoElapsed/autoDuration):0;
        Double3 autoStart,autoEnd;Quaternion autoRotation,autoEndRotation;float autoElapsed,autoDuration;bool autoTakeoff;
        Double3 AutoPoint(double t){double eased=t*t*(3-2*t);return autoTakeoff?autoStart+(autoEnd-autoStart)*eased:LandingCurve(autoStart,autoEnd,eased);}
        void BeginAutoFlight(Double3 end,Quaternion rotation,bool takeoff){
            autoStart=pose.position;autoEnd=end;autoRotation=pose.rotation;autoEndRotation=rotation;autoTakeoff=takeoff;autoElapsed=0;
            float distance=(float)(end-autoStart).Magnitude;
            autoDuration=takeoff?3.5f:Math.Max(Mathf.Clamp(distance/45f,3.5f,12),distance/60f);
            SetFlightAssistance(true);AutoFlightActive=true;Landed=false;RotationLocked=false;GearDeployed=true;
            pose.linearVelocity=new Double3();pose.angularVelocity=Vector3.zero;angularVelocity=Vector3.zero;shipFrame.Pose=pose;
            LandingAvailable=false;LandingStatus=takeoff?"TAKING OFF":"LANDING";nextOrbitRefresh=0;nextArcRefresh=0;
        }
        void IntegrateAutoFlight(float dt){
            float elapsed=Mathf.Min(autoDuration,autoElapsed+dt),t=elapsed/autoDuration;
            var next=AutoPoint(t);float r=Mathf.Clamp01(t/.7f);r=r*r*(3-2*r);var rotation=Quaternion.Slerp(autoRotation,autoEndRotation,r);
            // Check both orientations while the hull turns, and the terrain footprint at the next pose.
            if(!simulationOnly)Physics.SyncTransforms();
            bool safe=HullSweep(pose.position,next,pose.rotation)&&HullSweep(pose.position,next,rotation);
            safe=safe&&LandingFeetClear(pose.position,pose.rotation,next,rotation,
                autoTakeoff||elapsed<autoDuration&&next.Magnitude>pose.position.Magnitude);
            if(!safe){AutoFlightActive=false;if(autoTakeoff&&autoElapsed==0)Landed=true;pose.linearVelocity=new Double3();pose.angularVelocity=Vector3.zero;shipFrame.Pose=pose;SetFlightAssistance(true);LandingStatus="AUTO ASSIST STOPPED · PATH BLOCKED";if(autoTakeoff||navigation.SurfaceLanding)CancelNavigation(LandingStatus,true);nextLandingRefresh=Time.unscaledTime+2;return;}
            pose.linearVelocity=(next-pose.position)*(1.0/dt);var turn=rotation*Quaternion.Inverse(pose.rotation);turn.ToAngleAxis(out float angle,out Vector3 axis);if(angle>180)angle-=360;pose.angularVelocity=angle==0?Vector3.zero:axis*(angle*Mathf.Deg2Rad/dt);
            pose.position=next;pose.rotation=rotation;autoElapsed=elapsed;
            if(elapsed>=autoDuration){
                bool siteArrival = navigation.phase == NavigationPhase.SurfaceFinal && !autoTakeoff;
                bool hover = siteArrival && navigation.surfaceWater;
                AutoFlightActive=false;Landed=!autoTakeoff&&!hover;pose.position=autoEnd;pose.rotation=autoEndRotation;pose.linearVelocity=default;pose.angularVelocity=angularVelocity=Vector3.zero;
                if (hover || autoTakeoff && navigation.Active) GearDeployed = false;
                SetFlightAssistance(true);
                LandingStatus=hover?"HOVERING OVER OCEAN · PILOT ASSIST":Landed?"LANDED · SPACE TO TAKE OFF":"TAKEOFF COMPLETE";
                if(siteArrival){
                    SetNavigationPhase(NavigationPhase.Arrived);
                    navigation.message=hover?"Ocean target reached · pilot assist holding altitude":"Selected landing site reached";
                }
                nextLandingRefresh=0;
            }
            else LandingStatus=(autoTakeoff?"TAKING OFF":"LANDING")+$" · {t*100:0}%";
            shipFrame.Pose=pose;
        }
        double FootClearance(Double3 foot){var direction=PlanetPrecisionPolicy.Direction(foot);return foot.Magnitude-SimulationDefinition.radius-Math.Max(surface.SampleHeight(direction),SimulationDefinition.oceanHeight);}
        int landingRevision;float nextLandingRefresh;readonly Collider[] landingOverlaps=new Collider[128];readonly RaycastHit[] landingHits=new RaycastHit[128];
        readonly Vector4[] landingLines=new Vector4[160];GraphicsBuffer landingBuffer;Material landingMaterial;int landingLineCount;
        static readonly Vector3 HullCentre=new Vector3(0,-2,-7),HullHalf=new Vector3(27,5.5f,48);
        void InitializeLanding(){landingBuffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,landingLines.Length,16);landingMaterial=new Material(Resources.Load<Shader>("MassiveArmy/PlanetLanding"));}
        bool FlightOwns(Collider collider)=>Owns(collider)||world.GroundVehicles?.IsCargoCollider(collider,this)==true;
        bool OverlapsHull(Double3 at,Quaternion rotation){if(simulationHullSweep!=null)return !simulationHullSweep(at,at,rotation);int count=Physics.OverlapBoxNonAlloc(world.RenderBodyPosition(at+Double3.Rotate(rotation,new Double3(HullCentre))),HullHalf,landingOverlaps,rotation,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);if(count==landingOverlaps.Length)return true;for(int i=0;i<count;i++)if(!FlightOwns(landingOverlaps[i]))return true;return false;}
        bool HullSweep(Double3 from,Double3 to,Quaternion rotation){if(simulationHullSweep!=null)return simulationHullSweep(from,to,rotation);var delta=to-from;float distance=(float)delta.Magnitude;if(distance<.001f)return !OverlapsHull(to,rotation);var centre=world.RenderBodyPosition(from+Double3.Rotate(rotation,new Double3(HullCentre)));int count=Physics.BoxCastNonAlloc(centre,HullHalf,delta.Float/distance,landingHits,rotation,distance,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);if(count==landingHits.Length)return false;for(int i=0;i<count;i++)if(!FlightOwns(landingHits[i].collider))return false;return !OverlapsHull(to,rotation);}
        bool PrepareNavigationTakeoff(out string reason){
            reason=null;
            if(!Landed)return true;
            if(!RecallPowered){reason="Takeoff needs a powered cockpit and engines";return false;}
            if(TakeOff())return true;
            reason=LandingStatus;
            return false;
        }
        public bool TakeOff(){if(!Landed||AutoFlightActive)return false;if(world?.OfflineDroidsDeployed==true){LandingStatus="RECALL BOTH DROIDS BEFORE TAKEOFF";return false;}if(!simulationOnly)Physics.SyncTransforms();var up=Direction;var target=pose.position+new Double3(up)*TakeoffRise;var levelRotation=Quaternion.FromToRotation(pose.rotation*Vector3.up,up)*pose.rotation;if(!HullSweep(pose.position,target,pose.rotation)||OverlapsHull(target,levelRotation)){LandingStatus="TAKEOFF BLOCKED · OVERHEAD OBSTACLE";return false;}
            BeginAutoFlight(target,levelRotation,true);Rebase();return true;
        }
        public bool TryLandingOrTakeoff(){if(!active||world?.Paused==true||AutoFlightActive)return false;if(Landed)return TakeOff();RefreshLandingPreview();if(!LandingAvailable)return false;
            if(landingRevision!=SimulationDefinition.Edits.Revision){LandingAvailable=false;LandingStatus="LANDING RED · TERRAIN CHANGED";nextLandingRefresh=0;return false;}
            // Use exactly the displayed destination; recheck its safety without choosing another site.
            Physics.SyncTransforms();if(!CheckApproach(LandingPosition,LandingRotation)){LandingAvailable=false;LandingStatus="LANDING BLOCKED · APPROACH OBSTACLE";return false;}
            if(Speed>LandingMaxSpeed||GroundClearance>LandingAltitudeLimit){LandingAvailable=false;LandingStatus="LANDING UNAVAILABLE · SLOW / DESCEND";return false;}
            BeginAutoFlight(LandingPosition,LandingRotation,false);Rebase();return true;
        }
        static Double3 LandingCurve(Double3 start,Double3 end,double t){
            var up=new Double3(PlanetPrecisionPolicy.Direction(end));
            var delta=end-start;
            var horizontal=delta-up*CruiseDot(delta,up);
            // Evaluate the metre-scale curve around the starting point. The
            // interpolation weights never multiply the full planet radius.
            // Give a ship skimming the terrain a rising first leg before turning
            // and settling onto the site. Higher approaches retain their curve.
            double lift=Math.Max(0,NearSurfaceLift+CruiseDot(delta,up));
            var a=horizontal*.35+up*lift;
            var b=delta+up*Math.Min(180,Math.Max(20,delta.Magnitude*.3));
            double q=1-t;
            return start+a*(3*q*q*t)+b*(3*q*t*t)+delta*(t*t*t);
        }
        bool LandingFeetClear(Double3 from,Quaternion fromRotation,Double3 to,Quaternion toRotation,bool recovering){
            for(int z=-1;z<=1;z++)for(int x=-1;x<=1;x++){
                var local=new Double3(x*26,-8,z*50);
                double clearance=FootClearance(to+Double3.Rotate(toRotation,local));
                if(clearance>=MinimumFootClearance)continue;
                if(!recovering||clearance<FootClearance(from+Double3.Rotate(fromRotation,local))-.001)return false;
            }
            return true;
        }
        bool CheckApproach(Double3 end,Quaternion rotation){
            var previous=pose.position;var previousRotation=pose.rotation;
            for(int i=1;i<=16;i++){
                float time=i/16f;
                double eased=time*time*(3-2*time);
                var point=LandingCurve(pose.position,end,eased);
                float turn=Mathf.Clamp01(time/.7f);turn=turn*turn*(3-2*turn);
                var nextRotation=Quaternion.Slerp(pose.rotation,rotation,turn);
                if(!HullSweep(previous,point,previousRotation)||!HullSweep(previous,point,nextRotation)||
                    !LandingFeetClear(previous,previousRotation,point,nextRotation,i<16&&point.Magnitude>previous.Magnitude))return false;
                previous=point;previousRotation=nextRotation;
            }
            return true;
        }
        public void RefreshLandingPreview(bool force=false){if(AutoFlightActive)return;if(!force&&Time.unscaledTime<nextLandingRefresh)return;nextLandingRefresh=Time.unscaledTime+.2f;LandingAvailable=false;
            if(Landed){if(!LandingStatus.StartsWith("TAKEOFF BLOCKED"))LandingStatus="LANDED · SPACE TO TAKE OFF";LandingPosition=pose.position;LandingRotation=pose.rotation;return;}
            if(GroundClearance>LandingAltitudeLimit){LandingStatus=$"LANDING RED · HOLD C TO DESCEND BELOW {LandingAltitudeLimit:0} m";return;}
            if(Speed>LandingMaxSpeed){LandingStatus="LANDING RED · SLOW BELOW 180 m/s";return;}
            landingRevision=SimulationDefinition.Edits.Revision;var up=Direction;var heading=Vector3.ProjectOnPlane(pose.rotation*Vector3.forward,up).normalized;if(heading.sqrMagnitude<.1f)heading=Vector3.ProjectOnPlane(pose.rotation*Vector3.up,up).normalized;
            var drift=Vector3.ProjectOnPlane(pose.linearVelocity.Float,up);var target=pose.position+new Double3(Vector3.ClampMagnitude(drift*.65f,140));var direction=PlanetPrecisionPolicy.Direction(target);
            if(!SurveyLandingFootprint(direction,heading,out var position,out var rotation,out var reason)){LandingStatus="LANDING RED · "+reason;return;}
            LandingPosition=position;LandingRotation=rotation;
            Physics.SyncTransforms();if(OverlapsHull(LandingPosition,LandingRotation)||!CheckApproach(LandingPosition,LandingRotation)){LandingStatus="LANDING RED · OBSTRUCTED APPROACH";return;}
            LandingAvailable=true;LandingStatus="LANDING GREEN · SPACE TO LAND";
        }
        bool SurveyLandingFootprint(Vector3 direction,Vector3 heading,out Double3 position,out Quaternion rotation,out string reason){
            heading=Vector3.ProjectOnPlane(heading,direction).normalized;
            if(heading.sqrMagnitude<.5f)heading=Vector3.Cross(direction,Mathf.Abs(direction.y)>.9f?Vector3.right:Vector3.up).normalized;
            float h=surface.SampleHeight(direction);var right=Vector3.Cross(direction,heading).normalized;
            float Height(float x,float z){var d=PlanetPrecisionPolicy.Direction(new Double3(direction)*SimulationDefinition.radius+new Double3(right*x+heading*z));return surface.SampleHeight(d);}
            float sx=(Height(26,0)-Height(-26,0))/52,sz=(Height(0,50)-Height(0,-50))/100;var normal=(direction-right*sx-heading*sz).normalized;
            rotation=Quaternion.LookRotation(Vector3.ProjectOnPlane(heading,normal).normalized,normal);float high=0,low=0;bool water=h<=SimulationDefinition.oceanHeight;
            for(int z=-4;z<=4;z++)for(int x=-2;x<=2;x++){float px=x*13,pz=z*12.5f;float sample=Height(px,pz);water|=sample<=SimulationDefinition.oceanHeight;float residual=sample-h-sx*px-sz*pz;high=Mathf.Max(high,residual);low=Mathf.Min(low,residual);}
            position=surface.GetSurfacePositionPrecise(direction)+new Double3(normal)*(8.3+high);
            reason=water?"WATER":Vector3.Dot(normal,direction)<Mathf.Cos(8*Mathf.Deg2Rad)||high-low>2.5f?"STEEP / UNEVEN GROUND":null;
            return reason==null;
        }
        void LandingLine(Double3 a,Double3 b,Double3 anchor){var x=(a-anchor).Float;var y=(b-anchor).Float;landingLines[landingLineCount++]=new Vector4(x.x,x.y,x.z,1);landingLines[landingLineCount++]=new Vector4(y.x,y.y,y.z,1);}
        int landingVertices;
        public bool LandingPreviewVisible=>active&&FlightAssistEnabled&&LandingAvailable&&!Landed&&!AutoFlightActive&&ShowLandingPreview;
        public void RenderLanding(){landingVertices=0;if(!active||!FlightAssistEnabled||!ShowLandingPreview)return;RefreshLandingPreview();if(!LandingPreviewVisible)return;landingLineCount=0;var start=pose.position;var previous=start;
            for(int i=1;i<=16;i++){var point=AutoFlightActive?AutoPoint(Mathf.Lerp(AutoFlightProgress,1,i/16f)):LandingCurve(start,LandingPosition,i/16f);LandingLine(previous,point,start);previous=point;}
            // A full-size landing footprint and hull outline show the orientation the landing transition will adopt.
            Double3 Point(float x,float y,float z)=>LandingPosition+Double3.Rotate(LandingRotation,new Double3(x,y,z));
            for(int level=0;level<2;level++){float y=level==0?-7.8f:2.5f;LandingLine(Point(-27,y,-50),Point(27,y,-50),start);LandingLine(Point(27,y,-50),Point(27,y,39),start);LandingLine(Point(27,y,39),Point(-27,y,39),start);LandingLine(Point(-27,y,39),Point(-27,y,-50),start);}
            LandingLine(Point(-27,-7.8f,-50),Point(-27,2.5f,-50),start);LandingLine(Point(27,-7.8f,-50),Point(27,2.5f,-50),start);LandingLine(Point(-27,-7.8f,39),Point(-27,2.5f,39),start);LandingLine(Point(27,-7.8f,39),Point(27,2.5f,39),start);LandingLine(Point(0,2.5f,10),Point(0,2.5f,50),start);LandingLine(Point(0,2.5f,50),Point(-8,2.5f,38),start);LandingLine(Point(0,2.5f,50),Point(8,2.5f,38),start);
            landingBuffer.SetData(landingLines,0,0,landingLineCount);landingMaterial.SetBuffer("_LandingPoints",landingBuffer);landingMaterial.SetVector("_LandingOrigin",world.RenderBodyPosition(start));landingMaterial.SetVector("_LandingScreen",new Vector4(camera.pixelWidth,camera.pixelHeight,camera.nearClipPlane,0));landingMaterial.SetMatrix("_LandingVP",GL.GetGPUProjectionMatrix(camera.projectionMatrix,true)*camera.worldToCameraMatrix);landingMaterial.SetColor("_LandingColour",(LandingAvailable||AutoFlightActive)?new Color(.08f,1,.25f,.8f):new Color(1,.06f,.02f,.85f));landingVertices=landingLineCount/2*6;
        }
        void DisposeLanding(){landingBuffer?.Dispose();ArmyLifetime.Destroy(landingMaterial);}
    }
}
