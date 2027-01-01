using System;
using System.Collections.Generic;
using UnityEngine;
namespace MassiveArmy.Planetary
{
    public enum CelestialKind { BlackHole,Barycentre,Star,Planet,Moon,Asteroid,Artificial,Wormhole,WhiteHole }
    public enum StellarClass { RedDwarf,YellowDwarf,BlueStar,RedGiant,WhiteDwarf }
    public sealed partial class CelestialBody
    {
        string identity;
        public string stableId
        {
            get => identity;
            set
            {
                identity = value;
                LocatedKey = value + ":located";
                IdentifiedKey = value + ":identified";
                if (kind == CelestialKind.Barycentre) SystemSurveyKey = value + ":system-surveyed";
            }
        }
        internal string LocatedKey { get; private set; }
        internal string IdentifiedKey { get; private set; }
        internal string SystemSurveyKey { get; private set; }
        public double Mass=>mu/6.67430e-11;
        public double SurfaceGravity=>radius>0?mu/(radius*radius):0;
        public double rotationRate;
        public CelestialEnvironment environment;
        public PlanetResourceProfile composition;
        public int id,parent=-1,system=-1,planet=-1;
        public string name;
        public CelestialKind kind;
        public StellarClass stellarClass;
        /// <summary>A barycentre pulls nothing itself; this is what its stars pull with together.</summary>
        public double starMu;
        public double mu,radius,semiMajor,eccentricity,phase,meanMotion;
        public Quaternion plane=Quaternion.identity;
        public Color colour=Color.white;
    }
    public struct CelestialState {public Double3 position,velocity,acceleration;}
    /// <summary>Seeded, prescribed Kepler hierarchy. Ships feel summed Newtonian sources, never a switched primary's gravity.</summary>
    public sealed class GalaxyModel
    {
        public readonly GalaxyDefinition Settings;
        public readonly CelestialBody[] Nodes;
        public readonly int[] PlanetNodes,SystemNodes;
        /// <summary>Black holes a ship can visit, one per system at most.</summary>
        public readonly int[] HoleNodes;
        /// <summary>Wormhole mouths. Each names its partner, which is always in another system.</summary>
        public readonly int[] MouthNodes;
        /// <summary>White holes, one for each of HoleNodes and always in another system.</summary>
        public readonly int[] WhiteNodes;
        public readonly CelestialState[] Current;
        public readonly Vector3 HomeSunDirection;
        public UniversePosition Origin {get;private set;}
        public double Time {get;private set;}
        internal float WorldScale {get;}
        readonly Dictionary<int,int> planetLookup=new Dictionary<int,int>();
        readonly CelestialState[] scratch;
        internal CelestialState[] IntegrationStates=>scratch;
        readonly int[][] systemSources;
        readonly double[] systemMass,systemExtent;
        public GalaxyModel(GalaxyDefinition settings,PlanetSystemDefinition local,PlanetDefinition home,out PlanetDefinition[] planets,Vector3? startingSunDirection=null)
        {
            Settings=settings;WorldScale=local.RuntimeSizeMultiplier;uint random=unchecked((uint)(settings.seed^local.seed^home.terrainSeed))|1;
            uint Next(){random^=random<<13;random^=random>>17;random^=random<<5;return random;}
            double Value()=>(Next()>>8)/16777216.0;
            int systems=Mathf.Clamp(settings.starSystems,2,256),perSystem=Mathf.Clamp(settings.planetsPerSystem,1,6);
            var nodes=new List<CelestialBody>();var defs=new List<PlanetDefinition>();var indices=new List<int>();
            int nameSeed=settings.seed^local.seed^home.terrainSeed;var usedNames=new HashSet<string>();string homeName=PlanetNames.Placeholder(home.displayName)?null:home.displayName;if(homeName!=null)usedNames.Add(homeName);
            nodes.Add(new CelestialBody{id=0,name="Galactic black hole",kind=CelestialKind.BlackHole,mu=Math.Max(1e16,settings.blackHoleMu),radius=local.RuntimeSizeMultiplier*Math.Max(1000,2*settings.blackHoleMu/(local.RuntimeSizeMultiplier*local.RuntimeSizeMultiplier)/(299792458.0*299792458.0))});
            SystemNodes=new int[systems];systemSources=new int[systems][];systemMass=new double[systems];systemExtent=new double[systems];
            for(int s=0;s<systems;s++){
                double minimumGalaxyRadius=Math.Max(settings.systemOrbitRadius,Math.Max(500000,settings.binarySeparation)*12)*Math.Pow(1.7,perSystem-1)*systems;
                double ring=Math.Max(minimumGalaxyRadius,Math.Max(settings.systemOrbitRadius*100,settings.galaxyRadius))*(.18+.82*Math.Sqrt((s+.5)/systems));
                double angle=s%Mathf.Clamp(settings.spiralArms,2,6)*Math.PI*2/Mathf.Clamp(settings.spiralArms,2,6)+Math.Log(ring/Math.Max(1,settings.galaxyRadius))*.9+(Value()-.5)*.3;
                int bary=nodes.Count;SystemNodes[s]=bary;
                nodes.Add(new CelestialBody{id=bary,name=s==0?"Home binary":"System "+s,kind=CelestialKind.Barycentre,parent=0,system=s,semiMajor=ring,phase=angle,plane=Quaternion.Euler((float)(Value()-.5)*6,0,(float)(Value()-.5)*6),meanMotion=Math.Sqrt(nodes[0].mu/(ring*ring*ring))});
                bool binary=s==0||Value()<settings.binaryFraction;
                double massA=Math.Max(1e13,settings.stellarMu)*(.6+Value()*.8),massB=binary?massA*(.4+Value()*.6):0,total=massA+massB;
                double separation=Math.Max(500000,settings.binarySeparation),phase=Value()*Math.PI*2,n=Math.Sqrt(total/(separation*separation*separation));
                var sources=new List<int>();
                for(int k=0;k<(binary?2:1);k++){
                    int index=nodes.Count;var type=(StellarClass)(Next()%5);double mu=k==0?massA:massB;
                    double radius=type==StellarClass.RedGiant?160000:type==StellarClass.WhiteDwarf?22000:type==StellarClass.BlueStar?95000:65000;
                    var colour=type==StellarClass.RedDwarf?new Color(1,.3f,.12f):type==StellarClass.RedGiant?new Color(1,.52f,.2f):type==StellarClass.BlueStar?new Color(.4f,.65f,1):type==StellarClass.WhiteDwarf?new Color(.8f,.9f,1):new Color(1,.88f,.58f);
                    nodes.Add(new CelestialBody{id=index,parent=bary,system=s,name=(s==0?"Home":("S"+s))+" "+(k==0?"A":"B"),kind=CelestialKind.Star,stellarClass=type,colour=colour,mu=mu,radius=radius*local.RuntimeSizeMultiplier,semiMajor=binary?separation*(k==0?massB:massA)/total:0,meanMotion=n,phase=phase+k*Math.PI});sources.Add(index);
                }
                nodes[bary].starMu=total;
                double first=Math.Max(settings.systemOrbitRadius,separation*12);
                for(int p=0;p<perSystem;p++){
                    int pi=defs.Count,index=nodes.Count;var d=s==0&&p==0?home:UnityEngine.Object.Instantiate(home);
                    if(pi!=0){d.bodyId=home.bodyId+pi;d.terrainSeed=(int)(Next()&0x7fffffff);d.radius=Mathf.Lerp(Mathf.Max(20000,local.radiusRange.x),Mathf.Max(20000,local.radiusRange.y),(float)Value());d.terrainHeight=d.radius/local.RuntimeSizeMultiplier*.015f;d.oceanHeight=Mathf.Lerp(-200,120,(float)Value());d.gravitationalParameter=9.81*d.radius*d.radius;d.atmosphereHeight=d.radius/local.RuntimeSizeMultiplier/12;}
                    if(pi!=0)PlanetWeather.Generate(d);
                    d.displayName=pi==0&&homeName!=null?homeName:PlanetNames.Unique(nameSeed,pi,usedNames);d.name=d.displayName;
                    double a=first*Math.Pow(1.7,p),e=p==0?0:Value()*.12;
                    // Circumbinary planets orbit the common barycentre, outside the binary separation.
                    nodes.Add(new CelestialBody{id=index,parent=bary,system=s,planet=pi,name=d.displayName,kind=CelestialKind.Planet,mu=d.gravitationalParameter,radius=d.radius,semiMajor=a,eccentricity=e,meanMotion=Math.Sqrt(total/(a*a*a)),phase=pi==0?Math.Atan2(-1.3,-1):Value()*Math.PI*2,plane=Quaternion.Euler((float)(Value()-.5)*8,0,(float)(Value()-.5)*8)});
                    indices.Add(index);defs.Add(d);sources.Add(index);systemExtent[s]=Math.Max(systemExtent[s],a*(1+e));
                }
                systemSources[s]=sources.ToArray();foreach(int i in sources)systemMass[s]+=nodes[i].mu;
            }
            // Appended last and seeded apart, so every older body keeps its place, id and identity.
            var holes=new List<int>();var bare=(double[])systemMass.Clone();
            uint SystemSeed(int s){uint seed=unchecked((uint)nameSeed*2654435761u^(uint)(s+1)*2246822519u);seed^=seed>>15;seed=unchecked(seed*3266489917u);return seed^seed>>13;}
            for(int s=0;s<systems;s++){
                uint seed=SystemSeed(s);
                if(s!=0&&seed%8!=0)continue;
                double k=local.RuntimeSizeMultiplier,a=Math.Max(settings.systemOrbitRadius,Math.Max(500000,settings.binarySeparation)*12)*Math.Pow(1.7,perSystem);
                int index=nodes.Count;double turn=(seed>>8&1023)/1024.0*Math.PI*2;
                nodes.Add(new CelestialBody{id=index,parent=SystemNodes[s],system=s,name=HoleNames[(seed>>18)%HoleNames.Length],kind=CelestialKind.BlackHole,colour=new Color(1,.6f,.28f),mu=1.78e14*k*k,radius=200000*k,semiMajor=a,meanMotion=Math.Sqrt(systemMass[s]/(a*a*a)),phase=turn,plane=Quaternion.Euler(((seed>>4&15)-7.5f)*.6f,0,((seed>>12&15)-7.5f)*.6f)});
                holes.Add(index);systemSources[s]=new List<int>(systemSources[s]){index}.ToArray();systemExtent[s]=Math.Max(systemExtent[s],a);
            }
            HoleNodes=holes.ToArray();
            // Wormholes come after the holes for the same reason. A mouth shares the hole's orbit from the far side
            // of the star, so the two never meet. Home always has one; an eighth as many again as there are systems follow.
            var mouths=new List<int>();var order=new List<int>();for(int s=1;s<systems;s++)order.Add(s);
            uint Rank(int s)=>unchecked((SystemSeed(s)^0x9e3779b9u)*2246822519u);order.Sort((a,b)=>Rank(a)!=Rank(b)?Rank(a).CompareTo(Rank(b)):a.CompareTo(b));order.Insert(0,0);
            for(int pair=0;pair<1+systems/8&&pair*2+1<systems;pair++)for(int end=0;end<2;end++){
                int s=order[pair*2+end],index=nodes.Count;uint seed=SystemSeed(s);
                double k=local.RuntimeSizeMultiplier,r=400*k,a=Math.Max(settings.systemOrbitRadius,Math.Max(500000,settings.binarySeparation)*12)*Math.Pow(1.7,perSystem);
                nodes.Add(new CelestialBody{id=index,parent=SystemNodes[s],partner=end==0?index+1:index-1,system=s,name=MouthNames[(SystemSeed(0)+(uint)pair)%MouthNames.Length]+(end==0?" Gate":" Reach"),kind=CelestialKind.Wormhole,colour=new Color(.62f,.86f,1),mu=r*r,radius=r,semiMajor=a,meanMotion=Math.Sqrt(bare[s]/(a*a*a)),phase=((seed>>8&1023)/1024.0+.5)*Math.PI*2,plane=Quaternion.Euler(((seed>>4&15)-7.5f)*.6f,0,((seed>>12&15)-7.5f)*.6f)});
                mouths.Add(index);systemSources[s]=new List<int>(systemSources[s]){index}.ToArray();systemMass[s]+=nodes[index].mu;systemExtent[s]=Math.Max(systemExtent[s],a);
            }
            MouthNodes=mouths.ToArray();
            // White holes are newer still, so they follow the mouths. Each keeps a quarter turn from both, in a system with no black hole if there is one.
            var whites=new List<int>();var exits=new List<int>(order);exits.Remove(0);exits.Reverse();
            foreach(int hole in holes){
                int from=nodes[hole].system,s=exits.Find(x=>x!=from&&!holes.Exists(h=>nodes[h].system==x));if(s==0)s=exits.Find(x=>x!=from);if(s==0)continue;exits.Remove(s);
                int index=nodes.Count;uint seed=SystemSeed(s);double a=Math.Max(settings.systemOrbitRadius,Math.Max(500000,settings.binarySeparation)*12)*Math.Pow(1.7,perSystem),r=nodes[hole].radius;
                nodes.Add(new CelestialBody{id=index,parent=SystemNodes[s],passage=hole,system=s,name=nodes[hole].name+" Dawn",kind=CelestialKind.WhiteHole,colour=new Color(.86f,.94f,1),mu=WhiteHole.Push*r*r,radius=r,semiMajor=a,meanMotion=Math.Sqrt(bare[s]/(a*a*a)),phase=((seed>>8&1023)/1024.0+.25)*Math.PI*2,plane=Quaternion.Euler(((seed>>4&15)-7.5f)*.6f,0,((seed>>12&15)-7.5f)*.6f)});
                nodes[hole].passage=index;whites.Add(index);systemSources[s]=new List<int>(systemSources[s]){index}.ToArray();systemExtent[s]=Math.Max(systemExtent[s],a);
            }
            WhiteNodes=whites.ToArray();
            Nodes=nodes.ToArray();foreach(var node in Nodes)node.stableId=$"{nameSeed}:celestial:{node.id}";PlanetNodes=indices.ToArray();planets=defs.ToArray();Current=new CelestialState[Nodes.Length];scratch=new CelestialState[Nodes.Length];
            HomeSunDirection=(startingSunDirection??new Vector3(1,.12f,1.3f)).normalized;
            Evaluate(0,Current);var homeOffset=Current[PlanetNodes[0]].position-Current[SystemNodes[0]].position;
            var daylight=Quaternion.FromToRotation(homeOffset.Float.normalized,-HomeSunDirection);
            for(int i=0;i<Nodes.Length;i++)if(Nodes[i].system==0&&Nodes[i].kind!=CelestialKind.Barycentre)Nodes[i].plane=daylight*Nodes[i].plane;
            Evaluate(0,Current);Origin=home.position.Add(Current[PlanetNodes[0]].position*-1);
            for(int i=0;i<planets.Length;i++)planetLookup.Add(planets[i].bodyId,PlanetNodes[i]);
            Publish(0,planets);
        }
        static readonly string[] MouthNames={"Vesper","Halcyon","Orison","Tamar","Solace","Kestrel","Marrow","Lodestar"};
        static readonly string[] HoleNames={"Sable","The Kiln","Umbra","The Anvil","Lantern","Hollow Crown","The Mill","Cinder Gate"};
        /// <summary>The visitable hole within the given number of its own radii, and the offset from it.</summary>
        internal bool NearHole(Double3 position,CelestialState[] states,double radii,out int hole,out Double3 offset){
            foreach(int i in HoleNodes){offset=position-states[i].position;if(offset.Magnitude<=Nodes[i].radius*radii){hole=i;return true;}}
            hole=-1;offset=default;return false;
        }
        bool NearAnomaly(Double3 position,CelestialState[] states,double radii,out int node,out Double3 offset){
            if(NearHole(position,states,radii,out node,out offset))return true;
            foreach(int i in MouthNodes){offset=position-states[i].position;if(offset.Magnitude<=Nodes[i].radius*radii){node=i;return true;}}
            return NearWhite(position,states,radii,out node,out offset);
        }
        /// <summary>The white hole within the given number of its own radii, and the offset from it.</summary>
        internal bool NearWhite(Double3 position,CelestialState[] states,double radii,out int node,out Double3 offset){
            foreach(int i in WhiteNodes){offset=position-states[i].position;if(offset.Magnitude<=Nodes[i].radius*radii){node=i;return true;}}
            node=-1;offset=default;return false;
        }
        public int NodeFor(PlanetDefinition body)=>planetLookup.TryGetValue(body.bodyId,out int index)?index:-1;
        internal double NavigationSystemExtent(int system) => systemExtent[system];
        internal int LocalNavigationSystem(Double3 position)
        {
            int nearest = -1;
            double best = double.PositiveInfinity;
            for (int system = 0; system < SystemNodes.Length; system++)
            {
                var offset = Current[SystemNodes[system]].position - position;
                double distanceSquared = offset.x * offset.x + offset.y * offset.y + offset.z * offset.z;
                if (distanceSquared >= best) continue;
                nearest = system;
                best = distanceSquared;
            }
            if (nearest < 0) return -1;
            double limit = NavigationSystemExtent(nearest) * 2;
            return best <= limit * limit ? nearest : -1;
        }
        public void Evaluate(double time,CelestialState[] states){
            for(int i=0;i<Nodes.Length;i++){
                var body=Nodes[i];var state=body.parent<0?new CelestialState():states[body.parent];
                if(body.semiMajor>0){double m=Math.IEEERemainder(body.phase+body.meanMotion*time,Math.PI*2),e=body.eccentricity,E=m;
                    if(e>0)for(int k=0;k<8;k++){double correction=(E-e*Math.Sin(E)-m)/(1-e*Math.Cos(E));E-=correction;if(Math.Abs(correction)<1e-13)break;}
                    double c=Math.Cos(E),s=Math.Sin(E),q=Math.Sqrt(1-e*e),a=body.semiMajor,den=1-e*c,rate=body.meanMotion/den;
                    var p=Double3.Rotate(body.plane,new Double3(a*(c-e),0,a*q*s));
                    var v=Double3.Rotate(body.plane,new Double3(-a*s*rate,0,a*q*c*rate));
                    state.position+=p;state.velocity+=v;state.acceleration+=p*(-body.meanMotion*body.meanMotion/(den*den*den));
                }
                states[i]=state;
            }
        }
        public void Publish(double time,PlanetDefinition[] planets){Time=time;Evaluate(time,Current);for(int p=0;p<planets.Length;p++){var state=Current[PlanetNodes[p]];planets[p].position=Origin.Add(state.position);planets[p].velocity=state.velocity;}}
        public Double3 Acceleration(Double3 position,CelestialState[] states){
            var result=FieldAt(position,states);
            // Bodies ride fixed orbits, so a hole does not quite fall as the field says it should. Ships near one
            // are given the same difference, or that mismatch would slowly pull every orbit out of round.
            if(NearAnomaly(position,states,60,out int hole,out var offset)){
                double near=Math.Min(1,(60-offset.Magnitude/Nodes[hole].radius)/20);
                result+=(states[hole].acceleration-FieldAt(states[hole].position,states))*near;
            }
            return result;
        }
        Double3 FieldAt(Double3 position,CelestialState[] states){
            // Planets do not feel a hole, so its pull ends well short of them. Otherwise it would drag ships out of orbit there.
            Double3 Force(int i){var d=states[i].position-position;var node=Nodes[i];if(node.White){double m=Math.Max(1,d.Magnitude);return d*(-WhiteHole.Outward(node.radius,m)/m);}if(node.Visitable){double m=Math.Max(1,d.Magnitude);return d*(node.GravityAt(m)*BlackHole.Reach(node.radius,m)/m);}double r=Math.Max(node.radius,d.Magnitude);return d*(node.mu/Math.Max(1,r*r*r));}
            Double3 result=Force(0);
            for(int s=0;s<SystemNodes.Length;s++){
                var d=states[SystemNodes[s]].position-position;double r=Math.Max(1,d.Magnitude),extent=systemExtent[s];
                double blend=Math.Max(0,Math.Min(1,(r/Math.Max(1,extent)-6)/2));blend=blend*blend*(3-2*blend);
                if(blend>0)result+=d*(systemMass[s]*blend/(r*r*r));
                if(blend<1)foreach(int i in systemSources[s])result+=Force(i)*(1-blend);
            }
            return result;
        }
        public Double3 RelativeAcceleration(Double3 local,int reference,double time){Evaluate(time,scratch);return Acceleration(scratch[reference].position+local,scratch)-scratch[reference].acceleration;}
        // Velocity Verlet with a bounded substep chosen from the strongest local dynamical timescale.
        public void Integrate(ref Double3 p,ref Double3 v,int reference,double time,double dt,Double3 thrust,
            CelestialState[] startStates=null,CelestialState[] endStates=null){
            double remaining=dt;
            while(remaining>1e-9){Evaluate(time,scratch);
                if(startStates!=null&&remaining==dt)Array.Copy(scratch,startStates,scratch.Length);
                var absolute=scratch[reference].position+p;double h=Math.Min(remaining,SafeStep(absolute,scratch));
                var a=Acceleration(absolute,scratch)-scratch[reference].acceleration+thrust;var next=p+v*h+a*(h*h*.5);
                Evaluate(time+h,scratch);var b=Acceleration(scratch[reference].position+next,scratch)-scratch[reference].acceleration+thrust;
                p=next;v+=(a+b)*(h*.5);remaining-=h;time+=h;
            }
            if(endStates!=null)Array.Copy(scratch,endStates,scratch.Length);
        }
        public double SafeStep(Double3 p,CelestialState[] states){double h=600;
            for(int i=0;i<Nodes.Length;i++){if(Nodes[i].mu<=0)continue;double r=Nodes[i].TimescaleDistance((states[i].position-p).Magnitude);h=Math.Min(h,.025*Math.Sqrt(r*r*r/Nodes[i].mu));}return Math.Max(.01,h);
        }
        // Local dynamical influence (mu/r^3), rather than uniform acceleration shared by the whole system.
        public int Strongest(Double3 p,CelestialState[] states,out double share,out int second){double sum=0,best=-1,next=-1;int index=0;second=0;
            for(int i=0;i<Nodes.Length;i++){if(Nodes[i].mu<=0)continue;double r=Nodes[i].TimescaleDistance((states[i].position-p).Magnitude),g=Nodes[i].mu/(r*r*r);sum+=g;if(g>best){next=best;second=index;best=g;index=i;}else if(g>next){next=g;second=i;}}share=best/Math.Max(1e-30,sum);return index;}
    }
}
