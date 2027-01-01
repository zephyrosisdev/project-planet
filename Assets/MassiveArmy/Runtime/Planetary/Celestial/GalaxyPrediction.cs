using System;
using System.Diagnostics;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    /// <summary>Bounded work per rendered frame. Published trajectories are complete snapshots, with no per-sample allocations.</summary>
    public sealed class GalaxyPrediction
    {
        public const int Samples=160;
        public readonly Double3[] FramePositions=new Double3[Samples];
        readonly Double3[] pending=new Double3[Samples];
        readonly CelestialState[] states;
        readonly GalaxyModel model;
        readonly Stopwatch timer=new Stopwatch();
        int step,reference,pendingPrimary,pendingSecond,pendingFrame;Double3 p,v;double startTime,time,spacing;
        bool running;float next;
        public int Count {get;private set;}
        public int Revision {get;private set;}
        public int Primary {get;private set;}
        public int Secondary {get;private set;}
        public int FrameNode {get;private set;}
        public double PrimaryShare {get;private set;}
        double pendingShare;
        public string Status {get;private set;}="PREDICTING MULTI-BODY PATH";
        public double Horizon {get;private set;}
        public double HorizonLimit {get;private set;}
        // At equal surface gravity, orbital period grows with sqrt(radius).
        internal static double ScaledHorizon(double configured,double radius)=>Math.Max(60,configured)*Math.Sqrt(Math.Max(1,radius/60000.0));
        public double Timestamp {get;private set;}
        public bool Impact {get;private set;}
        bool pendingImpact,pendingBound;string pendingStatus;double referenceSurface,orbitPeriod;PlanetSurface referenceTerrain;OrbitHoldForecast pendingHold;
        public bool MaintainedOrbit {get;private set;}
        public bool FullOrbitWindow {get;private set;}
        public double MaxSliceMs {get;private set;}
        public GalaxyPrediction(GalaxyModel model){this.model=model;states=new CelestialState[model.Nodes.Length];}
        public void Invalidate(){running=false;Count=0;Impact=false;MaintainedOrbit=false;FullOrbitWindow=false;Status="RECALCULATING FLIGHT PATH";next=0;}
        public void Tick(PlanetDefinition body,SpacePose pose,bool landed,OrbitHoldForecast hold=default){
            if(landed){running=false;Count=0;Status="LANDED";return;}
            if(!running&&UnityEngine.Time.unscaledTime>=next){
                reference=model.NodeFor(body);referenceSurface=body.radius+Math.Max(body.ReliefBound,body.oceanHeight)+8;if(referenceTerrain?.Definition!=body)referenceTerrain=new PlanetSurface(body);pendingHold=hold;startTime=time=model.Time;model.Evaluate(time,states);var here=states[reference].position+pose.position;
                pendingPrimary=model.Strongest(here,states,out pendingShare,out pendingSecond);
                pendingFrame=pendingPrimary;
                if(model.Nodes[pendingPrimary].kind==CelestialKind.Star&&model.Nodes[pendingSecond].kind==CelestialKind.Star&&model.Nodes[pendingPrimary].parent==model.Nodes[pendingSecond].parent)pendingFrame=model.Nodes[pendingPrimary].parent;
                var primary=model.Nodes[pendingPrimary];var rel=here-states[pendingPrimary].position;var vel=pose.linearVelocity+states[reference].velocity-states[pendingPrimary].velocity;
                var osculating=PlanetOrbit.Calculate(rel,vel,primary.EffectiveMu(rel.Magnitude));double horizon=osculating.Valid&&osculating.Bound?osculating.Period:Math.Max(300,rel.Magnitude/Math.Max(1,vel.Magnitude)*2);
                pendingBound=osculating.Valid&&osculating.Bound;orbitPeriod=pendingBound?osculating.Period:double.PositiveInfinity;
                if(pendingHold.enabled&&pendingHold.node>=0){var held=model.Nodes[pendingHold.node];horizon=orbitPeriod=2*Math.PI*Math.Sqrt(pendingHold.radius*pendingHold.radius*pendingHold.radius/held.EffectiveMu(pendingHold.radius));pendingBound=true;}
                HorizonLimit=ScaledHorizon(model.Settings.predictionHorizon,primary.radius);if(pendingBound)HorizonLimit=Math.Max(HorizonLimit,Math.Min(HorizonLimit*4,orbitPeriod));horizon=Math.Max(60,Math.Min(HorizonLimit,horizon));spacing=horizon/(Samples-1);
                p=pose.position;v=pose.linearVelocity;step=0;pendingImpact=false;pendingStatus=(pendingHold.enabled?"PREDICTED POWERED ORBIT HOLD · ":"PREDICTED COAST · ")+(pendingShare<.95?"MULTI-BODY":"PRIMARY DOMINATED");running=true;
            }
            if(!running)return;timer.Restart();
            while(step<Samples){
                // Keep the same horizon and sample budget, with denser points
                // where the near-field line is most visible from the cockpit.
                double target=startTime+step*spacing*(.25+.75*step/(Samples-1d));
                while(time<target-1e-8){model.Evaluate(time,states);double h=Math.Min(target-time,model.SafeStep(states[reference].position+p,states));if(pendingHold.enabled&&pendingHold.node>=0){h=Math.Min(h,5);var centre=states[pendingHold.node];var radial=states[reference].position+p-centre.position;var velocity=v+states[reference].velocity-centre.velocity;var desired=PlanetSpacecraft.OrbitHoldTarget(radial,velocity,pendingHold.heading,pendingHold.right,model.Nodes[pendingHold.node].EffectiveMu(radial.Magnitude),pendingHold.radius,pendingHold.planeNormal);v+=PlanetSpacecraft.OrbitVelocityImpulse(radial,desired,velocity,pendingHold.acceleration,h);}model.Integrate(ref p,ref v,reference,time,h,new Double3());time+=h;
                    var integrated=model.IntegrationStates;var point=integrated[reference].position+p;
                    if(CheckImpact(point,integrated)){StoreSample(integrated);Publish();MaxSliceMs=Math.Max(MaxSliceMs,timer.Elapsed.TotalMilliseconds);return;}
                    if(timer.Elapsed.TotalMilliseconds>=model.Settings.predictionBudgetMs){MaxSliceMs=Math.Max(MaxSliceMs,timer.Elapsed.TotalMilliseconds);return;}}
                model.Evaluate(time,states);var absolute=states[reference].position+p;StoreSample(states);
                CheckImpact(absolute,states);
                if(pendingImpact||step==Samples){Publish();break;}
                if(timer.Elapsed.TotalMilliseconds>=model.Settings.predictionBudgetMs)break;
            }
            MaxSliceMs=Math.Max(MaxSliceMs,timer.Elapsed.TotalMilliseconds);
        }
        void StoreSample(CelestialState[] ephemeris)
        {
            pending[step++]=p+(ephemeris[reference].position-ephemeris[pendingFrame].position);
        }
        bool CheckImpact(Double3 point,CelestialState[] ephemeris){
            for(int i=0;i<model.Nodes.Length;i++){var node=model.Nodes[i];if(node.kind==CelestialKind.Barycentre)continue;
                double surface=i==reference?referenceSurface:node.radius*(node.planet>=0?1.03:1);var delta=point-ephemeris[i].position;
                if(Math.Abs(delta.x)>surface||Math.Abs(delta.y)>surface||Math.Abs(delta.z)>surface)continue;
                if(i==reference){var body=referenceTerrain.Definition;surface=body.radius+Math.Max(referenceTerrain.SampleHeight(PlanetPrecisionPolicy.Direction(delta)),body.oceanHeight)+8;}
                if(delta.Magnitude<=surface){pendingImpact=true;pendingStatus=(node.White?"PATH MEETS · ":node.Mouth?"PATH ENTERS · ":node.Visitable?"PATH CROSSES THE HORIZON · ":"PREDICTED IMPACT · ")+node.name;return true;}
            }return false;
        }
        void Publish(){
            Count=step;Revision++;Array.Copy(pending,FramePositions,step);Primary=pendingPrimary;Secondary=pendingSecond;FrameNode=pendingFrame;PrimaryShare=pendingShare;Impact=pendingImpact;Horizon=time-startTime;Timestamp=startTime;Status=pendingStatus;MaintainedOrbit=pendingHold.enabled;FullOrbitWindow=pendingBound&&Horizon>=orbitPeriod*.999;
            if(!Impact&&Count>1){double initial=FramePositions[0].Magnitude,final=FramePositions[Count-1].Magnitude;
                if(final>initial*1.5)Status="OUTBOUND / ENCOUNTER POSSIBLE";
                else if(pendingBound&&final<initial*1.5&&PrimaryShare>=.95)Status=(MaintainedOrbit?"POWERED ORBIT HOLD":"PREDICTED BOUND")+(FullOrbitWindow?" · FULL ORBIT WINDOW":" · PARTIAL ORBIT WINDOW");
            }
            running=false;next=UnityEngine.Time.unscaledTime+.5f;
        }
    }
}
